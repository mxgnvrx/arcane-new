using Content.Client.Stylesheets;

namespace Content.Arcane.Client.Surgery;

[GenerateTypedNameReferences]
public sealed partial class SurgeryChartRow : BoxContainer
{
    private readonly List<Button> _steps = new();
    private readonly List<Label> _checks = new();
    private readonly List<TextureRect> _icons = new();
    private readonly List<SurgeryChartStep> _shownSteps = new();
    private readonly StyleBoxFlat _stripe = new();
    private SurgeryChartOperation? _entry;

    public SurgeryChartRow()
    {
        RobustXamlLoader.Load(this);
        Stripe.PanelOverride = _stripe;
    }

    internal void SetOperation(SurgeryChartOperation entry, bool open)
    {
        Header.Pressed = open;
        if (_entry != entry)
        {
            _entry = entry;
            OperationName.Text = entry.Name;
            Header.ToolTip = entry.Name;
            _stripe.BackgroundColor = entry.Section switch
            {
                SurgeryChartSection.Started => Color.Gold,
                SurgeryChartSection.Closing => Color.DeepSkyBlue,
                _ => Color.LimeGreen,
            };
            Status.Text = entry.Next == null ? "✓" : $"{entry.Done}/{entry.Total}";
            Status.SetOnlyStyleClass(entry.Next == null ? StyleClass.StatusGood : StyleClass.LabelWeak);
            NextIcon.Visible = entry.Next?.Icon != null;
            NextIcon.Texture = entry.Next?.Icon;
            NextLabel.Visible = entry.Next != null;
            NextLabel.Text = entry.Next is { } next
                ? Loc.GetString("arcane-surgery-chart-next", ("step", next.Name), ("tool", next.Tool))
                : string.Empty;
            NextLabel.ToolTip = NextLabel.Text;
        }

        Arrow.Text = open ? "▼" : "▶";
        Chain.Visible = open && _steps.Count != 0;
        if (!open)
            BlockReason.Visible = false;
    }

    internal void SetSteps(IReadOnlyList<SurgeryChartStep> data)
    {
        if (_steps.Count != data.Count)
        {
            Chain.DisposeAllChildren();
            _steps.Clear();
            _checks.Clear();
            _icons.Clear();
            _shownSteps.Clear();

            for (var i = 0; i < data.Count; i++)
            {
                if (i > 0)
                    Chain.AddChild(new Label { Text = "→", VerticalAlignment = VAlignment.Center });

                var button = new Button { MinSize = new Vector2(40, 40) };
                var row = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 3 };
                var icon = new TextureRect { SetSize = new Vector2(24, 24), Stretch = TextureRect.StretchMode.KeepAspectCentered };
                var check = new Label { VerticalAlignment = VAlignment.Center };
                row.AddChild(icon);
                row.AddChild(check);
                button.AddChild(row);

                _steps.Add(button);
                _shownSteps.Add(default);
                _icons.Add(icon);
                _checks.Add(check);
                Chain.AddChild(button);
            }
        }

        string? reason = null;
        for (var i = 0; i < data.Count; i++)
        {
            var step = data[i];
            reason ??= step.Status == SurgeryChartStepStatus.Next ? step.Reason : null;
            if (_shownSteps[i] == step)
                continue;
            _shownSteps[i] = step;

            var button = _steps[i];
            // Surgical actions are performed by using the indicated tool on the patient.
            button.Disabled = true;
            button.Modulate = step.Status switch
            {
                SurgeryChartStepStatus.Complete => Color.LightGreen,
                SurgeryChartStepStatus.Next when step.Reason != null => Color.Gold,
                SurgeryChartStepStatus.Next or SurgeryChartStepStatus.Active => Color.LightSkyBlue,
                _ => Color.White,
            };
            _icons[i].Texture = step.Info.Icon;
            _checks[i].Text = step.Status switch
            {
                SurgeryChartStepStatus.Complete => "✓",
                SurgeryChartStepStatus.Satisfied => "○",
                SurgeryChartStepStatus.Active => "…",
                _ => (i + 1).ToString(),
            };
            var hint = Loc.GetString("arcane-surgery-chart-step-hint",
                ("step", step.Info.Name), ("stage", step.Stage), ("tool", step.Info.Tool));
            var detail = step.Status switch
            {
                SurgeryChartStepStatus.Next => step.Reason,
                SurgeryChartStepStatus.Active => Loc.GetString("arcane-surgery-chart-step-active"),
                SurgeryChartStepStatus.Satisfied => Loc.GetString("arcane-surgery-chart-step-satisfied"),
                _ => null,
            };
            button.ToolTip = detail == null ? hint : $"{hint}\n{detail}";
        }

        Chain.Visible = data.Count != 0;
        BlockReason.Text = reason ?? string.Empty;
        BlockReason.ToolTip = reason;
        BlockReason.Visible = reason != null;
    }
}

internal enum SurgeryChartSection : byte { Started, Incision, Cavity, Closing }

internal enum SurgeryChartStepStatus : byte { Locked, Next, Active, Complete, Satisfied }

internal readonly record struct SurgeryChartOperation(
    EntProtoId Id, string Name, int Priority, SurgeryChartSection Section, int Done, int Total, SurgeryChartStepInfo? Next);

internal readonly record struct SurgeryChartStepInfo(EntProtoId Id, string Name, string Tool, Texture? Icon);

internal readonly record struct SurgeryChartStep(
    EntProtoId Surgery, SurgeryChartStepInfo Info, string Stage, SurgeryChartStepStatus Status, string? Reason);
