using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.PdaMessenger;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Medical.CrewMonitoring;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Silicons.StationAi;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Destructible;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Radio.Components;
using Content.Shared.Research.Components;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Verbs;
using Content.Shared.Wires;
using Robust.Shared.Containers;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedContainerSystem _snapshotContainers = default!;
    [Dependency] private ItemSlotsSystem _snapshotSlots = default!;

    internal const int SnapshotCost = 20;
    private static readonly EntProtoId SnapshotCard = "Intellicard";

    private void InitializeSnapshot()
    {
        SubscribeLocalEvent<ResearchServerComponent, GetVerbsEvent<AlternativeVerb>>(OnSnapshotPrepareVerb);
        SubscribeLocalEvent<TelecomServerComponent, GetVerbsEvent<AlternativeVerb>>(OnSnapshotPrepareVerb);
        SubscribeLocalEvent<CrewMonitoringServerComponent, GetVerbsEvent<AlternativeVerb>>(OnSnapshotPrepareVerb);
        SubscribeLocalEvent<PdaMessengerServerComponent, GetVerbsEvent<AlternativeVerb>>(OnSnapshotPrepareVerb);

        SubscribeLocalEvent<MalfAiSnapshotComponent, ExaminedEvent>(OnSnapshotExamine);
        SubscribeLocalEvent<MalfAiSnapshotComponent, EmpPulseEvent>(OnSnapshotEmp, after: [typeof(ApcSystem)]);
        SubscribeLocalEvent<MalfAiSnapshotComponent, GetVerbsEvent<AlternativeVerb>>(OnSnapshotPurgeVerb);
        SubscribeLocalEvent<MalfAiSnapshotComponent, MalfAiDiagnosticEvent>(OnSnapshotPurge);
        SubscribeLocalEvent<MalfAiSnapshotComponent, ComponentShutdown>(OnSnapshotShutdown);
        SubscribeLocalEvent<MalfAiSnapshotComponent, BreakageEventArgs>(OnSnapshotServerBroken,
            before: [typeof(StationAiSystem)]);
        SubscribeLocalEvent<MalfAiSnapshotComponent, DestructionEventArgs>(OnSnapshotServerDestroyed,
            before: [typeof(StationAiSystem)]);
        SubscribeLocalEvent<MindComponent, MindGotRemovedEvent>(OnSnapshotMindRemoved);

        // Run before StationAiSystem so physical core breakage or destruction can evacuate the living brain
        // before KillHeldAi ghosts the player or DestroyEntity deletes the core and its container.
        SubscribeLocalEvent<MalfAiSnapshotCoreComponent, BreakageEventArgs>(OnSnapshotCoreBreakage,
            before: [typeof(StationAiSystem)]);
        SubscribeLocalEvent<MalfAiSnapshotCoreComponent, DestructionEventArgs>(OnSnapshotCoreDestruction,
            before: [typeof(StationAiSystem)]);
    }

    private void ClearSnapshot(MalfAiRuleComponent rule)
    {
        if (rule.SnapshotServer is not { } server)
            return;

        rule.SnapshotServer = null;
        rule.Window?.MarkDirty();
        if (!TerminatingOrDeleted(server) && TryComp<MalfAiSnapshotComponent>(server, out var snapshot))
        {
            CancelToolAttempts(snapshot);
            RemComp<MalfAiSnapshotComponent>(server);
        }
    }

    internal static int SnapshotActivationCpuLoss(int cpu) =>
        cpu <= 0 ? 0 : (cpu + 1) / 2;

    private void OnSnapshotMindRemoved(Entity<MindComponent> ent, ref MindGotRemovedEvent args) =>
        ClearMindSnapshots(ent.Owner);

    private void ClearMindSnapshots(EntityUid mind)
    {
        // Carding and visiting preserve the owned brain. A mind transfer invalidates its backup.
        var rules = QueryRulesForCleanup();
        while (rules.MoveNext(out _, out var rule, out _, out _))
        {
            if (rule.Mind == mind)
                ClearSnapshot(rule);
        }
    }

    private bool IsStationServer(EntityUid uid) =>
        HasComp<ResearchServerComponent>(uid) ||
        HasComp<TelecomServerComponent>(uid) ||
        HasComp<CrewMonitoringServerComponent>(uid) ||
        HasComp<PdaMessengerServerComponent>(uid);

    private bool TryActiveSnapshotRule(EntityUid brain, out EntityUid ruleUid,
        [NotNullWhen(true)] out MalfAiRuleComponent? rule,
        [NotNullWhen(true)] out MalfAiRoleComponent? role)
    {
        ruleUid = default;
        rule = null;
        role = null;

        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out var uid, out var candidate, out _))
        {
            if (candidate.Brain != brain)
                continue;

            if (!TryActive(brain, out var active, out role) || !ReferenceEquals(active, candidate))
                return false;

            ruleUid = uid;
            rule = candidate;
            return true;
        }

        return false;
    }

    private bool IsValidSnapshotServer(MalfAiRuleComponent rule, EntityUid brain, EntityUid server, bool checkAccessLog)
    {
        if (IsRemoving(server) || Paused(server) || !IsStationServer(server) ||
            _snapshotContainers.IsEntityInContainer(server) ||
            TryComp<DestructibleComponent>(server, out var destructible) && destructible.IsBroken ||
            HasComp<EmpDisabledComponent>(server) ||
            !TryComp<ApcPowerReceiverComponent>(server, out var receiver) || !_power.IsPoweredCalculate(receiver))
            return false;

        var xform = Transform(server);
        if (!xform.Anchored || xform.GridUid is not { } grid || Transform(rule.Core).GridUid != grid ||
            _stations.GetOwningStation(server) != rule.Station)
            return false;

        return _interaction.InRangeAndAccessible(brain, server) &&
               CameraSees(server) &&
               CollectionAccessAllowed(brain, server, finishing: checkAccessLog);
    }

    private bool CanPrepareSnapshot(EntityUid brain, EntityUid server, bool checkAccessLog,
        out EntityUid ruleUid,
        [NotNullWhen(true)] out MalfAiRuleComponent? rule,
        [NotNullWhen(true)] out MalfAiRoleComponent? role)
    {
        if (!TryActiveSnapshotRule(brain, out ruleUid, out rule, out role) ||
            rule.Cured || rule.SnapshotRecorded || rule.SnapshotServer != null ||
            rule.Outcome != MalfAiOutcome.Pending || role.Completed ||
            role.Specialization == MalfAiSpecialization.None || role.Cpu < SnapshotCost ||
            HasComp<MalfAiSnapshotComponent>(server))
            return false;

        return IsValidSnapshotServer(rule, brain, server, checkAccessLog);
    }

    internal bool TryPrepareSnapshot(EntityUid brain, EntityUid server)
    {
        if (!CanPrepareSnapshot(brain, server, checkAccessLog: true, out var ruleUid, out var rule, out var role) ||
            rule.Mind is not { } mind)
        {
            if (TryActive(brain, out _, out _))
                _popup.PopupCursor(Loc.GetString("malf-ai-snapshot-denied"), brain);
            return false;
        }

        SpendCpu(rule, role, SnapshotCost);
        rule.SnapshotRecorded = true;
        rule.SnapshotServer = server;
        var snapshot = EnsureComp<MalfAiSnapshotComponent>(server);
        snapshot.Rule = ruleUid;
        snapshot.Mind = mind;
        snapshot.Brain = brain;
        _sparks.DoSparks(server, maxSparks: 2);
        rule.Window?.MarkDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-snapshot-prepared", ("cost", SnapshotCost)), brain);
        return true;
    }

    private void OnSnapshotPrepareVerb<T>(Entity<T> ent, ref GetVerbsEvent<AlternativeVerb> args) where T : Component
    {
        // TelecomServer also carries PdaMessengerServerComponent; offer only a single verb.
        if (ent.Comp is PdaMessengerServerComponent && HasComp<TelecomServerComponent>(ent.Owner))
            return;

        var user = args.User;
        var server = ent.Owner;
        if (!args.CanAccess || !CanPrepareSnapshot(user, server, checkAccessLog: false, out _, out _, out _))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-snapshot-prepare", ("cost", SnapshotCost)),
            Act = () => TryPrepareSnapshot(user, server),
        });
    }

    private bool TryGetSnapshotRule(Entity<MalfAiSnapshotComponent> ent, [NotNullWhen(true)] out MalfAiRuleComponent? rule)
    {
        rule = null;
        if (IsRemoving(ent.Owner) || Paused(ent.Owner) ||
            !TryComp<MalfAiSnapshotComponent>(ent.Owner, out var current) ||
            !ReferenceEquals(current, ent.Comp))
            return false;

        if (!TryComp<MalfAiRuleComponent>(ent.Comp.Rule, out var active) ||
            !HasComp<ActiveGameRuleComponent>(ent.Comp.Rule) || IsRemoving(ent.Comp.Rule) ||
            active.SnapshotServer != ent.Owner || active.Cured || active.SnapshotUsed ||
            active.Outcome != MalfAiOutcome.Pending || active.Mind != ent.Comp.Mind ||
            !TryComp<MindComponent>(ent.Comp.Mind, out var mind) || mind.OwnedEntity != ent.Comp.Brain)
            return false;

        rule = active;
        return true;
    }

    private void OnSnapshotEmp(Entity<MalfAiSnapshotComponent> ent, ref EmpPulseEvent args)
    {
        // The backup can be jammed even on servers that have no native EMP response.
        // Do not disable the host service or shorten an existing interruption.
        if (args.Duration <= TimeSpan.Zero)
            return;

        args.Affected = true;
        var until = Timing.CurTime + args.Duration;
        if (until > ent.Comp.DisabledUntil)
            ent.Comp.DisabledUntil = until;
    }

    private void OnSnapshotExamine(Entity<MalfAiSnapshotComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryGetSnapshotRule(ent, out _))
            return;

        using (args.PushGroup(nameof(MalfAiSnapshotComponent)))
        {
            args.PushMarkup(Loc.GetString("malf-ai-snapshot-examine"));
            args.PushText(Loc.GetString("malf-ai-snapshot-examine-details"));
        }
    }

    private bool CanPurgeSnapshot(Entity<MalfAiSnapshotComponent> ent, EntityUid user, EntityUid tool,
        [NotNullWhen(true)] out MalfAiRuleComponent? rule)
    {
        rule = null;
        if (!CanUseMultitool(ent.Owner, user, tool) ||
            TryComp<WiresPanelComponent>(ent.Owner, out var panel) && !panel.Open)
            return false;

        return TryGetSnapshotRule(ent, out rule);
    }

    private void OnSnapshotPurgeVerb(Entity<MalfAiSnapshotComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool ||
            !CanPurgeSnapshot(ent, user, tool, out _))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-snapshot-purge"),
            Act = () =>
            {
                if (CanPurgeSnapshot(ent, user, tool, out var rule))
                    StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, ent.Comp, rule,
                        new MalfAiDiagnosticEvent(++_diagnosticToken)), RecoveryDuration);
            },
        });
    }

    private void OnSnapshotPurge(Entity<MalfAiSnapshotComponent> ent, ref MalfAiDiagnosticEvent args)
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) ||
            !CanPurgeSnapshot(ent, args.User, attempt.Tool, out var rule) ||
            !ReferenceEquals(rule, attempt.Rule))
            return;

        var brain = rule.Brain;
        ClearSnapshot(rule);
        if (TryComp<MalfAiSnapshotComponent>(ent.Owner, out var remaining) && ReferenceEquals(remaining, ent.Comp))
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("malf-ai-snapshot-purged"), ent.Owner, args.User);
        if (brain is { } activeBrain && TryActive(activeBrain, out _, out var role) && role.Monitor)
            _popup.PopupCursor(Loc.GetString("malf-ai-snapshot-lost"), activeBrain);
    }

    private void OnSnapshotServerBroken(Entity<MalfAiSnapshotComponent> ent, ref BreakageEventArgs args) =>
        RemComp<MalfAiSnapshotComponent>(ent.Owner);

    private void OnSnapshotServerDestroyed(Entity<MalfAiSnapshotComponent> ent, ref DestructionEventArgs args) =>
        RemComp<MalfAiSnapshotComponent>(ent.Owner);

    private void OnSnapshotShutdown(Entity<MalfAiSnapshotComponent> ent, ref ComponentShutdown args)
    {
        CancelToolAttempts(ent.Comp);
        if (!TryComp<MalfAiRuleComponent>(ent.Comp.Rule, out var rule) || rule.SnapshotServer != ent.Owner)
            return;

        // Explicit cleanup detaches the server first.
        rule.SnapshotServer = null;
        rule.Window?.MarkDirty();
        if (!EntityManager.ShuttingDown && GameTicker.RunLevel == GameRunLevel.InRound &&
            rule.Outcome == MalfAiOutcome.Pending &&
            rule.Brain is { } brain && TryActive(brain, out _, out var role) && role.Monitor)
            _popup.PopupCursor(Loc.GetString("malf-ai-snapshot-lost"), brain);
    }

    private void OnSnapshotCoreBreakage(Entity<MalfAiSnapshotCoreComponent> ent, ref BreakageEventArgs args) =>
        TryEvacuateSnapshot(ent);

    private void OnSnapshotCoreDestruction(Entity<MalfAiSnapshotCoreComponent> ent, ref DestructionEventArgs args) =>
        TryEvacuateSnapshot(ent);

    private void TryEvacuateSnapshot(Entity<MalfAiSnapshotCoreComponent> ent)
    {
        if (EntityManager.ShuttingDown || GameTicker.RunLevel != GameRunLevel.InRound ||
            !_config.GetCVar(ArcaneCVars.MalfAiEnabled))
            return;

        if (!TryComp<StationAiCoreComponent>(ent.Owner, out var core) ||
            !_ai.TryGetHeld((ent.Owner, core), out var held) || held is not { } brain)
            return;

        if (!TryActiveSnapshotRule(brain, out var ruleUid, out var rule, out var role) ||
            rule.Core != ent.Owner || rule.Cured || rule.SnapshotUsed ||
            rule.Outcome != MalfAiOutcome.Pending || role.Completed ||
            role.Specialization == MalfAiSpecialization.None)
            return;

        if (rule.SnapshotServer is not { } server ||
            !TryComp<MalfAiSnapshotComponent>(server, out var snapshot) ||
            snapshot.Rule != ruleUid || snapshot.Mind != rule.Mind || snapshot.Brain != brain ||
            snapshot.DisabledUntil > Timing.CurTime ||
            !IsValidSnapshotServer(rule, brain, server, checkAccessLog: true))
            return;

        if (!_snapshotContainers.TryGetContainer(ent.Owner, StationAiCoreComponent.Container, out var coreSlot) ||
            !coreSlot.Contains(brain))
            return;

        var card = SpawnAtPosition(SnapshotCard, Transform(server).Coordinates);
        if (!TryComp<StationAiHolderComponent>(card, out var cardHolder) ||
            !_snapshotSlots.CanInsert(card, cardHolder.Slot, brain, user: null))
        {
            QueueDel(card);
            return;
        }

        // Removing the AI can synchronously close the link. Save the verified recipient until insertion succeeds.
        var borg = GetBorgSnapshotRecipient(rule);
        if (!_snapshotContainers.Remove(brain, coreSlot, force: true))
        {
            QueueDel(card);
            return;
        }

        if (!_snapshotSlots.TryInsert(card, cardHolder.Slot, brain, user: null, excludeUserAudio: true))
        {
            _snapshotContainers.Insert(brain, coreSlot, force: true);
            QueueDel(card);
            return;
        }

        if (borg is { } recipient)
            NotifyBorgSnapshotEvacuation(rule, recipient, server);

        Release(rule);
        rule.SnapshotUsed = true;
        ClearSnapshot(rule);

        var lostCpu = SnapshotActivationCpuLoss(role.Cpu);
        role.Cpu -= lostCpu;
        _sparks.DoSparks(server, maxSparks: 3);
        _popup.PopupCursor(Loc.GetString("malf-ai-snapshot-evacuated", ("lost", lostCpu)), brain);
    }
}
