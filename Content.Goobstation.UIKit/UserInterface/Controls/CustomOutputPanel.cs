// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Client.UserInterface.RichText;

namespace Content.Goobstation.UIKit.UserInterface.Controls;

public sealed partial class CustomOutputPanel : Control
{
    [Dependency] private MarkupTagManager _tagManager = default!;
    [Dependency] private IEntityManager _entManager = default!;

    public const string StylePropertyStyleBox = "stylebox";

    private readonly CustomRingBufferList<CustomRichTextEntry> _entries = new();
    private bool _isAtBottom = true;

    private int _totalContentHeight;
    private bool _firstLine = true;
    private StyleBox? _styleBoxOverride;
    private VScrollBar _scrollBar;

    public bool ScrollFollowing { get; set; } = true;

    private bool _invalidOnVisible;

    public CustomOutputPanel()
    {
        IoCManager.InjectDependencies(this);
        MouseFilter = Control.MouseFilterMode.Pass;
        RectClipContent = true;
        // Arcane-Start
        CanKeyboardFocus = true;
        DefaultCursorShape = CursorShape.IBeam;
        // Arcane-End

        _scrollBar = new VScrollBar
        {
            Name = "_v_scroll",
            HorizontalAlignment = Control.HAlignment.Right
        };
        AddChild(_scrollBar);
        _scrollBar.OnValueChanged += _ => _isAtBottom = _scrollBar.IsAtEnd;
    }

    public int EntryCount => _entries.Count;

    public void UpdateLastMessage(FormattedMessage message)
    {
        // Arcane-Edit-Start: delegate to the tagsAllowed overload so callers can preserve markup tags and selection.
        UpdateLastMessage(message, CustomRichTextEntry.DefaultTags);
        // Arcane-Edit-End
    }

    // Arcane-Start
    public void UpdateLastMessage(FormattedMessage message, Type[]? tagsAllowed)
    {
        if (_entries.Count == 0)
        {
            AddMessage(message, tagsAllowed);
            return;
        }

        var lastIndex = _entries.Count - 1;
        var oldEntry = _entries[lastIndex];
        var oldHeight = oldEntry.Height;
        oldEntry.RemoveControls();
        var newEnt = new CustomRichTextEntry(message, this, _tagManager, _entManager, tagsAllowed);
        newEnt.Update(_tagManager, _getFont(), _getContentBox().Width, UIScale);
        _entries[lastIndex] = newEnt;

        _totalContentHeight += newEnt.Height - oldHeight;
        _scrollBar.MaxValue = Math.Max(_scrollBar.Page, _totalContentHeight);
        if (_isAtBottom && ScrollFollowing)
        {
            _scrollBar.MoveToEnd();
        }

        OnLastEntryUpdated(newEnt.GetSelectableText(_tagManager).Length);
    }
    // Arcane-End

    public StyleBox? StyleBoxOverride
    {
        get => _styleBoxOverride;
        set
        {
            _styleBoxOverride = value;
            InvalidateMeasure();
            _invalidateEntries();
        }
    }

    public void Clear()
    {
        // Arcane-Start
        ClearSelection(clearAnchor: true);
        _visibleGlyphs.Clear();
        // Arcane-End
        _firstLine = true;
        foreach (var entry in _entries)
        {
            entry.RemoveControls();
        }

        _entries.Clear();
        _totalContentHeight = 0;
        _scrollBar.MaxValue = Math.Max(_scrollBar.Page, _totalContentHeight);
        _scrollBar.Value = 0;
    }

    public void RemoveEntry(Index index)
    {
        var entry = _entries[index];
        OnEntryRemoved(index.GetOffset(_entries.Count)); // Arcane
        entry.RemoveControls();
        _entries.RemoveAt(index.GetOffset(_entries.Count));

        var font = _getFont();
        _totalContentHeight -= entry.Height + font.GetLineSeparation(UIScale);
        if (_entries.Count == 0)
        {
            Clear();
        }

        _scrollBar.MaxValue = Math.Max(_scrollBar.Page, _totalContentHeight);
    }

    public void AddText(string text)
    {
        var msg = new FormattedMessage();
        msg.AddText(text);
        AddMessage(msg, null);
    }

    public void AddMessage(FormattedMessage message)
    {
        AddMessage(message, CustomRichTextEntry.DefaultTags);
    }

    public void AddMessage(FormattedMessage message, Type[]? tagsAllowed)
    {
        var entry = new CustomRichTextEntry(message, this, _tagManager, _entManager, tagsAllowed);

        entry.Update(_tagManager, _getFont(), _getContentBox().Width, UIScale);

        _entries.Add(entry);
        var font = _getFont();
        _totalContentHeight += entry.Height;
        if (_firstLine)
        {
            _firstLine = false;
        }
        else
        {
            _totalContentHeight += font.GetLineSeparation(UIScale);
        }

        _scrollBar.MaxValue = Math.Max(_scrollBar.Page, _totalContentHeight);
        if (_isAtBottom && ScrollFollowing)
        {
            _scrollBar.MoveToEnd();
        }
    }

    public void ScrollToBottom()
    {
        _scrollBar.MoveToEnd();
        _isAtBottom = true;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        // Arcane-Start
        _visibleGlyphs.Clear();
        var entryIndex = -1;
        var (start, end) = OrderedSelection;
        // Arcane-End

        var style = _getStyleBox();
        var font = _getFont();
        var lineSeparation = font.GetLineSeparation(UIScale);
        style?.Draw(handle, PixelSizeBox, UIScale);
        var contentBox = _getContentBox();

        var entryOffset = -_scrollBar.Value;

        // A stack for format tags.
        // This stack contains the format tag to RETURN TO when popped off.
        // So when a new color tag gets hit this stack gets the previous color pushed on.
        var context = new MarkupDrawingContext(this, 2);

        foreach (ref var entry in _entries)
        {
            entryIndex++; // Arcane
            if (entryOffset + entry.Height < 0)
            {
                // Controls within the entry are the children of this control, which means they are drawn separately
                // after this Draw call, so we have to mark them as invisible to prevent them from being drawn.
                //
                // An alternative option is to ensure that the control position updating logic in entry.Draw is always
                // run, and then setting RectClipContent = true to use scissor box testing to handle the controls
                // visibility
                entry.HideControls();
                entryOffset += entry.Height + lineSeparation;
                continue;
            }

            if (entryOffset > contentBox.Height)
            {
                entry.HideControls();
                continue;
            }

            // Arcane-Edit-Start: collect text positions and paint the selection with the rendered glyphs.
            var selectedFrom = entryIndex == start.Entry ? start.Offset : 0;
            var selectedTo = entryIndex == end.Entry ? end.Offset : int.MaxValue;
            if (entryIndex < start.Entry || entryIndex > end.Entry)
                selectedTo = 0;

            entry.Draw(_tagManager, handle, font, contentBox, entryOffset, _scrollBar.PixelSize, context, UIScale,
                entryIndex, _visibleGlyphs, selectedFrom, selectedTo);
            // Arcane-Edit-End

            entryOffset += entry.Height + lineSeparation;
        }

        // Arcane-Start: follow the pointer when the viewport scrolls during a drag.
        if (_dragPosition is { } position)
            UpdateSelection(position);
        // Arcane-End
    }

    protected override void MouseWheel(GUIMouseWheelEventArgs args)
    {
        base.MouseWheel(args);

        if (MathHelper.CloseToPercent(0, args.Delta.Y))
        {
            return;
        }

        _scrollBar.ValueTarget -= _getScrollSpeed() * args.Delta.Y;
    }

    protected override void Resized()
    {
        base.Resized();

        var styleBoxSize = _getStyleBox()?.MinimumSize.Y ?? 0;

        _scrollBar.Page = UIScale * (Height - styleBoxSize);
        _invalidateEntries();
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        return _getStyleBox()?.MinimumSize ?? Vector2.Zero;
    }

    // Arcane-Start: inline controls get their own measured bounds in CustomRichTextEntry.
    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        _scrollBar.Arrange(UIBox2.FromDimensions(Vector2.Zero, finalSize));
        return finalSize;
    }
    // Arcane-End

    public void _invalidateEntries()
    {
        _totalContentHeight = 0;
        var font = _getFont();
        var sizeX = _getContentBox().Width;
        foreach (ref var entry in _entries)
        {
            entry.Update(_tagManager, font, sizeX, UIScale);
            _totalContentHeight += entry.Height + font.GetLineSeparation(UIScale);
        }

        _scrollBar.MaxValue = Math.Max(_scrollBar.Page, _totalContentHeight);
        if (_isAtBottom && ScrollFollowing)
        {
            _scrollBar.MoveToEnd();
        }
    }

    [System.Diagnostics.Contracts.Pure]
    private Font _getFont()
    {
        if (TryGetStyleProperty<Font>("font", out var font))
        {
            return font;
        }

        return UserInterfaceManager.ThemeDefaults.DefaultFont;
    }

    [System.Diagnostics.Contracts.Pure]
    private StyleBox? _getStyleBox()
    {
        if (StyleBoxOverride != null)
        {
            return StyleBoxOverride;
        }

        TryGetStyleProperty<StyleBox>(StylePropertyStyleBox, out var box);
        return box;
    }

    [System.Diagnostics.Contracts.Pure]
    private float _getScrollSpeed()
    {
        // The scroll speed depends on the UI scale because the scroll bar is working with physical pixels.
        return GetScrollSpeed(_getFont(), UIScale);
    }

    [System.Diagnostics.Contracts.Pure]
    private UIBox2 _getContentBox()
    {
        var style = _getStyleBox();
        var box = style?.GetContentBox(PixelSizeBox, UIScale) ?? PixelSizeBox;
        box.Right = Math.Max(box.Left, box.Right - _scrollBar.DesiredPixelSize.X);
        return box;
    }

    protected override void UIScaleChanged()
    {
        // If this control isn't visible, don't invalidate entries immediately.
        // This saves invalidating the debug console if it's hidden,
        // which is a huge boon as auto-scaling changes UI scale a lot in that scenario.
        if (!VisibleInTree)
            _invalidOnVisible = true;
        else
            _invalidateEntries();

        base.UIScaleChanged();
    }

    internal static float GetScrollSpeed(Font font, float scale)
    {
        return font.GetLineHeight(scale) * 2;
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        // Due to any number of reasons the entries may be invalidated if added when not visible in the tree.
        // e.g. the control has not had its UI scale set and the messages were added, but the
        // existing ones were valid when the UI scale was set.
        _invalidateEntries();
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        if (newVisible && _invalidOnVisible)
        {
            _invalidateEntries();
            _invalidOnVisible = false;
        }
    }
}
