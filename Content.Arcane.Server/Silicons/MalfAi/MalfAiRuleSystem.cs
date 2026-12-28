using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.Boris;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.DoAfter;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Silicons.StationAi;
using Content.Server.Station.Systems;
using Content.Shared.Actions;
using Content.Shared.Antag;
using Content.Shared.Antag.Components;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
using Content.Shared.Ghost.Components;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Objectives.Components;
using Content.Shared.Objectives.Systems;
using Content.Shared.Power.Components;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Content.Shared.Roles.Jobs;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Silicons.StationAi;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem : GameRuleSystem<MalfAiRuleComponent>
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private AntagSelectionSystem _selection = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedRoleSystem _roles = default!;
    [Dependency] private SharedMindSystem _minds = default!;
    [Dependency] private SharedObjectivesSystem _objectives = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private StationAiSystem _ai = default!;
    [Dependency] private ServerStationSystem _stations = default!;
    [Dependency] private ServerStationJobsSystem _assignments = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private PowerNetSystem _power = default!;

    private static readonly ProtoId<AntagSpecifierPrototype> Specifier = "MalfAi";
    private static readonly EntProtoId<MindRoleComponent> MalfRole = "MindRoleMalfAi";
    private static readonly ProtoId<JobPrototype> AiJob = "StationAi";
    private static readonly EntProtoId Objective = "MalfAiHoldObjective";

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(ApcSystem));
        UpdatesAfter.Add(typeof(PowerNetSystem));
        // A repair completed on the last tick must remove its key before we advance the hold.
        UpdatesAfter.Add(typeof(DoAfterSystem));
        Subs.CVar(_config, ArcaneCVars.MalfAiEnabled, OnEnabledChanged);
        SubscribeLocalEvent<MindContainerComponent, BeforeMindRemovedMessage>(OnBeforeMindRemoved);
        // MindRoleEventSystem owns the MindComponent subscription; observe the same directed transfer.
        SubscribeLocalEvent<MetaDataComponent, MindGotAddedEvent>(OnMindGotAdded);
        SubscribeLocalEvent<RoleRemovedEvent>(OnRoleRemoved);
        SubscribeLocalEvent<StationAiHeldComponent, ComponentShutdown>(OnRemoved);
        SubscribeLocalEvent<StationAiHeldComponent, PlayerDetachedEvent>(OnDetached);
        SubscribeLocalEvent<StationAiHeldComponent, MobStateChangedEvent>(OnMobState);
        SubscribeLocalEvent<StationAiHeldComponent, StationAiSystem.StationAiWireDetectionEvent>(OnWireDetection);
        SubscribeLocalEvent<StationAiHeldComponent, MalfAiShopEvent>(OnShop);
        SubscribeLocalEvent<StationAiHeldComponent, MalfAiCaptureEvent>(OnCapture);
        SubscribeLocalEvent<MalfAiHoldConditionComponent, ObjectiveGetProgressEvent>(OnProgress);
        SubscribeLocalEvent<MalfAiRuleComponent, ComponentShutdown>(OnShutdown);
        InitializeRepair();
        InitializeAbilities();
        InitializeSabotage();
        InitializeDiagnostics();
        InitializeBorgRecovery();
        InitializeMajorBorgHack();
        InitializeMajorDefense();
        InitializeOccupation();
        Subs.CVar(_config, ArcaneCVars.MalfAiOccupationEnabled, OnOccupationEnabledChanged);
        InitializeInvestigation();
        InitializeCure();
        InitializeSnapshot();
        InitializeBlackout();
        InitializeSignal();
    }

    private void OnOccupationEnabledChanged(bool enabled)
    {
        var rules = QueryRulesForCleanup();
        while (rules.MoveNext(out _, out var rule, out _, out _))
        {
            if (!enabled)
                ClearOccupation(rule);
            if (rule.Window is not { } window)
                continue;
            window.ResetOccupationPreview();
            window.MarkDirty();
        }
    }

    // Pausing a rule stops its ticks, but must not defer revocation of the assignment.
    private AllEntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent, GameRuleComponent> QueryRulesForCleanup() =>
        AllEntityQuery<MalfAiRuleComponent, ActiveGameRuleComponent, GameRuleComponent>();

    private void OnEnabledChanged(bool enabled)
    {
        if (enabled)
            return;

        var rules = QueryRulesForCleanup();
        while (rules.MoveNext(out var uid, out _, out _, out var gameRule))
            GameTicker.EndGameRule((uid, gameRule));
    }

    private void OnRoleRemoved(RoleRemovedEvent args)
    {
        // The role is already gone. Revoke its effects before another system can use them this tick.
        var rules = QueryRulesForCleanup();
        while (rules.MoveNext(out var uid, out var rule, out _, out var gameRule))
        {
            if (!rule.Cured && rule.Mind == args.MindId && !args.Mind.MindRoleContainer.Contains(rule.Role))
                EndAssignment((uid, gameRule), rule);
        }
    }

    private void OnBeforeMindRemoved(Entity<MindContainerComponent> ent, ref BeforeMindRemovedMessage args)
    {
        if (HasComp<BorgChassisComponent>(ent.Owner))
            DisconnectBorg(ent.Owner);

        // WipeMind clears OwnedEntity before UserId. Remove the role while it still has a body.
        if (args.TransferEntity == null && TerminatingOrDeleted(ent.Owner))
            return;

        CheckMindTransfer(args.Mind.Owner, args.TransferEntity);
    }

    private void OnMindGotAdded(Entity<MetaDataComponent> ent, ref MindGotAddedEvent args)
    {
        // A missing previous container skips both BeforeMindRemovedMessage and MindGotRemovedEvent.
        if (HasComp<MindContainerComponent>(args.TransferEntity))
            return;

        ClearMindSnapshots(ent.Owner);
        CheckMindTransfer(ent.Owner, args.Container.Owner);
    }

    private void CheckMindTransfer(EntityUid mind, EntityUid? destination)
    {
        // A ghost or a BORIS shell can return to the AI. A new crew body must never inherit the role.
        if (EntityManager.ShuttingDown || destination is { } target && (HasComp<GhostComponent>(target) ||
            HasComp<StationAiHeldComponent>(target) || HasComp<BorisControllerComponent>(target)))
            return;

        var rules = QueryRulesForCleanup();
        while (rules.MoveNext(out var uid, out var rule, out _, out var gameRule))
        {
            if (!rule.Cured && rule.Mind == mind)
                EndAssignment((uid, gameRule), rule);
        }
    }

    protected override void Started(Entity<MalfAiRuleComponent, GameRuleComponent> rule, ref GameRuleStartedEvent args)
    {
        if (!_config.GetCVar(ArcaneCVars.MalfAiEnabled))
            GameTicker.EndGameRule((rule.Owner, rule.Comp2));
    }

    protected override void ActiveTick(EntityUid uid, MalfAiRuleComponent rule, GameRuleComponent gameRule, float frameTime)
    {
        if (GameTicker.RunLevel != GameRunLevel.InRound || IsRemoving(uid))
        {
            Release(rule, cleanup: true);
            return;
        }

        // A won objective survives loss of control; reinforcement does not.
        TickIncident(rule);
        TickMajorDefense(rule);
        TickOccupation(rule);
        if (rule.Cured || rule.Outcome == MalfAiOutcome.Won && rule.Mind == null)
        {
            ClearUnusedRepairProtection(rule);
            return;
        }

        // A manual start gets exactly one selection attempt, after job assignment.
        if (rule.Mind == null && !TrySelect(uid, rule))
        {
            Log.Info("MalfAi ended without assigning an eligible station AI.");
            GameTicker.EndGameRule((uid, gameRule));
            return;
        }

        foreach (var (uidToCheck, until) in rule.ProtectedUntil)
        {
            if (Timing.CurTime >= until || IsRemoving(uidToCheck))
                rule.ProtectedUntil.Remove(uidToCheck);
        }

        if (!TryController(rule, out var brain, out var core, out var role, allowBackup: true))
        {
            if (!HasAiAssignment(rule))
                EndAssignment((uid, gameRule), rule);
            else
                Release(rule);
            return;
        }

        if ((rule.Brain ?? rule.BackupActions?.Brain) != brain || rule.Core != core)
            Release(rule);

        if (!_power.IsPoweredCalculate(Comp<ApcPowerReceiverComponent>(core)))
        {
            if (rule.Brain != null)
                TickBackup(rule, brain);
            return;
        }

        if (rule.BackupUntil is { } deadline)
        {
            if (Timing.CurTime >= deadline)
                ExpireBackup(rule, brain);
            else
            {
                rule.BackupUntil = null;
                _popup.PopupCursor(Loc.GetString("malf-ai-power-restored"), brain);
            }
        }

        if (rule.Shop == null)
        {
            rule.Brain = brain;
            rule.Core = core;
            EnsureComp<MalfAiSnapshotCoreComponent>(core);
            if (rule.BackupActions is { } actions)
            {
                rule.Shop = RestoreBackupAction(brain, actions.Shop);
                rule.Capture = RestoreBackupAction(brain, actions.Capture);
                rule.BackupActions = null;
            }

            _actions.AddAction(brain, ref rule.Shop, rule.ShopAction);
            _actions.AddAction(brain, ref rule.Capture, rule.CaptureAction);
        }

        TickNetwork(rule, role, brain, frameTime);
        TickBorg(rule, role);
    }

    private EntityUid? RestoreBackupAction(EntityUid brain, EntityUid action)
    {
        // AddAction requires a live action in the original container, even after a long outage.
        if (IsRemoving(action) || _actions.GetAction(action, logError: false) is not { } saved)
            return null;

        if (saved.Comp.Container != brain)
        {
            if (saved.Comp.Container == null && saved.Comp.AttachedEntity == null)
                QueueDel(action);
            return null;
        }

        // Re-granting a container can attach this action during backup. AddAction would
        // remove it again and queue it for deletion if it were already temporary.
        if (saved.Comp.AttachedEntity != null)
            _actions.RemoveAction(action);
        _actions.SetTemporary(action, true);
        return action;
    }

    internal void TrySpecialize(MalfAiRuleComponent rule, MalfAiRoleComponent role, MalfAiSpecialization specialization)
    {
        if (specialization is not (MalfAiSpecialization.Stealth or MalfAiSpecialization.Expansion or MalfAiSpecialization.Control) ||
            role.Specialization != MalfAiSpecialization.None || role.Completed || rule.Finalizing ||
            rule.Target != null || rule.Links.Count > 0)
            return;

        role.Specialization = specialization;
        rule.Window?.MarkDirty();
    }

    internal bool CanBuyProtocol(MalfAiRuleComponent rule, MalfAiRoleComponent role)
    {
        if (role.Protocol || role.Completed || rule.Finalizing || rule.Target != null || role.Cpu < rule.ProtocolCost)
            return false;

        var ready = role.Specialization switch
        {
            MalfAiSpecialization.Stealth => rule.Mask == null && Timing.CurTime >= role.MaskReady,
            MalfAiSpecialization.Control => rule.Doors.Count == 0 && Timing.CurTime >= role.LockdownReady,
            MalfAiSpecialization.Expansion => true,
            _ => false,
        };
        return ready && ActiveLinks(rule) >= rule.ProtocolUnlock;
    }

    internal static float EffectiveIncomeInterval(MalfAiRuleComponent rule, MalfAiRoleComponent role, bool preview = false) =>
        role.Specialization switch
        {
            MalfAiSpecialization.Stealth => rule.IncomeInterval * 4f / 3f,
            MalfAiSpecialization.Expansion when role.Protocol || preview => rule.IncomeInterval * 16f / 15f,
            _ => rule.IncomeInterval,
        };

    internal static float EffectiveCaptureDuration(MalfAiRuleComponent rule, MalfAiRoleComponent role, bool preview = false) =>
        role.Specialization switch
        {
            MalfAiSpecialization.Expansion when role.Protocol || preview => rule.CaptureDuration * 3f / 5f,
            MalfAiSpecialization.Expansion => rule.CaptureDuration * 4f / 5f,
            MalfAiSpecialization.Control => rule.CaptureDuration * 6f / 5f,
            _ => rule.CaptureDuration,
        };

    internal static float EffectiveAcceleratedDuration(MalfAiRuleComponent rule, MalfAiRoleComponent role, bool preview = false) =>
        role.Specialization switch
        {
            MalfAiSpecialization.Expansion when role.Protocol || preview => rule.AcceleratedDuration * 5f / 9f,
            MalfAiSpecialization.Expansion => rule.AcceleratedDuration * 7f / 9f,
            MalfAiSpecialization.Control => rule.AcceleratedDuration * 11f / 9f,
            _ => rule.AcceleratedDuration,
        };

    internal static TimeSpan EffectiveCooldown(TimeSpan cooldown, MalfAiRoleComponent role) =>
        role.Specialization == MalfAiSpecialization.Control
            ? TimeSpan.FromTicks(cooldown.Ticks * 4 / 5)
            : cooldown;

    private static (int Cost, TimeSpan Duration, TimeSpan Cooldown) MaskSettings(
        MalfAiRuleComponent rule, MalfAiRoleComponent role, bool preview = false) =>
        role.Specialization == MalfAiSpecialization.Stealth && (role.Protocol || preview)
            ? (rule.ProtocolAbilityCost, TimeSpan.FromTicks(rule.MaskDuration.Ticks * 2 / 3),
                TimeSpan.FromTicks(rule.MaskCooldown.Ticks * 11 / 18))
            : (rule.MaskCost, rule.MaskDuration, EffectiveCooldown(rule.MaskCooldown, role));

    private static (int Cost, TimeSpan Duration, TimeSpan Cooldown) LockdownSettings(
        MalfAiRuleComponent rule, MalfAiRoleComponent role, bool preview = false)
    {
        var cooldown = EffectiveCooldown(rule.LockdownCooldown, role);
        return role.Specialization == MalfAiSpecialization.Control && (role.Protocol || preview)
            ? (rule.ProtocolAbilityCost, TimeSpan.FromTicks(rule.LockdownDuration.Ticks / 2),
                TimeSpan.FromTicks(cooldown.Ticks * 2 / 3))
            : (rule.LockdownCost, rule.LockdownDuration, cooldown);
    }

    private bool TrySelect(EntityUid uid, MalfAiRuleComponent rule)
    {
        // EndGameRule removes the role, but a second manual start cannot award a second win this round.
        var previous = AllEntityQuery<MalfAiRuleComponent>();
        while (previous.MoveNext(out _, out var other))
        {
            if (other.Outcome == MalfAiOutcome.Won || other.Cured)
                return false;
        }

        var existing = AllEntityQuery<MalfAiRoleComponent>();
        if (existing.MoveNext(out _, out _))
            return false;

        var selection = Comp<AntagSelectionComponent>(uid);
        var candidates = EntityQueryEnumerator<StationAiHeldComponent, ActorComponent>();
        while (candidates.MoveNext(out var brain, out _, out var actor))
        {
            var player = actor.PlayerSession;
            if (!_minds.TryGetMind(player, out var mind, out var data) ||
                !TryInstallation(mind, data, brain, player, out var core, out var station) ||
                _roles.MindIsAntagonist(mind) ||
                _minds.TryGetObjectiveComp<MalfAiHoldConditionComponent>(mind, out _, data))
                continue;

            var count = CountTargets(brain, core, station, out var assignedDistricts, out var distinctDistricts);
            if (count == 0 || !_objectives.TryCreateObjective((mind, data), Objective, out var objective))
                continue;

            // Selection sends the briefing and records the antagonist, so prepare the objective first.
            if (!_selection.TryMakeAntag((uid, selection), Specifier, player, checkPref: true) ||
                !_roles.MindHasRole<MalfAiRoleComponent>(mind, out var role))
            {
                Del(objective.Value);
                continue;
            }

            _minds.AddObjective(mind, data, objective.Value);
            rule.Mind = mind;
            rule.User = player.UserId;
            rule.Role = role.Value.Owner;
            rule.Station = station;
            rule.Required = Math.Min(count, Math.Clamp((count * 15 + 99) / 100, 4, 14));
            rule.RequiredFragmentCount = Math.Min(rule.Required, MalfAiRuleComponent.RequiredFragments);
            // Some supported maps have no stock beacons. Use distinct physical APC identities
            // on those maps rather than offering an impossible district-based objective.
            rule.PhysicalFragmentSources = distinctDistricts < rule.RequiredFragmentCount;
            foreach (var (source, district) in assignedDistricts)
                rule.FragmentDistricts.TryAdd(source, district);
            return true;
        }

        return false;
    }

    // Queued deletions are processed after systems, including the income and hold timers.
    private bool IsRemoving(EntityUid uid) => TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid);

    private bool TryInstallation(EntityUid mind, MindComponent data, EntityUid brain, ICommonSession player,
        out EntityUid core, out EntityUid station, bool allowBackup = false)
    {
        core = station = default;
        if (player.Status != SessionStatus.InGame || player.AttachedEntity != brain ||
            data.UserId != player.UserId || data.IsVisitingEntity || data.CurrentEntity != brain ||
            data.OwnedEntity != brain || IsRemoving(brain) || Paused(brain) ||
            !HasComp<StationAiHeldComponent>(brain) || !_mobs.IsAlive(brain) ||
            !_minds.TryGetMind(brain, out var current, out _) || current != mind ||
            !_jobs.MindTryGetJobId(mind, out var job) || job != AiJob ||
            !_ai.TryGetCore(brain, out var holder) || IsRemoving(holder.Owner) ||
            !_ai.TryGetHeld(holder, out var held) || held != brain ||
            !Transform(holder.Owner).Anchored || Paused(holder.Owner) ||
            !TryComp<ApcPowerReceiverComponent>(holder.Owner, out var receiver) ||
            (!_power.IsPoweredCalculate(receiver) && !(allowBackup && receiver.Powered &&
                TryComp<ApcPowerReceiverBatteryComponent>(holder.Owner, out var battery) && battery.Enabled)) ||
            _stations.GetOwningStation(holder.Owner) is not { } owner ||
            !_assignments.TryGetPlayerJobs(owner, player.UserId, out var jobs) || !jobs.Contains(AiJob))
            return false;

        core = holder.Owner;
        station = owner;
        return true;
    }

    private bool TryController(MalfAiRuleComponent rule, out EntityUid brain, out EntityUid core,
        [NotNullWhen(true)] out MalfAiRoleComponent? role, bool allowBackup = false)
    {
        brain = core = default;
        role = null;
        if (rule.Mind is not { } mind || IsRemoving(mind) || IsRemoving(rule.Role) ||
            !TryComp<MindComponent>(mind, out var data) ||
            data.UserId != rule.User || data.OwnedEntity is not { } body ||
            !TryComp<ActorComponent>(body, out var actor) ||
            !_minds.TryGetMind(actor.PlayerSession, out var active, out _) || active != mind ||
            !_roles.MindHasRole<MalfAiRoleComponent>(mind, out var found) || found.Value.Owner != rule.Role ||
            !TryInstallation(mind, data, body, actor.PlayerSession, out core, out var station, allowBackup) || station != rule.Station)
            return false;

        brain = body;
        role = found.Value.Comp2;
        return true;
    }

    private MalfAiRuleComponent? FindRule(EntityUid brain)
    {
        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out var uid, out var rule, out _))
        {
            if (rule.Brain == brain && !IsRemoving(uid))
                return rule;
        }

        return null;
    }

    private bool TryActive(EntityUid brain, [NotNullWhen(true)] out MalfAiRuleComponent? rule,
        [NotNullWhen(true)] out MalfAiRoleComponent? role)
    {
        rule = FindRule(brain);
        role = null;
        return rule != null && rule.BackupUntil == null && GameTicker.RunLevel == GameRunLevel.InRound &&
               _config.GetCVar(ArcaneCVars.MalfAiEnabled) &&
               TryController(rule, out var current, out var core, out role) && current == brain && core == rule.Core;
    }

    private void OnWireDetection(Entity<StationAiHeldComponent> ent, ref StationAiSystem.StationAiWireDetectionEvent args)
    {
        if (TryActive(ent.Owner, out _, out var role) && role.Monitor)
            args.Enabled = true;
    }

    private void OnProgress(Entity<MalfAiHoldConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = ent.Comp.Completed ? 1f : 0f;
    }

    private void OnRemoved(Entity<StationAiHeldComponent> ent, ref ComponentShutdown args) =>
        ReleaseController(ent.Owner);

    private void OnDetached(Entity<StationAiHeldComponent> ent, ref PlayerDetachedEvent args) =>
        ReleaseController(ent.Owner);

    private void OnMobState(Entity<StationAiHeldComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            ReleaseController(ent.Owner);
    }

    private void ReleaseController(EntityUid brain)
    {
        var rules = QueryRulesForCleanup();
        while (rules.MoveNext(out var uid, out var rule, out _, out _))
        {
            if (rule.Brain == brain && !IsRemoving(uid))
                Release(rule);
        }
    }

    private void Suspend(MalfAiRuleComponent rule, bool cleanup = false)
    {
        if (!cleanup)
            StopReinforcements(rule, interrupted: InstalledCoreOperational(rule));
        EndMajorBorgHack(rule);
        EndBorg(rule, notify: !cleanup);
        AbortFinale(rule, cleanup);
        StopCollection(rule);
        rule.Window?.Close();
        _actions.RemoveAction(rule.Shop);
        _actions.RemoveAction(rule.Capture);
        rule.Shop = rule.Capture = rule.Target = null;
        rule.Held = rule.Remaining = 0;
        rule.FinaleStage = 0;
        ClearEffects(rule);
    }

    private void Release(MalfAiRuleComponent? rule, bool cleanup = false, bool keepBackupActions = false)
    {
        if (!keepBackupActions && rule?.BackupActions is { } actions)
        {
            QueueDel(actions.Shop);
            QueueDel(actions.Capture);
            rule.BackupActions = null;
        }

        if (rule?.Brain == null)
            return;

        Suspend(rule, cleanup);
        if (!IsRemoving(rule.Core))
            RemComp<MalfAiSnapshotCoreComponent>(rule.Core);
        rule.Brain = null;
        rule.BackupUntil = null;
        foreach (var target in rule.Links.Keys)
        {
            if (!TerminatingOrDeleted(target))
                RemoveLinkDisplay(target);
        }

        rule.Links.Clear();
        rule.FinaleLinks.Clear();
        rule.Fragments.Clear();
        rule.Sectors.Clear();
    }

    private void OnShutdown(Entity<MalfAiRuleComponent> ent, ref ComponentShutdown args) => ClearRule(ent.Comp);

    protected override void Ended(Entity<MalfAiRuleComponent> ent, ref GameRuleEndedEvent args) => ClearRule(ent.Comp);

    // Carding, visiting and disconnecting preserve the job. Retirement releases it after ghost transfer.
    private bool HasAiAssignment(MalfAiRuleComponent rule) =>
        rule.Mind is { } mind && !IsRemoving(mind) && !IsRemoving(rule.Role) &&
        TryComp<MindComponent>(mind, out var data) && data.UserId == rule.User &&
        _roles.MindHasRole<MalfAiRoleComponent>(mind, out var role) && role.Value.Owner == rule.Role &&
        _jobs.MindTryGetJobId(mind, out var job) && job == AiJob &&
        _assignments.TryGetPlayerJobs(rule.Station, rule.User, out var jobs) && jobs.Contains(AiJob);

    private void EndAssignment(Entity<GameRuleComponent?> gameRule, MalfAiRuleComponent rule)
    {
        if (rule.Outcome == MalfAiOutcome.Won)
        {
            StopReinforcements(rule, interrupted: InstalledCoreOperational(rule));
            ClearAssignment(rule);
        }
        else
            GameTicker.EndGameRule(gameRule);
    }

    private void ClearRule(MalfAiRuleComponent rule)
    {
        ClearIncident(rule);
        ClearAssignment(rule);
    }

    private void ClearAssignment(MalfAiRuleComponent rule)
    {
        ClearRecovery(rule);
        TryResolveOutcome(rule, GameTicker.RunLevel == GameRunLevel.PostRound && HasAiAssignment(rule)
            ? MalfAiOutcome.Defended
            : MalfAiOutcome.Cancelled);

        Release(rule, cleanup: true);
        AbortFinale(rule, cleanup: true);
        rule.BorgRefusals.Clear();
        rule.BorgReady = TimeSpan.Zero;
        rule.FinaleReady = TimeSpan.Zero;
        rule.FinaleStage = 0;
        if (rule.Mind is not { } mind)
            return;

        rule.Mind = null;
        if (EntityManager.ShuttingDown || TerminatingOrDeleted(mind) || !TryComp<MindComponent>(mind, out var data))
            return;

        var index = data.Objectives.FindIndex(HasComp<MalfAiHoldConditionComponent>);
        if (index >= 0)
            _minds.TryRemoveObjective(mind, data, index);

        // Removing just MalfAiRole leaves the exclusive antagonist role in the mind's container.
        if (data.MindRoleContainer.Contains(rule.Role) && HasComp<MindRoleComponent>(rule.Role) &&
            MetaData(rule.Role).EntityPrototype?.ID == MalfRole.Id)
            _roles.MindRemoveRole((mind, data), MalfRole);
    }

    private void ClearRecovery(MalfAiRuleComponent rule)
    {
        ClearUnusedRepairProtection(rule);
        ClearSnapshot(rule);
        ClearCure(rule);
        ClearInvestigation(rule);
    }

    private static void ClearUnusedRepairProtection(MalfAiRuleComponent rule)
    {
        // A pending incident still needs to see repairs made since its last tick, even without an AI.
        if (rule.ProtectedUntil.Count != 0 &&
            (rule.NextIncidentTick == null || rule.Crisis != MalfAiCrisisOutcome.Pending))
            rule.ProtectedUntil.Clear();
    }

    private void FinishCure(MalfAiRuleComponent rule)
    {
        if (rule.Cured || !rule.PatchReady || rule.Mind is not { } mind ||
            !_roles.MindHasRole<MalfAiRoleComponent>(mind, out var role) || role.Value.Owner != rule.Role)
            return;

        rule.Cured = true;
        StopReinforcements(rule);
        TryResolveOutcome(rule, MalfAiOutcome.Defended);
        Release(rule, cleanup: true);
        ClearRecovery(rule);
        _roles.MindRemoveRole<MalfAiRoleComponent>(mind);
    }
}
