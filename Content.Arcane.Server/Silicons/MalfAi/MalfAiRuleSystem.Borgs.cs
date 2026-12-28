using Content.Arcane.Server.Silicons.Boris;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.NPC.HTN;
using Content.Server.Silicons.Borgs;
using Content.Shared.Emag.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.NPC;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Xenoborgs.Components;
using Content.Trauma.Common.Silicons.Borgs;
using Content.Trauma.Shared.Silicons.Borgs.Components;
using Content.Trauma.Shared.Silicons.Laws;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Arcane.Server.Silicons.MalfAi;

/// <summary>
/// Marks only an accepted alliance for local recovery interactions.
/// </summary>
[RegisterComponent]
public sealed partial class MalfAiBorgLinkComponent : Component
{
    public int LinkId;
}

internal readonly record struct MalfAiBorgIdentity(
    EntityUid Body,
    EntityUid Mind,
    EntityUid Device,
    EntityUid Brain,
    ICommonSession Player);

internal sealed record MalfAiBorgConnection(
    MalfAiBorgIdentity Identity,
    EntityUid Apc,
    EntityUid Controller,
    ICommonSession Owner,
    MalfAiBorgEui Window,
    TimeSpan Deadline)
{
    public MalfAiBorgLinkComponent? Marker;
    public bool Linked => Marker != null;
    public int LastSeconds;
}

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedTransformSystem _borgTransform = default!;
    [Dependency] private NpcFactionSystem _factions = default!;

    private const float BorgRange = 6f;
    private static readonly TimeSpan BorgOfferDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BorgInviteCooldown = TimeSpan.FromSeconds(90);
    private static readonly ProtoId<NpcFactionPrototype> StationFaction = "NanoTrasen";

    internal void InviteBorg(MalfAiRuleComponent rule, EntityUid brain, ICommonSession owner, NetEntity apc)
    {
        if (!CanUseShop(rule, brain, owner, out var role) || role.Completed ||
            role.Specialization == MalfAiSpecialization.None)
            return;

        if (_majorBorgHacks.ContainsKey(rule))
        {
            _popup.PopupCursor(Loc.GetString("malf-ai-major-borg-conflict"), owner);
            return;
        }

        if (rule.Borg != null || Timing.CurTime < rule.BorgReady)
            return;

        if (TryGetEntity(apc, out var resolved) && resolved is { } source && IsLiveLink(rule, source))
        {
            var players = EntityQueryEnumerator<BorgChassisComponent, ActorComponent>();
            while (players.MoveNext(out var uid, out _, out _))
            {
                if (IsRemoving(uid) || HasComp<MalfAiBorgLinkComponent>(uid) || HasComp<MalfAiBorgHackComponent>(uid) ||
                    !InBorgRange(source, uid) ||
                    !TryBorgIdentity(rule, uid, out var borg) || rule.BorgRefusals.Contains(borg.Player.UserId))
                    continue;

                var window = new MalfAiBorgEui(this, uid);
                rule.Borg = new MalfAiBorgConnection(borg, source, brain, owner, window, Timing.CurTime + BorgOfferDuration);
                rule.BorgReady = Timing.CurTime + BorgInviteCooldown;
                _eui.OpenEui(window, borg.Player);
                rule.Window?.MarkDirty();
                return;
            }
        }

        _popup.PopupCursor(Loc.GetString("malf-ai-borg-unavailable"), owner);
    }

    private bool InBorgRange(EntityUid source, EntityUid borg)
    {
        var origin = Transform(source);
        var target = Transform(borg);
        if (origin.GridUid == null || target.GridUid != origin.GridUid)
            return false;

        var delta = origin.ParentUid == target.ParentUid
            ? origin.LocalPosition - target.LocalPosition
            : _borgTransform.GetWorldPosition(origin) - _borgTransform.GetWorldPosition(target);
        return delta.LengthSquared() <= BorgRange * BorgRange;
    }

    private bool TryBorgIdentity(MalfAiRuleComponent rule, EntityUid uid, out MalfAiBorgIdentity identity)
    {
        identity = default;
        if (IsRemoving(uid) || Paused(uid) || !TryComp<ActorComponent>(uid, out var actor) ||
            !TryComp<BorgChassisComponent>(uid, out var chassis) || !chassis.Active || !_mobs.IsAlive(uid) ||
            chassis.BrainEntity is not { } device || IsRemoving(device) || !HasComp<BorgBrainComponent>(device) ||
            HasComp<AiRemoteBrainComponent>(device) || HasComp<BorisControllerComponent>(uid) ||
            HasComp<ActiveNPCComponent>(uid) || HasComp<HTNComponent>(uid) || HasComp<VisitingMindComponent>(uid) ||
            !HasComp<SlavedBorgComponent>(uid) || HasComp<XenoborgComponent>(uid) || HasComp<EmaggedComponent>(uid) ||
            !TryComp<SiliconLawProviderComponent>(uid, out var laws) || laws.Subverted ||
            _stations.GetOwningStation(uid) != rule.Station ||
            Transform(uid).GridUid != Transform(rule.Core).GridUid)
            return false;

        if (!TryComp<NpcFactionMemberComponent>(uid, out var faction))
            return false;

        var factions = faction.Factions;
        if (factions.Count != 1 || !_factions.IsMember((uid, faction), StationFaction) ||
            _factions.IsFactionHostile(StationFaction, (uid, faction)))
            return false;

        var player = actor.PlayerSession;
        if (player.Status != SessionStatus.InGame || player.AttachedEntity != uid || player.UserId == rule.User ||
            !_minds.TryGetMind(player, out var mind, out var data) || IsRemoving(mind) || data.UserId != player.UserId ||
            data.IsVisitingEntity || data.OwnedEntity != uid || data.CurrentEntity != uid ||
            !_minds.TryGetMind(uid, out var current, out _) || current != mind || _roles.MindIsAntagonist(mind) ||
            !_jobs.MindTryGetJobId(mind, out var job) || job != BorgSystem.BorgJobId ||
            !_assignments.TryGetPlayerJobs(rule.Station, player.UserId, out var jobs) || !jobs.Contains(BorgSystem.BorgJobId))
            return false;

        // An MMI can stay installed while its occupant changes.
        var brain = device;
        if (TryComp<MMIComponent>(device, out var mmi))
        {
            var brainSlot = mmi.BrainSlot;
            if (brainSlot.Item is not { } occupant || IsRemoving(occupant))
                return false;
            brain = occupant;
        }

        identity = new MalfAiBorgIdentity(uid, mind, device, brain, player);
        return true;
    }

    private MalfAiRuleComponent? FindBorgRule(EntityUid borg)
    {
        var rules = AllEntityQuery<MalfAiRuleComponent>();
        while (rules.MoveNext(out _, out var rule))
        {
            if (rule.Borg?.Identity.Body == borg)
                return rule;
        }

        return null;
    }

    private bool BorgStillValid(MalfAiRuleComponent rule, MalfAiBorgConnection link, bool losingSource = false) =>
        !link.Window.IsShutDown && link.Window.Player == link.Identity.Player &&
        ReferenceEquals(CompOrNull<MalfAiBorgLinkComponent>(link.Identity.Body), link.Marker) &&
        (losingSource || IsLiveLink(rule, link.Apc)) &&
        TryBorgIdentity(rule, link.Identity.Body, out var current) && current == link.Identity &&
        current.Player == link.Identity.Player &&
        (link.Linked || Timing.CurTime < link.Deadline && InBorgRange(link.Apc, current.Body));

    private bool BorgControllerValid(MalfAiRuleComponent rule, MalfAiBorgConnection link) =>
        CanUseShop(rule, link.Controller, link.Owner, out var role) &&
        (!role.Completed || link.Linked && IsActiveReinforcement(rule)) &&
        role.Specialization != MalfAiSpecialization.None;

    internal bool TryBorgState(MalfAiBorgEui window, EntityUid borg, out bool linked, out int seconds)
    {
        linked = false;
        seconds = 0;
        var rule = FindBorgRule(borg);
        if (rule?.Borg is not { } link || link.Window != window ||
            !BorgControllerValid(rule, link) || !BorgStillValid(rule, link))
            return false;

        linked = link.Linked;
        seconds = linked ? 0 : SecondsLeft(link.Deadline);
        return true;
    }

    internal void RespondBorg(MalfAiBorgEui window, EntityUid borg, bool accept)
    {
        var rule = FindBorgRule(borg);
        if (rule?.Borg is not { } link || link.Window != window || window.Player != link.Identity.Player)
            return;

        if (!BorgControllerValid(rule, link) || !BorgStillValid(rule, link))
        {
            EndBorg(rule);
            return;
        }

        if (!accept)
        {
            rule.BorgRefusals.Add(window.Player.UserId);
            EndBorg(rule);
            return;
        }

        if (link.Linked)
            return;

        link.Marker = EnsureComp<MalfAiBorgLinkComponent>(borg);
        window.StateDirty();
        rule.Window?.MarkDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-borg-accepted"), link.Owner);
    }

    internal void CloseBorg(MalfAiBorgEui window, EntityUid borg)
    {
        var rule = FindBorgRule(borg);
        if (rule?.Borg is not { } link || link.Window != window || window.Player != link.Identity.Player)
            return;

        if (BorgControllerValid(rule, link) && BorgStillValid(rule, link))
            rule.BorgRefusals.Add(window.Player.UserId);
        EndBorg(rule, closed: true);
    }

    internal void CancelBorg(MalfAiRuleComponent rule, EntityUid brain, ICommonSession owner)
    {
        if (rule.Borg is { } link && link.Controller == brain && link.Owner == owner &&
            CanUseShop(rule, brain, owner, out _))
            EndBorg(rule);
    }

    private void TickBorg(MalfAiRuleComponent rule, MalfAiRoleComponent role)
    {
        TickMajorBorgHack(rule, role);
        if (rule.Borg is not { } link)
            return;

        // ActiveTick has already validated the current installation and processed APC losses.
        if (role.Completed && (!link.Linked || !IsActiveReinforcement(rule)) ||
            role.Specialization == MalfAiSpecialization.None || link.Controller != rule.Brain ||
            !TryComp<ActorComponent>(link.Controller, out var actor) || actor.PlayerSession != link.Owner ||
            !BorgStillValid(rule, link))
        {
            EndBorg(rule);
            return;
        }

        if (link.Linked)
            return;

        var seconds = SecondsLeft(link.Deadline);
        if (seconds != link.LastSeconds)
        {
            link.LastSeconds = seconds;
            link.Window.StateDirty();
        }
    }

    private void OnBorgLinkLost(MalfAiRuleComponent rule, EntityUid apc, MalfAiSector sector)
    {
        if (_majorBorgHacks.TryGetValue(rule, out var hack) && hack.Apc == apc)
            EndMajorBorgHack(rule);

        if (rule.Borg is not { } link)
            return;

        var sourceLost = apc == link.Apc;
        if (link.Linked && BorgControllerValid(rule, link) && BorgStillValid(rule, link, sourceLost))
            _popup.PopupCursor(Loc.GetString("malf-ai-borg-loss", ("sector", sector.DisplayName())), link.Identity.Player);

        if (sourceLost)
            EndBorg(rule);
    }

    private MalfAiBorgIdentity? GetBorgSnapshotRecipient(MalfAiRuleComponent rule) =>
        rule.Borg is { Linked: true } link &&
        !rule.BorgRefusals.Contains(link.Identity.Player.UserId) &&
        BorgControllerValid(rule, link) &&
        BorgStillValid(rule, link)
            ? link.Identity
            : null;

    private void NotifyBorgSnapshotEvacuation(MalfAiRuleComponent rule, MalfAiBorgIdentity recipient, EntityUid server)
    {
        if (EntityManager.ShuttingDown || rule.BorgRefusals.Contains(recipient.Player.UserId) ||
            !TryBorgIdentity(rule, recipient.Body, out var current) || current != recipient ||
            current.Player != recipient.Player)
            return;

        var message = StockArea(server) is { } sector
            ? Loc.GetString("malf-ai-snapshot-borg-rescue", ("sector", sector))
            : Loc.GetString("malf-ai-snapshot-borg-rescue-unknown");
        _popup.PopupCursor(message, recipient.Player);
    }

    private void EndBorg(MalfAiRuleComponent rule, bool closed = false, bool notify = true)
    {
        if (rule.Borg is not { } link)
            return;

        // Close invokes Closed synchronously. Invalidate the handle before either callback can run.
        rule.Borg = null;
        if (link.Linked)
            ReleaseSignalAlly(rule, link.Identity.Body);
        if (link.Linked && !TerminatingOrDeleted(link.Identity.Body) &&
            ReferenceEquals(CompOrNull<MalfAiBorgLinkComponent>(link.Identity.Body), link.Marker))
            RemComp<MalfAiBorgLinkComponent>(link.Identity.Body);
        if (!closed && !link.Window.IsShutDown && link.Identity.Player.Status != SessionStatus.Disconnected)
            link.Window.Close();
        rule.Window?.MarkDirty();
        if (notify && !EntityManager.ShuttingDown && CanUseShop(rule, link.Controller, link.Owner, out _))
            _popup.PopupCursor(Loc.GetString("malf-ai-borg-ended"), link.Owner);
    }

    private void DisconnectBorg(EntityUid borg)
    {
        if (TryComp<MalfAiBorgHackComponent>(borg, out var hack) && hack.Rule is { } compromised)
            EndMajorBorgHack(compromised);

        if (FindBorgRule(borg) is { } rule)
            EndBorg(rule);
    }

    [SubscribeLocalEvent]
    private void OnBorgShutdown(Entity<BorgChassisComponent> ent, ref ComponentShutdown args) =>
        DisconnectBorg(ent.Owner);

    [SubscribeLocalEvent]
    private void OnBorgDetached(Entity<BorgChassisComponent> ent, ref PlayerDetachedEvent args) =>
        DisconnectBorg(ent.Owner);

    [SubscribeLocalEvent]
    private void OnBorgBrainRemoved(Entity<BorgChassisComponent> ent, ref BrainRemovedFromBorgEvent args) =>
        DisconnectBorg(ent.Owner);

    [SubscribeLocalEvent]
    private void OnBorgMobState(MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive && HasComp<BorgChassisComponent>(args.Target) && FindBorgRule(args.Target) is { } rule)
            EndBorg(rule);
    }
}
