// Arcane-Start
using System.Text;
using Robust.Shared.Input;

namespace Content.Goobstation.UIKit.UserInterface.Controls;

public sealed partial class CustomOutputPanel
{
    [Dependency] private IClipboardManager _clipboard = default!;

    private readonly List<TextGlyph> _visibleGlyphs = new();
    private TextPosition _selectionAnchor;
    private TextPosition _selectionEnd;
    private Vector2? _dragPosition;

    internal readonly record struct TextGlyph(int Entry, int Offset, int Length, UIBox2 Bounds);

    private readonly record struct TextPosition(int Entry, int Offset) : IComparable<TextPosition>
    {
        public int CompareTo(TextPosition other) => (Entry, Offset).CompareTo((other.Entry, other.Offset));
    }

    private (TextPosition Start, TextPosition End) OrderedSelection => _selectionAnchor.CompareTo(_selectionEnd) <= 0
        ? (_selectionAnchor, _selectionEnd)
        : (_selectionEnd, _selectionAnchor);

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function == EngineKeyFunctions.UIClick || args.Function == EngineKeyFunctions.TextCursorSelect)
        {
            if (FindTextPosition(args.RelativePixelPosition) is not { } position)
                return;

            if (args.Function == EngineKeyFunctions.UIClick || !HasKeyboardFocus())
                _selectionAnchor = position;

            _selectionEnd = position;
            _dragPosition = args.RelativePixelPosition;
            GrabKeyboardFocus();
            args.Handle();
        }
        else if (args.Function == EngineKeyFunctions.TextCopy && HasKeyboardFocus())
        {
            CopySelection();
            args.Handle();
        }
        else if (args.Function == EngineKeyFunctions.TextReleaseFocus && HasKeyboardFocus())
        {
            ReleaseKeyboardFocus();
            args.Handle();
        }
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);

        if (_dragPosition != null &&
            (args.Function == EngineKeyFunctions.UIClick || args.Function == EngineKeyFunctions.TextCursorSelect))
        {
            UpdateSelection(args.RelativePixelPosition);
            _dragPosition = null;
        }
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);

        if (_dragPosition == null)
            return;

        _dragPosition = args.RelativePixelPosition;
        UpdateSelection(args.RelativePixelPosition);
    }

    protected override void KeyboardFocusExited()
    {
        base.KeyboardFocusExited();
        ClearSelection();
    }

    private void ClearSelection()
    {
        _selectionAnchor = default;
        _selectionEnd = default;
        _dragPosition = null;
    }

    private void OnEntryRemoved(int entryIndex)
    {
        _visibleGlyphs.Clear();
        var (start, end) = OrderedSelection;
        if (entryIndex < start.Entry)
        {
            _selectionAnchor = _selectionAnchor with { Entry = _selectionAnchor.Entry - 1 };
            _selectionEnd = _selectionEnd with { Entry = _selectionEnd.Entry - 1 };
        }
        else if (entryIndex <= end.Entry)
        {
            ClearSelection();
        }
    }

    private void UpdateSelection(Vector2 position)
    {
        if (FindTextPosition(position) is { } end)
            _selectionEnd = end;
    }

    private TextPosition? FindTextPosition(Vector2 position)
    {
        if (_visibleGlyphs.Count == 0)
            return null;

        var y = Math.Clamp(position.Y, 0, PixelSize.Y);
        var bestVerticalDistance = float.PositiveInfinity;
        var bestHorizontalDistance = float.PositiveInfinity;
        var best = default(TextPosition);

        foreach (var glyph in _visibleGlyphs)
        {
            var bounds = glyph.Bounds;
            var verticalDistance = Math.Max(0, Math.Max(bounds.Top - y, y - bounds.Bottom));
            var after = position.X >= (bounds.Left + bounds.Right) / 2;
            var horizontalDistance = Math.Abs(position.X - (after ? bounds.Right : bounds.Left));
            if (verticalDistance > bestVerticalDistance ||
                (verticalDistance == bestVerticalDistance && horizontalDistance >= bestHorizontalDistance))
                continue;

            bestVerticalDistance = verticalDistance;
            bestHorizontalDistance = horizontalDistance;
            best = new TextPosition(glyph.Entry, glyph.Offset + (after ? glyph.Length : 0));
        }

        return best;
    }

    private void CopySelection()
    {
        var (start, end) = OrderedSelection;
        if (start == end)
            return;

        var selection = new StringBuilder();
        for (var index = start.Entry; index <= end.Entry; index++)
        {
            if (index > start.Entry)
                selection.Append('\n');

            var plainText = _entries[index].GetSelectableText(_tagManager);
            var from = index == start.Entry ? Math.Min(start.Offset, plainText.Length) : 0;
            var to = index == end.Entry ? Math.Min(end.Offset, plainText.Length) : plainText.Length;
            selection.Append(plainText, from, to - from);
        }

        if (selection.Length != 0)
            _clipboard.SetText(selection.ToString());
    }
}
// Arcane-End
