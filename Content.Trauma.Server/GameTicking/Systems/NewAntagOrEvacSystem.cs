// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.RoundEnd;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind;
using Content.Trauma.Common.GameTicking;
using Content.Trauma.Shared.GameTicking.Rules;

using System.Linq; // Arcane

namespace Content.Trauma.Server.GameTicking.Systems;

public sealed partial class NewAntagOrEvacSystem : CommonNewAntagOrEvacSystem
{
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private RoundEndSystem _roundEndSystem = default!;

    public override void SpawnNewAntagIfBelowPercent(EntityUid uid, TimeSpan countDownTime, bool cantRecall, bool endIfUnderPercent = true)
    {
        // Arcane-Start
        if (_ticker.RunLevel != GameRunLevel.InRound || TerminatingOrDeleted(uid) ||
            EntityManager.IsQueuedForDeletion(uid) || !HasComp<GameRuleComponent>(uid) ||
            !HasComp<ActiveGameRuleComponent>(uid))
            return;
        // Arcane-End

        if (!TryComp<NewAntagOrEvacComponent>(uid, out var comp))
        {
            Log.Error($"Tried to SpawnNewAntagIfBelowPercent on entity: {ToPrettyString(uid)} but it didn't have NewAntagOrEvacComponent");
            return;
        }

        // Arcane-Start: No population baseline means there is no meaningful ratio.
        if (comp.PlayersOnStart <= 0)
            return;
        // Arcane-End

        // Arcane-Edit-Start: Do not start a second copy of an already added scheduler.
        if ((float)_mind.GetAliveHumans().Count / comp.PlayersOnStart >= comp.Percent)
        {
            if (!_ticker.GetAddedGameRules(comp.Event).Any())
                _ticker.StartGameRule(comp.Event);
        }
        // Arcane-Edit-End
        else if (endIfUnderPercent)
            _roundEndSystem.RequestRoundEnd(countdownTime: countDownTime, cantRecall: cantRecall);
    }

    [SubscribeLocalEvent]
    private void OnGameRuleStarted(Entity<NewAntagOrEvacComponent> ent, ref GameRuleStartedEvent args)
    {
        // Arcane-Edit-Start: Rules started during setup do not yet have their round-start players.
        ent.Comp.PlayersOnStart = _ticker.RunLevel == GameRunLevel.InRound
            ? _mind.GetAliveHumans().Count
            : 0;
        // Arcane-Edit-End
    }

    // Arcane-Start
    [SubscribeLocalEvent]
    private void OnRunLevelChanged(GameRunLevelChangedEvent args)
    {
        if (args.New != GameRunLevel.InRound || args.Old == GameRunLevel.InRound)
            return;

        int? playersOnStart = null;
        var query = EntityQueryEnumerator<NewAntagOrEvacComponent, ActiveGameRuleComponent, GameRuleComponent>();
        while (query.MoveNext(out var uid, out var comp, out _, out _))
        {
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            playersOnStart ??= _mind.GetAliveHumans().Count;
            comp.PlayersOnStart = playersOnStart.Value;
        }
    }
    // Arcane-End
}
