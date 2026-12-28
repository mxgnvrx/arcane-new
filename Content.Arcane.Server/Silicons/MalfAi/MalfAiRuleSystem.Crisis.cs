using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Goobstation.Shared.GameTicking.Rules;
using Content.Server.Communications;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.RoundEnd;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared.CCVar;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;
using Content.Shared.Verbs;
using Content.Shared.Wires;
using Robust.Shared.Map.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

internal enum MalfAiCrisisOutcome : byte
{
    None,
    Pending,
    Contained,
    Breached,
    Interrupted,
}

public sealed partial class MalfAiRuleComponent
{
    internal MalfAiCrisisOutcome Crisis;
    internal TimeSpan CrisisDeadline;
    internal int FailedCircuits;
    internal TimeSpan? FuseExpiry;
    internal readonly HashSet<EntityUid> Fuses = [];
}

/// <summary>Local breaker interlock, not a second power source or an EMP.</summary>
[RegisterComponent]
public sealed partial class MalfAiTrippedFuseComponent : Component
{
    internal MalfAiRuleComponent Rule = default!;
    internal TimeSpan Expires;
}

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private ApcSystem _crisisApc = default!;
    [Dependency] private RoundEndSystem _crisisRoundEnd = default!;
    [Dependency] private EmergencyShuttleSystem _crisisShuttle = default!;

    internal static readonly TimeSpan CrisisContainmentWindow = TimeSpan.FromSeconds(90);
    internal static readonly TimeSpan FuseResetTimeout = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan CrisisEvacArrival = TimeSpan.FromMinutes(5);

    private void InitializeCrisisFuses()
    {
        SubscribeLocalEvent<MalfAiTrippedFuseComponent, ApcToggleMainBreakerAttemptEvent>(OnFuseBreaker);
        SubscribeLocalEvent<MalfAiTrippedFuseComponent, ExaminedEvent>(OnFuseExamine);
        SubscribeLocalEvent<MalfAiTrippedFuseComponent, GetVerbsEvent<AlternativeVerb>>(OnFuseVerb);
        SubscribeLocalEvent<MalfAiTrippedFuseComponent, MalfAiRepairEvent>(OnFuseReset);
        SubscribeLocalEvent<MalfAiTrippedFuseComponent, ComponentShutdown>(OnFuseShutdown);
    }

    private bool HasLiveStation(EntityUid station)
    {
        if (IsRemoving(station) || !TryComp<StationDataComponent>(station, out var data))
            return false;

        // Check actual station-owned grids, not non-owned member grids like cargo shuttles or split debris.
        foreach (var grid in data.OwnedGrids)
        {
            if (!IsRemoving(grid) && HasComp<MapGridComponent>(grid))
                return true;
        }

        return false;
    }

    private bool HasActiveBlobOutbreak()
    {
        var query = EntityQueryEnumerator<BlobRuleComponent, ActiveGameRuleComponent>();
        while (query.MoveNext(out var uid, out var blob, out _))
        {
            if (!IsRemoving(uid) && blob.Stage != BlobStage.Default)
                return true;
        }

        return false;
    }

    private bool IsCrisisEvacuationBlocked(EntityUid station)
    {
        if (HasActiveBlobOutbreak())
            return true;

        var consoleUid = station;
        CommunicationsConsoleComponent? console = null;
        var consoles = EntityQueryEnumerator<CommunicationsConsoleComponent>();
        while (consoles.MoveNext(out var uid, out var comp))
        {
            if (IsRemoving(uid) || !comp.CanShuttle || _stations.GetOwningStation(uid) != station)
                continue;

            consoleUid = uid;
            console = comp;
            break;
        }

        var attempt = new CommunicationConsoleCallShuttleAttemptEvent(
            consoleUid,
            console ?? new CommunicationsConsoleComponent(),
            null);
        RaiseLocalEvent(ref attempt);
        return attempt.Cancelled;
    }

    private void ContainStation(MalfAiRuleComponent rule)
    {
        if (rule.Crisis != MalfAiCrisisOutcome.Pending || !HasLiveStation(rule.Station))
            return;

        rule.Crisis = MalfAiCrisisOutcome.Contained;
        if (rule.Route == MalfAiRoute.Takeover)
            _chat.DispatchCompactStationAnnouncement(rule.Station, Loc.GetString("malf-ai-crisis-contained"),
                playDefaultSound: false);
    }

    private void BreachStation(MalfAiRuleComponent rule, List<EntityUid> nodes)
    {
        // The antagonistic victory was awarded at transmission/takeover. This is the crew's
        // independent containment outcome, not another way to win or cancel the AI's objective.
        if (rule.Crisis != MalfAiCrisisOutcome.Pending || rule.Outcome != MalfAiOutcome.Won ||
            GameTicker.RunLevel != GameRunLevel.InRound || !HasLiveStation(rule.Station))
            return;

        var sectors = new List<string>(nodes.Count);
        foreach (var uid in nodes)
        {
            if (IsRemoving(uid) || _stations.GetOwningStation(uid) != rule.Station ||
                !TryComp<ApcComponent>(uid, out var apc) || !apc.MainBreakerEnabled ||
                !TryComp<PowerNetworkBatteryComponent>(uid, out var battery) || HasComp<MalfAiTrippedFuseComponent>(uid))
                continue;

            _crisisApc.ApcToggleBreaker(uid, apc, battery);
            var fuse = AddComp<MalfAiTrippedFuseComponent>(uid);
            fuse.Rule = rule;
            fuse.Expires = Timing.CurTime + FuseResetTimeout;
            rule.Fuses.Add(uid);
            rule.FuseExpiry = fuse.Expires;
            _sparks.DoSparks(uid, maxSparks: 3);
            var sector = new MalfAiSector(GetNetEntity(uid), StockArea(uid) ?? string.Empty).DisplayName();
            if (!sectors.Contains(sector))
                sectors.Add(sector);
        }

        if (rule.Fuses.Count == 0)
        {
            ContainStation(rule);
            return;
        }

        rule.Crisis = MalfAiCrisisOutcome.Breached;
        rule.FailedCircuits = rule.Fuses.Count;
        _chat.DispatchStationAnnouncement(rule.Station, Loc.GetString("malf-ai-crisis-breached",
            ("sectors", string.Join(", ", sectors))));
        RequestCrisisEvacuation(rule.Station, rule.Crisis);
    }

    // The upstream emergency-shuttle timer is global: refuse to hijack another station's
    // evacuation, recall policy, or timer, and never fall back to a hard round end.
    internal bool RequestCrisisEvacuation(EntityUid station, MalfAiCrisisOutcome crisis = MalfAiCrisisOutcome.None)
    {
        if (GameTicker.RunLevel != GameRunLevel.InRound || !HasLiveStation(station) ||
            !_config.GetCVar(CCVars.EmergencyShuttleEnabled) || _crisisShuttle.EmergencyShuttleArrived ||
            !TryComp<StationEmergencyShuttleComponent>(station, out var home) ||
            home.EmergencyShuttle is not { } shuttle || IsRemoving(shuttle) || !HasComp<ShuttleComponent>(shuttle))
            return false;

        var stations = AllEntityQuery<StationEmergencyShuttleComponent>();
        while (stations.MoveNext(out var uid, out var other))
        {
            if (uid != station && !IsRemoving(uid) && other.EmergencyShuttle is { } second && !IsRemoving(second))
                return false;
        }

        if (IsCrisisEvacuationBlocked(station))
            return false;

        if (_crisisRoundEnd.IsRoundEndRequested())
        {
            // Only a committed breach locks an existing evacuation. Keep its timer and cooldown intact.
            if (crisis == MalfAiCrisisOutcome.Breached && !_crisisRoundEnd.CantRecall &&
                _crisisRoundEnd.ExpectedCountdownEnd != null)
            {
                _crisisRoundEnd.CantRecall = true;
                RaiseLocalEvent(RoundEndSystemChangedEvent.Default);
            }

            return false;
        }

        _crisisRoundEnd.RequestRoundEnd(CrisisEvacArrival, checkCooldown: false, cantRecall: true);
        return _crisisRoundEnd.IsRoundEndRequested();
    }

    private bool IsFuseActive(MalfAiTrippedFuseComponent fuse) =>
        Timing.CurTime < fuse.Expires && fuse.Rule is { } rule && HasLiveStation(rule.Station);

    private void OnFuseBreaker(Entity<MalfAiTrippedFuseComponent> ent, ref ApcToggleMainBreakerAttemptEvent args)
    {
        if (IsFuseActive(ent.Comp) && TryComp<ApcComponent>(ent, out var apc) && !apc.MainBreakerEnabled)
            args.Cancelled = true;
    }

    private void OnFuseExamine(Entity<MalfAiTrippedFuseComponent> ent, ref ExaminedEvent args)
    {
        if (IsFuseActive(ent.Comp))
            args.PushText(Loc.GetString("malf-ai-crisis-fuse-examine", ("seconds", SecondsLeft(ent.Comp.Expires))));
    }

    private bool CanResetFuse(Entity<MalfAiTrippedFuseComponent> ent, EntityUid user, EntityUid tool)
        => TryComp<MalfAiTrippedFuseComponent>(ent.Owner, out var current) && ReferenceEquals(current, ent.Comp) &&
           IsFuseActive(ent.Comp) && CanUseMultitool(ent.Owner, user, tool) &&
           TryComp<WiresPanelComponent>(ent.Owner, out var panel) && panel.Open;

    private void OnFuseVerb(Entity<MalfAiTrippedFuseComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool || !CanResetFuse(ent, user, tool))
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-crisis-fuse-reset"),
            Act = () =>
            {
                if (CanResetFuse(ent, user, tool))
                    StartToolAttempt(user, new ToolAttempt(ent, tool, ent.Comp, ent.Comp.Rule, new MalfAiRepairEvent()),
                        TimeSpan.FromSeconds(5));
            },
        });
    }

    private void OnFuseReset(Entity<MalfAiTrippedFuseComponent> ent, ref MalfAiRepairEvent args)
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) || !CanResetFuse(ent, args.User, attempt.Tool))
            return;
        args.Handled = true;
        RemComp<MalfAiTrippedFuseComponent>(ent.Owner);
        _popup.PopupEntity(Loc.GetString("malf-ai-crisis-fuse-ready"), ent.Owner, args.User);
    }

    private void OnFuseShutdown(Entity<MalfAiTrippedFuseComponent> ent, ref ComponentShutdown args)
    {
        CancelToolAttempts(ent.Comp);
        ent.Comp.Rule?.Fuses.Remove(ent.Owner);
    }

    private void ClearCrisisFuses(MalfAiRuleComponent rule)
    {
        rule.FuseExpiry = null;
        foreach (var uid in new List<EntityUid>(rule.Fuses))
        {
            if (!TerminatingOrDeleted(uid) && TryComp<MalfAiTrippedFuseComponent>(uid, out var fuse) &&
                ReferenceEquals(fuse.Rule, rule))
                RemComp<MalfAiTrippedFuseComponent>(uid);
        }
        // Unlatch only our fuse. Do not energize a breaker that the crew/EMP may want left off.
        rule.Fuses.Clear();
    }
}
