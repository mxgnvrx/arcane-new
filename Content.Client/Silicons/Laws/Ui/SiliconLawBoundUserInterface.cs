using System.Linq;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.Laws.Components;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client.Silicons.Laws.Ui;

[UsedImplicitly]
public sealed class SiliconLawBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private SiliconLawMenu? _menu;
    private EntityUid _owner;
    private SiliconLawBuiState? _lastState; // Arcane-Edit: Law-only cache > complete panel state

    public SiliconLawBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
        _owner = owner;
    }

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<SiliconLawMenu>();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not SiliconLawBuiState msg)
            return;

        // Arcane-Edit-Start: Channel order and version can change without changing any laws.
        if (_lastState is { } last && last.Version == msg.Version && last.Laws.SequenceEqual(msg.Laws) &&
            (last.RadioChannels == null && msg.RadioChannels == null ||
             last.RadioChannels != null && msg.RadioChannels != null && last.RadioChannels.SequenceEqual(msg.RadioChannels)))
            return;

        _lastState = msg;
        // Arcane-Edit-End
        _menu?.Update(_owner, msg);
    }
}
