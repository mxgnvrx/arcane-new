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
    private TextPosition? _shiftAnchor;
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

            if (args.Function == EngineKeyFunctions.UIClick)
            {
                _shiftAnchor = position;
                _selectionAnchor = position;
            }
            else if (_shiftAnchor is { } anchor && anchor.Entry >= 0 && anchor.Entry < _entries.Count)
            {
                _selectionAnchor = anchor;
            }
            else
            {
                _shiftAnchor = position;
                _selectionAnchor = position;
            }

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
            _shiftAnchor = null;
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
            if (_selectionAnchor == _selectionEnd && HasKeyboardFocus())
                ReleaseKeyboardFocus();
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

    private void ClearSelection(bool clearAnchor = false)
    {
        _selectionAnchor = default;
        _selectionEnd = default;
        _dragPosition = null;
        if (clearAnchor)
            _shiftAnchor = null;
    }

    private void OnEntryRemoved(int entryIndex)
    {
        _visibleGlyphs.Clear();
        if (_shiftAnchor is { } anchor)
        {
            if (entryIndex < anchor.Entry)
                _shiftAnchor = anchor with { Entry = anchor.Entry - 1 };
            else if (entryIndex == anchor.Entry)
                _shiftAnchor = null;
        }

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

    private void OnLastEntryUpdated(int newTextLength)
    {
        _visibleGlyphs.Clear();
        var lastIndex = _entries.Count - 1;
        if (_shiftAnchor is { } anchor && anchor.Entry == lastIndex)
            _shiftAnchor = anchor with { Offset = Math.Min(anchor.Offset, newTextLength) };

        if (_selectionAnchor == _selectionEnd)
            return;

        if (_selectionAnchor.Entry == lastIndex)
            _selectionAnchor = _selectionAnchor with { Offset = Math.Min(_selectionAnchor.Offset, newTextLength) };
        if (_selectionEnd.Entry == lastIndex)
            _selectionEnd = _selectionEnd with { Offset = Math.Min(_selectionEnd.Offset, newTextLength) };

        if (_selectionAnchor == _selectionEnd && HasKeyboardFocus())
            ReleaseKeyboardFocus();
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
