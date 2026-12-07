// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Trauma.Shared.Genetics.Mutations;

namespace Content.Trauma.Client.Genetics.UI;

[GenerateTypedNameReferences]
public sealed partial class SequenceButtons : ScrollContainer
{
    public event Action<uint>? OnSelected;

    private uint? _selected;
    private List<SequenceState> _sequences = new();
    private List<BaseButton> _buttons = new();

    public uint? Index => _selected;

    public SequenceState? Sequence
        => Index is {} i && i < _sequences.Count ? _sequences[(int) i] : null;

    public SequenceButtons()
    {
        RobustXamlLoader.Load(this);

        OnSelected += sel =>
        {
            // Arcane-Edit-Start: toggle the selection before updating the highlighted button
            _selected = _selected == sel ? null : sel;
            for (int i = 0; i < _buttons.Count; i++)
            {
                var index = (uint) i;
                _buttons[i].Pressed = _selected == index;
            }
            // Arcane-Edit-End
        };
    }

    public void SetStates(List<SequenceState> states)
    {
        var selectedNumber = Sequence?.Number; // Arcane
        _sequences = states;
        // Arcane-Edit-Start: an index can refer to a different sequence after removal or replacement
        var selectedIndex = selectedNumber is {} number ? states.FindIndex(state => state.Number == number) : -1;
        _selected = selectedIndex >= 0 ? (uint) selectedIndex : null;
        // Arcane-Edit-End
    }

    public void UpdateSequences()
    {
        _buttons.Clear();
        Buttons.RemoveAllChildren();
        for (int i = 0; i < _sequences.Count; i++)
        {
            var sequence = _sequences[i];
            var index = (uint) i;
            var rarity = sequence.Rarity.RarityChar();
            var text = Loc.GetString("genetics-console-sequence-text", ("rarity", rarity), ("number", sequence.Number));
            var button = new Button()
            {
                // TODO: use a wrapping shader or something to do helix animated button
                Text = text,
                ToggleMode = true,
                HorizontalExpand = true
            };
            button.Pressed = i == _selected;
            button.OnPressed += _ => OnSelected?.Invoke(index);
            /*button.AddChild(new Label()
            {
                Text = text,
                HorizontalAlignment = HAlignment.Center
            });*/
            _buttons.Add(button);
            Buttons.AddChild(button);
        }
    }
}
