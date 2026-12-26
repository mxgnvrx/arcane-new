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
    public event Action? StartFinale;
    public event Action<NetEntity, bool>? SelectLink;
    public event Action<MalfAiModule, NetEntity>? UseAbility;

    private MalfAiState? _state;
    private readonly List<MalfAiSector> _sectors = new();
    private NetEntity? _selectedApc;
    private bool _showingEmptyPlaceholder;

    public MalfAiWindow()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);
        Monitor.OnPressed += _ => Purchase?.Invoke(MalfAiModule.WireMonitor);
        Accelerator.OnPressed += _ => Purchase?.Invoke(MalfAiModule.Accelerator);
        StartFinaleButton.OnPressed += _ => StartFinale?.Invoke();
        ToggleLink.OnPressed += _ =>
        {
            if (_selectedApc is { } apc)
                SelectLink?.Invoke(apc, !_sectors[SectorSelection.SelectedId].Selected);
        };
        Lights.OnPressed += _ => InvokeAbility(MalfAiModule.Lights);
        Lockdown.OnPressed += _ => InvokeAbility(MalfAiModule.Lockdown);
        Cameras.OnPressed += _ => InvokeAbility(MalfAiModule.Cameras);
        SectorSelection.OnItemSelected += OnSectorSelected;
    }

    private void OnSectorSelected(OptionButton.ItemSelectedEventArgs args)
    {
        if (args.Id < 0 || args.Id >= _sectors.Count)
            return;

        SectorSelection.SelectId(args.Id);
        _selectedApc = _sectors[args.Id].Apc;
        RefreshAbilityButtons();
    }

    private void InvokeAbility(MalfAiModule module)
    {
        if (_selectedApc is { } apc)
            UseAbility?.Invoke(module, apc);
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

    private void OnCultureChanged(CultureInfo before, CultureInfo after)
    {
        if (Disposed)
            return;

        _showingEmptyPlaceholder = false;
        _sectors.Clear();
        Refresh();
    }

    public void UpdateState(MalfAiState state)
    {
        if (Disposed)
            return;

        _state = state;
        Refresh();
    }

    private void SyncSectors(List<MalfAiSector> sectors)
    {
        if (sectors.Count == 0)
        {
            if (!_showingEmptyPlaceholder || _sectors.Count > 0 || SectorSelection.ItemCount == 0)
            {
                _sectors.Clear();
                _selectedApc = null;
                SectorSelection.Clear();
                SectorSelection.AddItem(Loc.GetString("malf-ai-no-sectors"), 0);
                SectorSelection.SelectId(0);
                SectorSelection.Disabled = true;
                _showingEmptyPlaceholder = true;
            }

            return;
        }

        if (!_showingEmptyPlaceholder && SectorsEqual(_sectors, sectors))
            return;

        _showingEmptyPlaceholder = false;
        _sectors.Clear();
        _sectors.AddRange(sectors);
        SectorSelection.Clear();

        var selectedIndex = 0;
        for (var i = 0; i < _sectors.Count; i++)
        {
            var name = _sectors[i].DisplayName();
            SectorSelection.AddItem(_sectors[i].Selected ? Loc.GetString("malf-ai-finale-key", ("name", name)) : name, i);
            if (_selectedApc == _sectors[i].Apc)
                selectedIndex = i;
        }

        _selectedApc = _sectors[selectedIndex].Apc;
        SectorSelection.SelectId(selectedIndex);
        SectorSelection.Disabled = false;
    }

    private static bool SectorsEqual(List<MalfAiSector> current, List<MalfAiSector> incoming)
    {
        if (current.Count != incoming.Count)
            return false;

        for (var i = 0; i < current.Count; i++)
        {
            if (current[i] != incoming[i])
                return false;
        }

        return true;
    }

    private void Refresh()
    {
        if (Disposed)
            return;

        Title = Loc.GetString("malf-ai-title");
        Directive.Text = Loc.GetString("malf-ai-directive");
        Priority.Text = Loc.GetString("malf-ai-priority");
        UpgradesHeader.Text = Loc.GetString("malf-ai-upgrades-header");
        MonitorHint.Text = Loc.GetString("malf-ai-monitor-hint");
        AbilitiesHeader.Text = Loc.GetString("malf-ai-abilities-header");
        SectorLabel.Text = Loc.GetString("malf-ai-sector-label");

        if (_state is not { } state)
            return;

        SyncSectors(state.Sectors);

        LightsHint.Text = Loc.GetString("malf-ai-lights-hint", ("duration", state.LightsDuration),
            ("cooldown", state.LightsCooldown));
        LockdownHint.Text = Loc.GetString("malf-ai-lockdown-hint", ("duration", state.LockdownDuration),
            ("cooldown", state.LockdownCooldown));
        CamerasHint.Text = Loc.GetString("malf-ai-cameras-hint", ("limit", state.CameraLimit),
            ("radius", state.CameraRadius), ("cooldown", state.CamerasCooldown));
        AcceleratorHint.Text = Loc.GetString("malf-ai-accelerator-hint", ("normal", state.CaptureDuration),
            ("fast", state.AcceleratedDuration));

        if (state.Completed)
            Network.Text = Loc.GetString("malf-ai-complete");
        else if (state.Finalizing)
            Network.Text = Loc.GetString("malf-ai-network-finalizing", ("count", state.FinaleCount),
                ("required", state.Required), ("seconds", state.HoldRemaining));
        else if (state.FinaleCount >= state.Required)
            Network.Text = Loc.GetString("malf-ai-network-ready", ("count", state.Links),
                ("required", state.Required), ("seconds", state.HoldRemaining));
        else
            Network.Text = Loc.GetString("malf-ai-network", ("count", state.Links), ("required", state.Required),
                ("seconds", state.HoldRemaining));

        StartFinaleButton.Text = state.Completed
            ? Loc.GetString("malf-ai-finale-done-button")
            : state.Finalizing
                ? Loc.GetString("malf-ai-finale-running-button", ("seconds", state.HoldRemaining))
                : Loc.GetString("malf-ai-finale-button", ("seconds", state.HoldRemaining));
        if (state.RetryRemaining > 0)
            StartFinaleButton.Text = Loc.GetString("malf-ai-finale-retry", ("seconds", state.RetryRemaining));
        StartFinaleButton.Disabled = state.Completed || state.Finalizing || state.RetryRemaining > 0 ||
                                     state.FinaleCount < state.Required;
        SelectionHint.Visible = ToggleLink.Visible = !state.Completed && !state.Finalizing;
        SelectionHint.Text = Loc.GetString("malf-ai-finale-selection", ("count", state.FinaleCount),
            ("required", state.Required), ("max", state.FinaleLimit));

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

        RefreshAbilityButtons();
    }

    private void RefreshAbilityButtons()
    {
        if (Disposed || _state is not { } state)
            return;

        var selected = _selectedApc != null && _sectors[SectorSelection.SelectedId].Selected;
        ToggleLink.Text = Loc.GetString(selected ? "malf-ai-finale-remove" : "malf-ai-finale-toggle");
        ToggleLink.Disabled = _selectedApc == null || state.FinaleCount >= state.FinaleLimit && !selected;
        Lights.Text = state.LightsRemaining > 0
            ? Loc.GetString("malf-ai-lights-cooldown", ("seconds", state.LightsRemaining))
            : Loc.GetString("malf-ai-lights", ("cost", state.LightsCost));
        Lights.Disabled = _selectedApc == null || state.LightsRemaining > 0 || state.Cpu < state.LightsCost;

        Lockdown.Text = state.LockdownRemaining > 0
            ? Loc.GetString("malf-ai-lockdown-cooldown", ("seconds", state.LockdownRemaining))
            : Loc.GetString("malf-ai-lockdown", ("cost", state.LockdownCost));
        Lockdown.Disabled = _selectedApc == null || state.LockdownRemaining > 0 || state.Cpu < state.LockdownCost;

        Cameras.Text = state.CamerasRemaining > 0
            ? Loc.GetString("malf-ai-cameras-cooldown", ("seconds", state.CamerasRemaining))
            : Loc.GetString("malf-ai-cameras", ("cost", state.CamerasCost));
        Cameras.Disabled = _selectedApc == null || state.CamerasRemaining > 0 || state.Cpu < state.CamerasCost;
    }
}
