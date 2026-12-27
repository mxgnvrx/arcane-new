// SPDX-License-Identifier: AGPL-3.0-or-later

/* // Arcane-Edit-Start: The HUD receives its round start in the status snapshot.
using Content.Client.GameTicking;
*/ // Arcane-Edit-End
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Timing;

namespace Content.Trauma.Client.UserActions.Tabs;

[GenerateTypedNameReferences]
public sealed partial class StatusTabControl : BaseTabControl
{
    [Dependency] private IEntityManager _ent = default!;
    [Dependency] private IGameTiming _timing = default!;

    private (int Hours, int Minutes)? _shownRoundTime; // Arcane-Edit: ClientGameTicker? _ticker > (int Hours, int Minutes)? _shownRoundTime
    private StatusControlSystem? _status;

    private bool _hasRenderedRoundTime; // Arcane-Edit: int _minutes = -1 > bool _hasRenderedRoundTime

    public StatusTabControl()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);

        /* // Arcane-Edit-Start: Round timing now comes from the HUD snapshot.
        _ent.TrySystem(out _ticker);
        */ // Arcane-Edit-End
        _ent.TrySystem(out _status);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();

        /* // Arcane-Edit-Start: Round timing now comes from the HUD snapshot.
        _ent.TrySystem(out _ticker);
        */ // Arcane-Edit-End
        _ent.TrySystem(out _status);
        _hasRenderedRoundTime = false; // Arcane

        _status?.OnInfoUpdated += UpdateInfoBlob;
        UpdateInfoBlob();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();

        _status?.OnInfoUpdated -= UpdateInfoBlob;
        _status = null; // Arcane
    }

    // Arcane-Edit-Start: Keep the existing frame update cheap and handle round changes at the same minute.
    protected override void FrameUpdate(FrameEventArgs e)
    {
        UpdateRoundTime();
    }
    // Arcane-Edit-End

    // Arcane-Start
    private void UpdateRoundTime()
    {
        (int Hours, int Minutes)? duration = null;
        if (_status?.Info?.RoundStartTimeSpan is { } start)
        {
            var elapsed = _timing.CurTime - start;
            if (elapsed < TimeSpan.Zero)
                elapsed = TimeSpan.Zero;

            duration = ((int) elapsed.TotalHours, elapsed.Minutes);
        }

        if (_hasRenderedRoundTime && _shownRoundTime == duration)
            return;

        _hasRenderedRoundTime = true;
        _shownRoundTime = duration;
        StationTime.Text = duration is { } time
            ? Loc.GetString("lobby-state-player-status-round-time", ("hours", time.Hours), ("minutes", time.Minutes))
            : Loc.GetString("lobby-state-player-status-round-not-started");
    }
    // Arcane-End

    public override bool UpdateState()
    {
        _hasRenderedRoundTime = false; // Arcane-Edit: _minutes = -1 > _hasRenderedRoundTime = false
        UpdateInfoBlob();
        return true;
    }

    private void UpdateInfoBlob()
    {
        // Arcane-Edit-Start: Resolve the current snapshot, including clearing a previous round.
        ServerInfo.SetInfoBlob(_status?.GetInfoText() ?? string.Empty);
        UpdateRoundTime();
        // Arcane-Edit-End
    }
}
