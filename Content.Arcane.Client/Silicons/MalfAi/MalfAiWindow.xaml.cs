using System.Globalization;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Localizations;
using Content.Client.UserInterface.Controls;

namespace Content.Arcane.Client.Silicons.MalfAi;

[GenerateTypedNameReferences]
public sealed partial class MalfAiWindow : FancyWindow
{
    [Dependency] private DynamicLocalizationManager _localization = default!;

    public event Action<MalfAiModule>? Purchase;
    private MalfAiState? _state;

    public MalfAiWindow()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);
        Monitor.OnPressed += _ => Purchase?.Invoke(MalfAiModule.WireMonitor);
        Accelerator.OnPressed += _ => Purchase?.Invoke(MalfAiModule.Accelerator);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _localization.CultureChanged += OnCultureChanged;
        Refresh();
    }

    protected override void ExitedTree()
    {
        _localization.CultureChanged -= OnCultureChanged;
        base.ExitedTree();
    }

    private void OnCultureChanged(CultureInfo before, CultureInfo after) => Refresh();

    public void UpdateState(MalfAiState state)
    {
        _state = state;
        Refresh();
    }

    private void Refresh()
    {
        Title = Loc.GetString("malf-ai-title");
        Directive.Text = Loc.GetString("malf-ai-directive");
        Priority.Text = Loc.GetString("malf-ai-priority");
        MonitorHint.Text = Loc.GetString("malf-ai-monitor-hint");
        if (_state is not { } state)
            return;

        AcceleratorHint.Text = Loc.GetString("malf-ai-accelerator-hint", ("normal", state.CaptureDuration),
            ("fast", state.AcceleratedDuration));
        Network.Text = state.HoldRemaining == 0
            ? Loc.GetString("malf-ai-complete")
            : Loc.GetString("malf-ai-network", ("count", state.Links), ("required", state.Required),
                ("seconds", state.HoldRemaining));
        Capture.Text = state.CaptureRemaining == 0
            ? Loc.GetString("malf-ai-idle")
            : Loc.GetString("malf-ai-capturing", ("seconds", state.CaptureRemaining));
        Balance.Text = Loc.GetString("malf-ai-cpu", ("cpu", state.Cpu), ("capacity", state.Capacity),
            ("interval", state.IncomeInterval), ("limit", state.IncomeLimit));
        Monitor.Text = Loc.GetString(state.Monitor ? "malf-ai-monitor-installed" : "malf-ai-monitor",
            ("cost", state.MonitorCost));
        Accelerator.Text = Loc.GetString(state.Accelerator ? "malf-ai-accelerator-installed" : "malf-ai-accelerator",
            ("cost", state.AcceleratorCost));
        Monitor.Disabled = state.Monitor || state.Cpu < state.MonitorCost;
        Accelerator.Disabled = state.Accelerator || state.Cpu < state.AcceleratorCost;
    }
}
