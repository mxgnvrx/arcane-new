using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Chat.Managers;
using Content.Server.Silicons.Laws;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Hands.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Radio.Components;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Arcane.Server.Silicons.MalfAi;

// Chassis-local evidence; never a mind role, controller, faction or law provider.
[RegisterComponent]
public sealed partial class MalfAiBorgHackComponent : Component
{
    internal MalfAiRuleComponent? Rule;
    internal MalfAiBorgIdentity Identity;
    internal EntityUid Apc;
    internal EntityUid Controller;
    internal int Token;
    internal bool Installed;
    internal TimeSpan Deadline;
    internal TimeSpan NextCheck;
    internal int LastSeconds;
}

// Lives with this antagonist, including brief uninstalls, not with the target or player account.
[RegisterComponent]
public sealed partial class MalfAiBorgHackCooldownComponent : Component
{
    internal TimeSpan Ready;
}

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SiliconLawSystem _hackLaws = default!;
    [Dependency] private UserInterfaceSystem _hackUi = default!;
    [Dependency] private IChatManager _hackChat = default!;

    internal const int MajorBorgHackCost = 30;
    internal const int MajorBorgHackLinks = 3;
    internal const int MajorBorgHackChannel = 12;
    internal const int MajorBorgHackDuration = 240;
    internal const int MajorBorgHackCooldownSeconds = 300;
    internal const string MajorBorgDirective = "malf-ai-major-borg-law";

    private readonly Dictionary<MalfAiRuleComponent, MalfAiBorgHackComponent> _majorBorgHacks = new();

    private void InitializeMajorBorgHack()
    {
        SubscribeLocalEvent<SiliconLawBoundComponent, GetSiliconLawsEvent>(OnReadMajorBorgLaws,
            after: [typeof(SiliconLawSystem)]);
        SubscribeLocalEvent<MalfAiBorgHackComponent, IonStormLawsEvent>(OnMajorBorgIonLaws,
            before: [typeof(SiliconLawSystem)]);
        SubscribeLocalEvent<MalfAiBorgHackComponent, ExaminedEvent>(OnExamineMajorBorgHack);
        SubscribeLocalEvent<MalfAiBorgHackComponent, GetVerbsEvent<AlternativeVerb>>(OnPurgeMajorBorgVerb);
        SubscribeLocalEvent<MalfAiBorgHackComponent, MalfAiBorgResetEvent>(OnPurgeMajorBorgHack);
        SubscribeLocalEvent<MalfAiBorgHackComponent, ComponentShutdown>(OnMajorBorgShutdown);
        SubscribeLocalEvent<MalfAiBorgHackComponent, MobStateChangedEvent>(OnMajorBorgMobState);
    }

    internal int MajorBorgHackCooldown(MalfAiRuleComponent rule) =>
        TryComp<MalfAiBorgHackCooldownComponent>(rule.Role, out var cooldown) ? SecondsLeft(cooldown.Ready) : 0;

    internal int MajorBorgHackStage(MalfAiRuleComponent rule) =>
        _majorBorgHacks.TryGetValue(rule, out var hack) ? hack.Installed ? 2 : 1 : 0;

    internal int MajorBorgHackSeconds(MalfAiRuleComponent rule) =>
        _majorBorgHacks.TryGetValue(rule, out var hack) ? SecondsLeft(hack.Deadline) : 0;

    // Avoid turning the only other connected player. Ghosts, visitors, pets and empty bodies
    // are not rescue personnel. Count at installation attempt only; disconnecting is not a cure.
    private bool HasMajorBorgCounterplayCrew(MalfAiRuleComponent rule)
    {
        var actors = EntityQueryEnumerator<ActorComponent, HandsComponent>();
        while (actors.MoveNext(out var uid, out var actor, out _))
        {
            var player = actor.PlayerSession;
            if (player.UserId == rule.User || player.Status != SessionStatus.InGame ||
                player.AttachedEntity != uid || IsRemoving(uid) || Paused(uid) ||
                HasComp<BorgChassisComponent>(uid) || HasComp<VisitingMindComponent>(uid) ||
                !_mobs.IsAlive(uid) || _stations.GetOwningStation(uid) != rule.Station ||
                !_minds.TryGetMind(player, out var mind, out var data) || data.UserId != player.UserId ||
                data.IsVisitingEntity || data.OwnedEntity != uid || data.CurrentEntity != uid ||
                _roles.MindIsAntagonist(mind) || !_jobs.MindTryGetJobId(mind, out var job) || job == null ||
                !_assignments.TryGetPlayerJobs(rule.Station, player.UserId, out var jobs) || !jobs.Contains(job.Value))
                continue;
            return true;
        }

        return false;
    }

    internal bool TryStartMajorBorgHack(MalfAiRuleComponent rule, EntityUid brain, EntityUid target)
    {
        if (!TryActive(brain, out var current, out var role) || current != rule || role.Completed ||
            role.Specialization == MalfAiSpecialization.None || role.Cpu < MajorBorgHackCost ||
            rule.Borg != null || _majorBorgHacks.ContainsKey(rule) || MajorBorgHackCooldown(rule) > 0 ||
            !IsLiveLink(rule, target) || ActiveLinks(rule) < MajorBorgHackLinks || !HasMajorBorgCounterplayCrew(rule))
            return false;

        // Query only on a real request. Never send a list of player locations or identities to the client.
        MalfAiBorgIdentity? best = null;
        var bestDistance = float.PositiveInfinity;
        var origin = _borgTransform.GetWorldPosition(target);
        var borgs = EntityQueryEnumerator<BorgChassisComponent, ActorComponent>();
        while (borgs.MoveNext(out var uid, out _, out _))
        {
            if (IsRemoving(uid) || !InBorgRange(target, uid) || HasComp<MalfAiBorgHackComponent>(uid) ||
                HasComp<MalfAiBorgLinkComponent>(uid) || FindBorgRule(uid) != null ||
                !TryBorgIdentity(rule, uid, out var identity))
                continue;

            var distance = (origin - _borgTransform.GetWorldPosition(uid)).LengthSquared();
            if (distance > bestDistance || distance == bestDistance && best is { } previous &&
                uid.CompareTo(previous.Body) >= 0)
                continue;
            best = identity;
            bestDistance = distance;
        }

        if (best is not { } found)
            return false;

        // Materialize any stock slaved-borg law before projecting a private copy.
        _hackLaws.GetLaws(found.Body);
        var hack = EnsureComp<MalfAiBorgHackComponent>(found.Body);
        hack.Rule = rule;
        hack.Identity = found;
        hack.Apc = target;
        hack.Controller = brain;
        hack.Token = NextBorgLinkId();
        hack.Deadline = Timing.CurTime + TimeSpan.FromSeconds(MajorBorgHackChannel);
        _majorBorgHacks.Add(rule, hack);
        EnsureComp<MalfAiBorgHackCooldownComponent>(rule.Role).Ready =
            Timing.CurTime + TimeSpan.FromSeconds(MajorBorgHackCooldownSeconds);
        SpendCpu(rule, role, MajorBorgHackCost);
        _hackChat.DispatchServerMessage(found.Player, Loc.GetString("malf-ai-major-borg-warning"));
        _popup.PopupCursor(Loc.GetString("malf-ai-major-borg-started"), brain);
        rule.Window?.MarkDirty();
        return true;
    }

    private bool MajorBorgIdentityValid(MalfAiBorgHackComponent hack, MalfAiRuleComponent rule) =>
        rule.Brain == hack.Controller && rule.Outcome == MalfAiOutcome.Pending && rule.BackupUntil == null &&
        !IsRemoving(rule.Core) && IsLiveLink(rule, hack.Apc) &&
        TryBorgIdentity(rule, hack.Identity.Body, out var identity) && identity == hack.Identity &&
        identity.Player == hack.Identity.Player;

    private void TickMajorBorgHack(MalfAiRuleComponent rule, MalfAiRoleComponent role)
    {
        if (!_majorBorgHacks.TryGetValue(rule, out var hack))
            return;

        var now = Timing.CurTime;
        if (now < hack.NextCheck && now < hack.Deadline)
            return;

        hack.NextCheck = now + TimeSpan.FromSeconds(0.25);
        if (role.Completed || !MajorBorgIdentityValid(hack, rule) ||
            !hack.Installed && (!InBorgRange(hack.Apc, hack.Identity.Body) ||
                               ActiveLinks(rule) < MajorBorgHackLinks))
        {
            EndMajorBorgHack(rule);
            return;
        }

        if (now >= hack.Deadline)
        {
            if (hack.Installed)
            {
                EndMajorBorgHack(rule);
                return;
            }

            hack.Installed = true;
            hack.Deadline = now + TimeSpan.FromSeconds(MajorBorgHackDuration);
            RefreshMajorBorgLaws(hack.Identity.Body);
            _hackChat.DispatchServerMessage(hack.Identity.Player, Loc.GetString("malf-ai-major-borg-subverted"));
            _popup.PopupCursor(Loc.GetString("malf-ai-major-borg-success"), hack.Controller);
        }

        var seconds = SecondsLeft(hack.Deadline);
        if (seconds == hack.LastSeconds)
            return;
        hack.LastSeconds = seconds;
        rule.Window?.MarkDirty();
    }

    private void EndMajorBorgHack(MalfAiRuleComponent rule)
    {
        if (!_majorBorgHacks.Remove(rule, out var hack))
            return;

        var borg = hack.Identity.Body;
        var player = hack.Identity.Player;
        hack.Rule = null;
        if (!TerminatingOrDeleted(borg) &&
            TryComp<MalfAiBorgHackComponent>(borg, out var marker) && ReferenceEquals(marker, hack))
            RemComp<MalfAiBorgHackComponent>(borg);
        if (!EntityManager.ShuttingDown && !IsRemoving(borg) && player.Status == SessionStatus.InGame &&
            player.AttachedEntity == borg)
        {
            if (hack.Installed)
                RefreshMajorBorgLaws(borg);
            _hackChat.DispatchServerMessage(player, Loc.GetString("malf-ai-major-borg-clear"));
        }

        rule.Window?.MarkDirty();
    }

    private void RefreshMajorBorgLaws(EntityUid borg)
    {
        if (!TryComp<SiliconLawProviderComponent>(borg, out var provider) ||
            !TryComp<SiliconLawBoundComponent>(borg, out var bound))
            return;

        _hackLaws.NotifyLawsChanged((borg, provider), provider.LawUploadSound);
        if (!_hackUi.IsUiOpen(borg, SiliconLawsUiKey.Key))
            return;

        TryComp<IntrinsicRadioTransmitterComponent>(borg, out var radio);
        _hackUi.SetUiState(borg, SiliconLawsUiKey.Key,
            new SiliconLawBuiState(_hackLaws.GetLaws(borg, bound).Laws, radio?.Channels, bound.Version));
    }

    // Project the highest-priority law for this occupied chassis only. Never write into a
    // possibly shared lawboard, set Subverted, take over its session or remove someone else's role.
    private void OnReadMajorBorgLaws(Entity<SiliconLawBoundComponent> ent, ref GetSiliconLawsEvent args)
    {
        if (!args.Handled)
            return;

        // A moderator can save an old law-editor snapshot. Our reserved display key is
        // ephemeral even if such a snapshot is written back; preserve all actual laws.
        args.Laws.Laws.RemoveAll(static l => l.LawString == MajorBorgDirective);
        if (GameTicker.RunLevel != GameRunLevel.InRound || args.Entity != ent.Owner ||
            !TryComp<MalfAiBorgHackComponent>(ent.Owner, out var hack) ||
            !hack.Installed || hack.Rule is not { } rule || Timing.CurTime >= hack.Deadline ||
            !MajorBorgIdentityValid(hack, rule))
            return;

        var effective = args.Laws.Clone();
        effective.Laws.Insert(0, new SiliconLaw { LawString = MajorBorgDirective, Order = -2, LawIdentifierOverride = "Ω" });
        args.Laws = effective;
    }

    private void OnMajorBorgIonLaws(Entity<MalfAiBorgHackComponent> ent, ref IonStormLawsEvent args)
    {
        // Ion storms clone the effective lawset before applying their own changes. Do not
        // let a random event turn this temporary directive into a permanent law.
        args.Lawset.Laws.RemoveAll(static l => l.LawString == MajorBorgDirective);
    }

    private void OnExamineMajorBorgHack(Entity<MalfAiBorgHackComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Rule != null && args.IsInDetailsRange && !IsRemoving(ent.Owner))
            args.PushText(Loc.GetString("malf-ai-major-borg-examine"));
    }

    private bool CanPurgeMajorBorg(Entity<MalfAiBorgHackComponent> ent, EntityUid user, EntityUid tool) =>
        ent.Comp.Rule != null && CanUseMultitool(ent.Owner, user, tool) &&
        _interaction.InRangeUnobstructed(user, ent.Owner) &&
        TryComp<MalfAiBorgHackComponent>(ent.Owner, out var current) && ReferenceEquals(current, ent.Comp);

    private void OnPurgeMajorBorgVerb(Entity<MalfAiBorgHackComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool || !CanPurgeMajorBorg(ent, user, tool))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-major-borg-purge"),
            Act = () =>
            {
                if (ent.Comp.Rule is { } rule && CanPurgeMajorBorg(ent, user, tool))
                    StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, ent.Comp, rule,
                        new MalfAiBorgResetEvent(ent.Comp.Token)), RecoveryDuration);
            },
        });
    }

    private void OnPurgeMajorBorgHack(Entity<MalfAiBorgHackComponent> ent, ref MalfAiBorgResetEvent args)
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) || ent.Comp.Rule is not { } rule ||
            !ReferenceEquals(rule, attempt.Rule) || args.LinkId != ent.Comp.Token ||
            !CanPurgeMajorBorg(ent, args.User, attempt.Tool))
            return;

        args.Handled = true;
        EndMajorBorgHack(rule);
        _popup.PopupEntity(Loc.GetString("malf-ai-borg-restored"), ent.Owner, args.User);
    }

    private void OnMajorBorgShutdown(Entity<MalfAiBorgHackComponent> ent, ref ComponentShutdown args)
    {
        CancelToolAttempts(ent.Comp);
        if (ent.Comp.Rule is not { } rule || !_majorBorgHacks.TryGetValue(rule, out var current) ||
            !ReferenceEquals(current, ent.Comp))
            return;

        ent.Comp.Rule = null;
        _majorBorgHacks.Remove(rule);
        rule.Window?.MarkDirty();
        if (ent.Comp.Installed && !EntityManager.ShuttingDown && !IsRemoving(ent.Owner))
            RefreshMajorBorgLaws(ent.Owner);
    }

    private void OnMajorBorgMobState(Entity<MalfAiBorgHackComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive && ent.Comp.Rule is { } rule)
            EndMajorBorgHack(rule);
    }
}
