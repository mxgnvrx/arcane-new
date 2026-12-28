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
            rule.NextIncidentTick == null)
            return;

        if (!HasLiveStation(rule.Station))
            rule.Crisis = MalfAiCrisisOutcome.Interrupted;
        else if (SignalSourcesCleared(rule))
            rule.Crisis = MalfAiCrisisOutcome.Contained;
        else if (!FinaleControllerLive(rule))
            rule.Crisis = InstalledCoreOperational(rule) ? MalfAiCrisisOutcome.Interrupted : MalfAiCrisisOutcome.Contained;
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

        // Victory is a historical fact. The installed AI can still defend its active return signal.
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
        if (rule.Target != null)
            CancelCapture(rule, brain);
        if (rule.Borg is not { Linked: true })
        {
            rule.BorgReady = TimeSpan.Zero;
            EndBorg(rule, notify: false);
        }
        rule.Window?.MarkDirty();
        _chat.DispatchStationAnnouncement(rule.Station, Loc.GetString("malf-ai-transmission-success"));
        StartIncident(rule);
        // Blackout already owns its own leases; don't revoke the current active protection or an existing ally.
        ClearMajorSabotage(rule, null);
        ClearOccupation(rule);
        _popup.PopupCursor(Loc.GetString("malf-ai-transmission-complete"), brain);
        rule.Fragments.Clear();
        if (!IsActiveReinforcement(rule))
        {
            ClearBlackout(rule);
            EndBorg(rule, notify: false);
            EndMajorBorgHack(rule);
            ClearMajorDefense(rule);
        }
    }

    private int LiveAssignedCrew(MalfAiRuleComponent rule)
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

        return crew;
    }

    private void StartIncident(MalfAiRuleComponent rule)
    {
        var limit = IncidentLimit(LiveAssignedCrew(rule));
        rule.Crisis = MalfAiCrisisOutcome.Pending;
        // Prefer live original fragment sources, then the keys that actually sustained transmission.
        // Never create additional landing points outside the committed network.
        var sources = new List<EntityUid>(rule.Fragments.Keys);
        foreach (var key in rule.FinaleLinks)
        {
            if (!rule.Fragments.ContainsKey(key))
                sources.Add(key);
        }
        if (rule.FinaleLinks.Count >= rule.Required + rule.FinaleReserves && rule.FinaleReserves >= 2)
            limit = Math.Min(limit + 1, MalfAiRuleComponent.RequiredFragments);
        StartSignal(rule, sources, limit);
    }

    internal static int IncidentLimit(int crew) => crew switch
    {
        < 15 => 1,
        < 30 => 2,
        _ => 3,
    };

    private bool FinaleControllerLive(MalfAiRuleComponent rule) =>
        !rule.Cured && rule.Brain is { } brain && rule.BackupUntil == null &&
        ReferenceEquals(FindRule(brain), rule) &&
        _config.GetCVar(Content.Arcane.Common.CCVar.ArcaneCVars.MalfAiEnabled) &&
        TryController(rule, out var current, out var core, out _) && current == brain && core == rule.Core;

    // Score loss of the actor/session separately from actual physical neutralization.
    // This is not permission to sustain waves without a valid active controller.
    private bool InstalledCoreOperational(MalfAiRuleComponent rule) =>
        rule.Brain is { } brain && !IsRemoving(brain) && _mobs.IsAlive(brain) &&
        _ai.TryGetCore(brain, out var holder) && holder.Owner == rule.Core && !IsRemoving(holder.Owner) &&
        _ai.TryGetHeld(holder, out var held) && held == brain && Transform(holder.Owner).Anchored &&
        TryComp<Content.Server.Power.Components.ApcPowerReceiverComponent>(holder.Owner, out var receiver) &&
        _power.IsPoweredCalculate(receiver);

    private void TickIncident(MalfAiRuleComponent rule)
    {
        if (rule.FuseExpiry is { } expiry && (Timing.CurTime >= expiry || !HasLiveStation(rule.Station)))
            ClearCrisisFuses(rule);
        if (rule.NextIncidentTick is not { } next)
            return;
        if (!HasLiveStation(rule.Station))
        {
            StopReinforcements(rule);
            ClearIncident(rule);
            return;
        }
        if (!FinaleControllerLive(rule))
        {
            if (rule.Outcome == MalfAiOutcome.Won)
                StopReinforcements(rule, interrupted: InstalledCoreOperational(rule));
            else
                ClearBlackout(rule);
            return;
        }
        if (Timing.CurTime < next)
            return;

        // Skip missed intervals. A stalled server must not replay old waves.
        rule.NextIncidentTick = Timing.CurTime + TimeSpan.FromSeconds(1);
        if (rule.Outcome == MalfAiOutcome.Won)
            TickSignal(rule);
        if (rule.Finalizing || IsActiveReinforcement(rule))
            TickBlackout(rule);
    }

    private void ClearIncident(MalfAiRuleComponent rule)
    {
        if (GameTicker.RunLevel == GameRunLevel.InRound && rule.Crisis == MalfAiCrisisOutcome.Pending)
            rule.Crisis = GradeStoppedReinforcement(rule, interrupted: true);
        ClearCrisisFuses(rule);
        rule.NextIncidentTick = null;
        ClearBlackout(rule);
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
        var message = Loc.GetString("malf-ai-transmission-update", ("needed", needed), ("seconds", seconds));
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

            if (GetFragmentSourceArea(rule, uid)?.Name is not { } candidate || !seen.Add(candidate))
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
        else if (rule.Comp.Crisis == MalfAiCrisisOutcome.Pending && rule.Comp.Outcome == MalfAiOutcome.Won)
            args.AddLine(Loc.GetString("malf-ai-round-crisis-ongoing"));
        else if (rule.Comp.Crisis == MalfAiCrisisOutcome.Interrupted)
            args.AddLine(Loc.GetString("malf-ai-round-crisis-interrupted"));
        if (rule.Comp.SignalWaves > 0)
            args.AddLine(Loc.GetString("malf-ai-round-signal-waves", ("count", rule.Comp.SignalWaves)));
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
