using System.Threading;
using Content.Server.GameTicking.Rules.Components;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
using Robust.Server.Player;
using Robust.Shared.Player;
using Timer = Robust.Shared.Timing.Timer;

using Content.Server.RoundEnd; // Arcane-Edit: using Content.Server.Chat.Managers > using Content.Server.RoundEnd

namespace Content.Server.GameTicking.Rules;

public sealed partial class InactivityTimeRestartRuleSystem : GameRuleSystem<InactivityRuleComponent>
{
    [Dependency] private RoundEndSystem _roundEnd = default!; // Arcane-Edit: IChatManager > RoundEndSystem
    [Dependency] private IPlayerManager _playerManager = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GameRunLevelChangedEvent>(RunLevelChanged);
        _playerManager.PlayerStatusChanged += PlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _playerManager.PlayerStatusChanged -= PlayerStatusChanged;
    }

    // Arcane-Start
    protected override void Started(Entity<InactivityRuleComponent, GameRuleComponent> rule, ref GameRuleStartedEvent args)
    {
        base.Started(rule, ref args);

        if (GameTicker.RunLevel == GameRunLevel.InRound && _playerManager.PlayerCount == 0)
            RestartTimer(rule, rule.Comp1);
    }
    // Arcane-End

    protected override void Ended(Entity<InactivityRuleComponent> rule, ref GameRuleEndedEvent args)
    {
        base.Ended(rule, ref args);

        StopTimer(rule, rule.Comp);
    }

    public void RestartTimer(EntityUid uid, InactivityRuleComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        component.TimerCancel.Cancel();
        component.TimerCancel.Dispose(); // Arcane
        component.TimerCancel = new CancellationTokenSource();
        Timer.Spawn(component.InactivityMaxTime, () => TimerFired(uid, component), component.TimerCancel.Token);
    }

    public void StopTimer(EntityUid uid, InactivityRuleComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        component.TimerCancel.Cancel();
    }

    // Arcane-Edit-Start: Inactivity is revalidated at firing time and restart belongs to this round.
    private void TimerFired(EntityUid uid, InactivityRuleComponent component)
    {
        if (GameTicker.RunLevel != GameRunLevel.InRound || _playerManager.PlayerCount != 0 ||
            TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            !HasComp<ActiveGameRuleComponent>(uid) || !HasComp<GameRuleComponent>(uid) ||
            !RuleQuery.TryComp(uid, out var current) || current != component)
            return;

        _roundEnd.EndRound(component.RoundEndDelay, Loc.GetString("rule-time-has-run-out"),
            Loc.GetString("rule-restarting-in-seconds", ("seconds", (int) component.RoundEndDelay.TotalSeconds)));
    }
    // Arcane-Edit-End

    private void RunLevelChanged(GameRunLevelChangedEvent args)
    {
        var query = QueryActiveRules();
        while (query.MoveNext(out var uid, out var inactivity, out _, out _))
        {
            switch (args.New)
            {
                case GameRunLevel.InRound:
                    // Arcane-Edit-Start
                    if (_playerManager.PlayerCount == 0)
                        RestartTimer(uid, inactivity);
                    else
                        StopTimer(uid, inactivity);
                    // Arcane-Edit-End
                    break;
                case GameRunLevel.PreRoundLobby:
                case GameRunLevel.PostRound:
                    StopTimer(uid, inactivity);
                    break;
            }
        }
    }

    private void PlayerStatusChanged(object? sender, SessionStatusEventArgs e)
    {
        // Arcane-Start
        if (GameTicker.RunLevel != GameRunLevel.InRound)
            return;
        // Arcane-End

        var query = EntityQueryEnumerator<InactivityRuleComponent, GameRuleComponent>();
        while (query.MoveNext(out var uid, out var inactivity, out var gameRule))
        {
            if (!GameTicker.IsGameRuleActive((uid, gameRule)))
                continue; // Arcane-Edit: return > continue

            if (_playerManager.PlayerCount == 0)
            {
                RestartTimer(uid, inactivity);
            }
            else
            {
                StopTimer(uid, inactivity);
            }
        }
    }
}
