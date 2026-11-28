using Content.Medical.Common.Targeting;
using Robust.Shared.Input;

namespace Content.Arcane.Client.Surgery;

/// <summary>
/// Hit areas match the 32px medical status sprites, shown at six times their native size.
/// </summary>
public sealed class SurgeryChartDoll : Control
{
    public const int SpriteSize = 32;
    private const float Scale = 6;

    internal static readonly (TargetBodyPart Part, string Category, UIBox2i Bounds)[] Slots =
    [
        (TargetBodyPart.Wings, "Wings", new(0, 0, 11, 10)),
        (TargetBodyPart.Tail, "Tail", new(0, 24, 11, 29)),
        (TargetBodyPart.Chest, "Torso", new(11, 10, 20, 22)),
        (TargetBodyPart.Head, "Head", new(12, 3, 19, 10)),
        (TargetBodyPart.RightLeg, "LegRight", new(11, 20, 15, 26)),
        (TargetBodyPart.LeftLeg, "LegLeft", new(16, 20, 20, 26)),
        (TargetBodyPart.RightFoot, "FootRight", new(9, 26, 15, 29)),
        (TargetBodyPart.LeftFoot, "FootLeft", new(16, 26, 22, 29)),
        (TargetBodyPart.RightArm, "ArmRight", new(7, 10, 12, 16)),
        (TargetBodyPart.LeftArm, "ArmLeft", new(19, 10, 24, 16)),
        (TargetBodyPart.RightHand, "HandRight", new(7, 16, 11, 20)),
        (TargetBodyPart.LeftHand, "HandLeft", new(20, 16, 24, 20)),
    ];

    private readonly Dictionary<TargetBodyPart, Control> _hitAreas = new();
    private readonly Dictionary<TargetBodyPart, Cell> _cells = new();
    private TargetBodyPart? _hover;

    public TargetBodyPart? Selected { get; set; }

    public event Action<TargetBodyPart>? OnPartPressed;

    public SurgeryChartDoll()
    {
        SetSize = new Vector2(SpriteSize * Scale);
        foreach (var (part, _, box) in Slots)
        {
            var area = new Control
            {
                MouseFilter = MouseFilterMode.Stop,
                DefaultCursorShape = CursorShape.Hand,
                HorizontalAlignment = HAlignment.Left,
                VerticalAlignment = VAlignment.Top,
                Margin = new Thickness(box.Left * Scale, box.Top * Scale, 0, 0),
                SetSize = new Vector2(box.Width, box.Height) * Scale,
                Visible = false,
            };

            area.OnMouseEntered += _ => _hover = part;
            area.OnMouseExited += _ =>
            {
                if (_hover == part)
                    _hover = null;
            };
            area.OnKeyBindDown += args =>
            {
                if (args.Function != EngineKeyFunctions.UIClick)
                    return;

                OnPartPressed?.Invoke(part);
                args.Handle();
            };
            _hitAreas.Add(part, area);
            AddChild(area);
        }
    }

    internal void SetCell(TargetBodyPart part, Cell? cell)
    {
        if (cell is { } value)
        {
            if (_cells.TryGetValue(part, out var old) && old == value)
                return;

            _cells[part] = value;
        }
        else
        {
            if (!_cells.Remove(part))
                return;

            if (_hover == part)
                _hover = null;
        }

        var area = _hitAreas[part];
        area.Visible = cell != null;
        area.ToolTip = cell?.Tooltip;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = Scale * UIScale;
        var rect = UIBox2.FromDimensions(Vector2.Zero, new Vector2(SpriteSize * scale));
        foreach (var (part, _, box) in Slots)
        {
            if (!_cells.TryGetValue(part, out var cell))
                continue;

            var color = part == Selected ? Color.Gold :
                part == _hover ? Color.LightSkyBlue :
                cell.Missing ? Color.White.WithAlpha(0.3f) : Color.White;
            handle.DrawTextureRect(cell.Texture, rect, color);
            if (cell.Bleeding is { } overlay)
                handle.DrawTextureRect(overlay, rect, color);

            if (cell.Opened)
            {
                var origin = new Vector2(box.Right - 2f, box.Top) * scale;
                handle.DrawRect(UIBox2.FromDimensions(origin, new Vector2(2f * scale)), Color.Gold);
            }
        }
    }

    internal readonly record struct Cell(Texture Texture, Texture? Bleeding, bool Opened, bool Missing, string Tooltip);
}
