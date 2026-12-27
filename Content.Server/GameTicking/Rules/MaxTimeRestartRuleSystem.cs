using System.Threading;
using Content.Server.GameTicking.Rules.Components;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
using Timer = Robust.Shared.Timing.Timer;

using Content.Server.RoundEnd; // Arcane-Edit: using Content.Server.Chat.Managers > using Content.Server.RoundEnd

namespace Content.Server.GameTicking.Rules;

/// <summary>
/// Handles rules that force the round to restart after a given time.
/// </summary>
/// <seealso cref="MaxTimeRestartRuleComponent"/>
public sealed partial class MaxTimeRestartRuleSystem : GameRuleSystem<MaxTimeRestartRuleComponent>
{
    [Dependency] private RoundEndSystem _roundEnd = default!; // Arcane-Edit: IChatManager > RoundEndSystem

    protected override void Started(Entity<MaxTimeRestartRuleComponent, GameRuleComponent> ent, ref GameRuleStartedEvent args)
    {
        base.Started(ent, ref args);

        if (GameTicker.RunLevel == GameRunLevel.InRound)
            RestartTimer(ent, ent.Comp1); // Arcane-Edit: RestartTimer(ent.Comp1) > RestartTimer(ent, ent.Comp1)
    }

    protected override void Ended(Entity<MaxTimeRestartRuleComponent> rule, ref GameRuleEndedEvent args)
    {
        base.Ended(rule, ref args);

        StopTimer(rule);
    }

    public void RestartTimer(EntityUid uid, MaxTimeRestartRuleComponent component) // Arcane-Edit: RestartTimer(component) > RestartTimer(uid, component)
    {
        // TODO FULL GAME SAVE
        component.TimerCancel.Cancel();
        component.TimerCancel.Dispose(); // Arcane
        component.TimerCancel = new CancellationTokenSource();
        Timer.Spawn(component.RoundMaxTime, () => TimerFired(uid, component), component.TimerCancel.Token); // Arcane-Edit: TimerFired(component) > TimerFired(uid, component)
    }

    public void StopTimer(MaxTimeRestartRuleComponent component)
    {
        component.TimerCancel.Cancel();
    }

    // Arcane-Edit-Start
    private void TimerFired(EntityUid uid, MaxTimeRestartRuleComponent component)
    {
        if (GameTicker.RunLevel != GameRunLevel.InRound || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            !HasComp<ActiveGameRuleComponent>(uid) || !HasComp<GameRuleComponent>(uid) ||
            !RuleQuery.TryComp(uid, out var current) || current != component)
            return;

        _roundEnd.EndRound(component.RoundEndDelay, Loc.GetString("rule-time-has-run-out"),
            Loc.GetString("rule-restarting-in-seconds", ("seconds", (int)component.RoundEndDelay.TotalSeconds)));
    }
    // Arcane-Edit-End

    [SubscribeLocalEvent]
    private void RunLevelChanged(GameRunLevelChangedEvent args)
    {
        var query = EntityQueryEnumerator<MaxTimeRestartRuleComponent, GameRuleComponent>();
        while (query.MoveNext(out var uid, out var timer, out var gameRule))
        {
            if (!GameTicker.IsGameRuleActive((uid, gameRule)))
                continue; // Arcane-Edit: return > continue

            switch (args.New)
            {
                case GameRunLevel.InRound:
                    RestartTimer(uid, timer); // Arcane-Edit: RestartTimer(timer) > RestartTimer(uid, timer)
                    break;
                case GameRunLevel.PreRoundLobby:
                case GameRunLevel.PostRound:
                    StopTimer(timer);
                    break;
            }
        }
    }
}
