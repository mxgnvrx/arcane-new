using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [SubscribeLocalEvent]
    private void OnRunLevelChanged(GameRunLevelChangedEvent args)
    {
        // EndRound builds the scoreboard synchronously, before the next ActiveTick.
        if (args.Old != GameRunLevel.InRound || args.New != GameRunLevel.PostRound)
            return;

        var rules = QueryRulesForCleanup();
        while (rules.MoveNext(out var uid, out var rule, out _, out _))
        {
            if (!IsRemoving(uid))
                ResolveFinalContainment(rule);

            if (!rule.Cured && rule.Mind != null && !HasAiAssignment(rule))
            {
                ClearRule(rule);
                continue;
            }

            TryResolveOutcome(rule, MalfAiOutcome.Defended);
            ClearIncident(rule);
            ClearRecovery(rule);
            Release(rule, cleanup: true);
        }
    }

    private void ResolveFinalContainment(MalfAiRuleComponent rule)
    {
        // The last repair can precede the next incident tick. Never run a pulse or landing during scoring.
        if (rule.Outcome != MalfAiOutcome.Won || rule.Crisis != MalfAiCrisisOutcome.Pending ||
            rule.NextIncidentTick == null || !HasLiveStation(rule.Station))
            return;

        var contained = rule.Route switch
        {
            MalfAiRoute.Takeover => rule.CrisisDeadline != default && !HasRemainingBlackout(rule),
            MalfAiRoute.Extraction => SignalSourcesCleared(rule),
            _ => false,
        };
        if (contained)
            rule.Crisis = MalfAiCrisisOutcome.Contained;
    }

    private static bool TryResolveOutcome(MalfAiRuleComponent rule, MalfAiOutcome outcome)
    {
        if (rule.Mind == null || rule.Outcome != MalfAiOutcome.Pending)
            return false;

        rule.Outcome = outcome;
        return true;
    }

    private void TickFinale(MalfAiRuleComponent rule, MalfAiRoleComponent role, EntityUid brain, float dt)
    {
        // TickNetwork has already removed dead links. Only the locked set can sustain this attempt.
        if (rule.FinaleLinks.Count < rule.Required)
        {
            AbortFinale(rule);
            return;
        }

        var previous = (int) rule.Held;
        rule.Held += dt;
        if (rule.Held < rule.FinaleDuration)
        {
            TickFinaleHints(rule);
            if (previous != (int) rule.Held)
                rule.Window?.MarkDirty();
            return;
        }

        if (GameTicker.RunLevel != GameRunLevel.InRound || EntityManager.ShuttingDown ||
            IsRemoving(rule.Station) || !TryResolveOutcome(rule, MalfAiOutcome.Won))
            return;

        // Completing the objective invalidates the controller check and closes the voluntary link.
        rule.BorgAssisted = rule.Borg is { Linked: true } link &&
            BorgControllerValid(rule, link) && BorgStillValid(rule, link);
        role.Completed = true;
        ClearSnapshot(rule);
        if (rule.Mind is { } mind && TryComp<MindComponent>(mind, out var data) &&
            _minds.TryGetObjectiveComp<MalfAiHoldConditionComponent>(mind, out var condition, data))
            condition.Completed = true;
        rule.Finalizing = false;
        rule.AnnouncedAreas.Clear();
        rule.FinaleStage = 0;
        rule.BorgReady = TimeSpan.Zero;
        EndBorg(rule, notify: false);
        EndMajorBorgHack(rule);
        ClearMajorDefense(rule);
        rule.Window?.MarkDirty();

        var transmitted = rule.Route == MalfAiRoute.Extraction;
        if (transmitted)
            _chat.DispatchStationAnnouncement(rule.Station, Loc.GetString("malf-ai-transmission-success"));
        // Transfer disabled machinery to the winning circuit before removing its ability lease.
        // Otherwise it briefly has neither owner nor power, and misses the post-win isolation.
        StartIncident(rule);
        ClearMajorSabotage(rule, null);
        ClearOccupation(rule);
        if (!transmitted)
        {
            var announcement = Loc.GetString("malf-ai-finale-success");
            var areas = new List<string>();
            foreach (var key in rule.FinaleLinks)
            {
                if (!HasComp<MalfAiBlackoutComponent>(key) && !HasComp<MalfAiBlackoutSourceComponent>(key))
                    continue;
                var area = StockArea(key) ?? new MalfAiSector(GetNetEntity(key), string.Empty).DisplayName();
                if (!areas.Contains(area))
                    areas.Add(area);
            }
            if (areas.Count > 0)
                announcement += " " + Loc.GetString("malf-ai-finale-areas", ("areas", string.Join(", ", areas)));
            _chat.DispatchStationAnnouncement(rule.Station, announcement);
        }
        _popup.PopupCursor(Loc.GetString(transmitted ? "malf-ai-transmission-complete" : "malf-ai-complete"), brain);
        rule.FinaleLinks.Clear();
        rule.Fragments.Clear();
    }

    private void StartIncident(MalfAiRuleComponent rule)
    {
        var crew = 0;
        var players = EntityQueryEnumerator<ActorComponent, MobStateComponent>();
        while (players.MoveNext(out var uid, out var actor, out var mob))
        {
            var session = actor.PlayerSession;
            if (session.UserId != rule.User && session.Status == SessionStatus.InGame &&
                _mobs.IsAlive(uid, mob) && _stations.GetOwningStation(uid) == rule.Station &&
                _assignments.TryGetPlayerJobs(rule.Station, session.UserId, out var jobs) && jobs.Count > 0)
                crew++;
        }

        var limit = IncidentLimit(crew);
        rule.Crisis = MalfAiCrisisOutcome.Pending;
        rule.NextIncidentTick = Timing.CurTime + TimeSpan.FromSeconds(1);
        if (rule.Route == MalfAiRoute.Takeover)
        {
            // Infrastructure failures can cover more districts than armed drone landings.
            StartBlackout(rule, new List<EntityUid>(rule.FinaleLinks), 2 * limit + 1);
            return;
        }

        // A transmission can finish on reserves. Never target a repaired source.
        var sources = new List<EntityUid>(rule.Fragments.Keys);
        foreach (var key in rule.FinaleLinks)
        {
            if (sources.Count >= MalfAiRuleComponent.RequiredFragments)
                break;
            if (!rule.Fragments.ContainsKey(key))
                sources.Add(key);
        }
        // A perfect transmission rewards defending both reserve links, even on a small station.
        if (rule.FinaleLinks.Count >= rule.Required + 2)
            limit = Math.Min(limit + 1, MalfAiRuleComponent.RequiredFragments);
        StartSignal(rule, sources, limit);
    }

    internal static int IncidentLimit(int crew) => crew switch
    {
        < 15 => 1,
        < 30 => 2,
        _ => 3,
    };

    private void TickIncident(MalfAiRuleComponent rule)
    {
        if (rule.FuseExpiry is { } expiry && (Timing.CurTime >= expiry || !HasLiveStation(rule.Station)))
            ClearCrisisFuses(rule);
        if (rule.NextIncidentTick is not { } next || Timing.CurTime < next)
            return;
        if (IsRemoving(rule.Station))
        {
            ClearIncident(rule);
            return;
        }

        // Keep the cadence anchored to victory. Rounding each interval to a whole tick drifts over a minute.
        rule.NextIncidentTick = next + TimeSpan.FromSeconds(1);
        if (rule.NextIncidentTick <= Timing.CurTime)
            rule.NextIncidentTick = Timing.CurTime + TimeSpan.FromSeconds(1);
        if (rule.Route == MalfAiRoute.Takeover)
            TickBlackout(rule);
        else
            TickSignal(rule);
    }

    private void ClearIncident(MalfAiRuleComponent rule)
    {
        ClearCrisisFuses(rule);
        if (rule.NextIncidentTick == null)
            return;

        rule.NextIncidentTick = null;
        if (rule.Route == MalfAiRoute.Takeover)
            ClearBlackout(rule);
        else
            ClearSignal(rule);
    }

    private int LiveFinaleLinks(MalfAiRuleComponent rule)
    {
        var count = 0;
        foreach (var uid in rule.FinaleLinks)
        {
            if (IsLiveLink(rule, uid))
                count++;
        }
        return count;
    }

    private void TickFinaleHints(MalfAiRuleComponent rule)
    {
        var stage = rule.Held >= rule.FinaleDuration * 2f / 3f
            ? 2
            : rule.Held >= rule.FinaleDuration / 3f
                ? 1
                : 0;
        if (stage <= rule.FinaleStage)
            return;

        rule.FinaleStage = stage;
        rule.Window?.MarkDirty();
        if (GameTicker.RunLevel != GameRunLevel.InRound || EntityManager.ShuttingDown || IsRemoving(rule.Station))
            return;

        var needed = LiveFinaleLinks(rule) - rule.Required + 1;
        if (needed <= 0)
            return;

        var seconds = Math.Max(1, (int) MathF.Ceiling(rule.FinaleDuration - rule.Held));
        var message = Loc.GetString(rule.Route == MalfAiRoute.Extraction
            ? "malf-ai-transmission-update"
            : "malf-ai-finale-update", ("needed", needed), ("seconds", seconds));
        if (stage >= 2)
            message += " " + (TryPickFinaleArea(rule, out var area)
                ? Loc.GetString("malf-ai-finale-area", ("area", area))
                : Loc.GetString("malf-ai-finale-locate"));

        _chat.DispatchCompactStationAnnouncement(rule.Station, message, playDefaultSound: false);
    }

    private bool TryPickFinaleArea(MalfAiRuleComponent rule, [NotNullWhen(true)] out string? area)
    {
        area = null;
        var seen = new HashSet<string>();
        var count = 0;
        var fresh = false;
        foreach (var uid in rule.FinaleLinks)
        {
            if (!IsLiveLink(rule, uid))
                continue;

            if (StockArea(uid) is not { } candidate || !seen.Add(candidate))
                continue;

            // Repeating the opening locations can leave the third required target entirely hidden.
            if (!rule.AnnouncedAreas.Contains(candidate))
            {
                if (!fresh)
                    count = 0;
                fresh = true;
            }
            else if (fresh)
                continue;

            if (++count == 1 || RobustRandom.Next(count) == 0)
                area = candidate;
        }

        return area != null;
    }
}

/// <summary>
/// Reports every Malf AI assignment once, including paused rules skipped by GameRuleSystem's round-end query.
/// </summary>
public sealed partial class MalfAiRoundEndSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnRoundEndText(ref RoundEndTextAppendEvent args)
    {
        var rules = AllEntityQuery<MalfAiRuleComponent>();
        while (rules.MoveNext(out var uid, out var rule))
            AppendRoundEndText((uid, rule), ref args);
    }

    private void AppendRoundEndText(Entity<MalfAiRuleComponent> rule, ref RoundEndTextAppendEvent args)
    {
        // Ended rules can outlive their mind role. Never report a failed assignment.
        if (rule.Comp.Outcome == MalfAiOutcome.Pending)
            return;

        var result = rule.Comp.Outcome switch
        {
            MalfAiOutcome.Won => Loc.GetString("malf-ai-round-won"),
            MalfAiOutcome.Defended => Loc.GetString("malf-ai-round-defended"),
            _ => Loc.GetString("malf-ai-round-cancelled"),
        };
        var route = rule.Comp.Route switch
        {
            MalfAiRoute.Takeover => Loc.GetString("malf-ai-round-takeover"),
            MalfAiRoute.Extraction => Loc.GetString("malf-ai-round-extraction"),
            _ => Loc.GetString("malf-ai-round-undecided"),
        };
        args.AddLine(Loc.GetString("malf-ai-round-result", ("result", result), ("route", route)));
        if (rule.Comp.Crisis == MalfAiCrisisOutcome.Contained)
            args.AddLine(Loc.GetString("malf-ai-round-crisis-contained"));
        else if (rule.Comp.Crisis == MalfAiCrisisOutcome.Breached)
            args.AddLine(Loc.GetString("malf-ai-round-crisis-breached", ("count", rule.Comp.FailedCircuits)));
        if (rule.Comp.Cured)
            args.AddLine(Loc.GetString("malf-ai-round-cured"));
        if (rule.Comp.BorgAssisted)
            args.AddLine(Loc.GetString("malf-ai-round-borg-assisted"));
        args.AddLine(Loc.GetString("malf-ai-round-stats",
            ("captures", rule.Comp.Captures),
            ("repairs", rule.Comp.Repairs),
            ("aborts", rule.Comp.Aborts),
            ("cpu", rule.Comp.CpuSpent)));
    }
}
