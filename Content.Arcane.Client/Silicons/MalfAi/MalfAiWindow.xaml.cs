using System.Globalization;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Localizations;
using Content.Client.UserInterface.Controls;

namespace Content.Arcane.Client.Silicons.MalfAi;

[GenerateTypedNameReferences]
public sealed partial class MalfAiWindow : FancyWindow
{
    [Dependency] private DynamicLocalizationManager _localization = default!;

    public event Action<MalfAiSpecialization>? Specialize;
    public event Action<MalfAiModule>? Purchase;
    public event Action? StartFinale;
    public event Action<NetEntity, bool>? SelectLink;
    public event Action<MalfAiModule, NetEntity>? UseAbility;
    public event Action<NetEntity>? InviteBorg;
    public event Action? CancelBorg;

    private MalfAiState? _state;
    private readonly List<MalfAiSector> _sectors = new();
    private NetEntity? _selectedApc;
    private bool _showingEmptyPlaceholder;
    private MalfAiSpecialization _pendingSpecialization;
    private bool _confirmSubmitted;

    public MalfAiWindow()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);
        StealthOption.OnPressed += _ => SelectSpecialization(MalfAiSpecialization.Stealth);
        ExpansionOption.OnPressed += _ => SelectSpecialization(MalfAiSpecialization.Expansion);
        ControlOption.OnPressed += _ => SelectSpecialization(MalfAiSpecialization.Control);
        ConfirmSpecialization.OnPressed += _ => SubmitSpecialization();
        Monitor.OnPressed += _ =>
        {
            if (IsSpecialized())
                Purchase?.Invoke(MalfAiModule.WireMonitor);
        };
        Accelerator.OnPressed += _ =>
        {
            if (IsSpecialized())
                Purchase?.Invoke(MalfAiModule.Accelerator);
        };
        Protocol.OnPressed += _ =>
        {
            if (IsSpecialized() && _state is { Protocol: false, CanBuyProtocol: true })
                Purchase?.Invoke(MalfAiModule.Protocol);
        };
        StartFinaleButton.OnPressed += _ =>
        {
            if (IsSpecialized())
                StartFinale?.Invoke();
        };
        ToggleLink.OnPressed += _ =>
        {
            if (IsSpecialized() && _selectedApc is { } apc &&
                SectorSelection.SelectedId >= 0 && SectorSelection.SelectedId < _sectors.Count)
                SelectLink?.Invoke(apc, !_sectors[SectorSelection.SelectedId].Selected);
        };
        Lights.OnPressed += _ => InvokeAbility(MalfAiModule.Lights);
        Lockdown.OnPressed += _ => InvokeAbility(MalfAiModule.Lockdown);
        Cameras.OnPressed += _ => InvokeAbility(MalfAiModule.Cameras);
        Decoy.OnPressed += _ => InvokeAbility(MalfAiModule.Decoy);
        Mask.OnPressed += _ => InvokeAbility(MalfAiModule.Mask);
        Spoof.OnPressed += _ => InvokeAbility(MalfAiModule.Spoof);
        Scout.OnPressed += _ => InvokeAbility(MalfAiModule.Scout);
        Sensor.OnPressed += _ => InvokeAbility(MalfAiModule.Sensor);
        Overload.OnPressed += _ => InvokeAbility(MalfAiModule.Overload);
        BorgInvite.OnPressed += _ =>
        {
            if (IsSpecialized() && _state is { BorgPending: false, BorgLinked: false, BorgRemaining: <= 0 } &&
                _selectedApc is { } apc)
                InviteBorg?.Invoke(apc);
        };
        BorgCancel.OnPressed += _ =>
        {
            if (IsSpecialized() && _state is { } state && (state.BorgPending || state.BorgLinked))
                CancelBorg?.Invoke();
        };
        SectorSelection.OnItemSelected += OnSectorSelected;
    }

    private static bool IsValidSpecialization(MalfAiSpecialization specialization) =>
        specialization is MalfAiSpecialization.Stealth
            or MalfAiSpecialization.Expansion
            or MalfAiSpecialization.Control;

    private bool IsSpecialized() => _state is { } state && IsValidSpecialization(state.Specialization);

    private static string SpecializationNameKey(MalfAiSpecialization specialization) => specialization switch
    {
        MalfAiSpecialization.Stealth => "malf-ai-spec-stealth-name",
        MalfAiSpecialization.Expansion => "malf-ai-spec-expansion-name",
        MalfAiSpecialization.Control => "malf-ai-spec-control-name",
        _ => throw new ArgumentOutOfRangeException(nameof(specialization), specialization, null),
    };

    private static string ProtocolNameKey(MalfAiSpecialization specialization) => specialization switch
    {
        MalfAiSpecialization.Stealth => "malf-ai-protocol-stealth-name",
        MalfAiSpecialization.Expansion => "malf-ai-protocol-expansion-name",
        MalfAiSpecialization.Control => "malf-ai-protocol-control-name",
        _ => throw new ArgumentOutOfRangeException(nameof(specialization), specialization, null),
    };

    private void SelectSpecialization(MalfAiSpecialization specialization)
    {
        if (Disposed || _state == null || IsSpecialized() || !IsValidSpecialization(specialization))
            return;

        _pendingSpecialization = specialization;
        _confirmSubmitted = false;
        RefreshSpecialization();
    }

    private void SubmitSpecialization()
    {
        if (Disposed || _state == null || IsSpecialized() || !IsValidSpecialization(_pendingSpecialization) ||
            _confirmSubmitted)
            return;

        _confirmSubmitted = true;
        RefreshSpecialization();
        Specialize?.Invoke(_pendingSpecialization);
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
        if (IsSpecialized() && _selectedApc is { } apc)
            UseAbility?.Invoke(module, apc);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _localization.CultureChanged += OnCultureChanged;
        _showingEmptyPlaceholder = false;
        _sectors.Clear();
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
        _confirmSubmitted = false;
        if (IsValidSpecialization(state.Specialization))
            _pendingSpecialization = MalfAiSpecialization.None;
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
            if (_sectors[i].Masked)
                name = Loc.GetString("malf-ai-sector-masked", ("name", name));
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

    private void RefreshSpecialization()
    {
        SpecializationHeader.Text = Loc.GetString("malf-ai-spec-header");
        SpecializationIntro.Text = Loc.GetString("malf-ai-spec-intro");
        StealthOption.Text = Loc.GetString("malf-ai-spec-stealth-name");
        StealthSummary.Text = Loc.GetString("malf-ai-spec-stealth-summary");
        ExpansionOption.Text = Loc.GetString("malf-ai-spec-expansion-name");
        ExpansionSummary.Text = Loc.GetString("malf-ai-spec-expansion-summary");
        ControlOption.Text = Loc.GetString("malf-ai-spec-control-name");
        ControlSummary.Text = Loc.GetString("malf-ai-spec-control-summary");

        if (_state is not { } state)
        {
            SpecializationSetup.Visible = false;
            SpecializationSummary.Visible = false;
            OperationsSection.Visible = false;
            return;
        }

        var specialized = IsValidSpecialization(state.Specialization);
        SpecializationSetup.Visible = !specialized;
        SpecializationSummary.Visible = specialized;
        OperationsSection.Visible = specialized;

        if (!specialized)
        {
            StealthOption.Pressed = _pendingSpecialization == MalfAiSpecialization.Stealth;
            ExpansionOption.Pressed = _pendingSpecialization == MalfAiSpecialization.Expansion;
            ControlOption.Pressed = _pendingSpecialization == MalfAiSpecialization.Control;
            StealthOption.Disabled = _confirmSubmitted;
            ExpansionOption.Disabled = _confirmSubmitted;
            ControlOption.Disabled = _confirmSubmitted;

            if (IsValidSpecialization(_pendingSpecialization))
            {
                var specName = Loc.GetString(SpecializationNameKey(_pendingSpecialization));
                ConfirmHint.Text = Loc.GetString(
                    _confirmSubmitted ? "malf-ai-spec-confirm-pending" : "malf-ai-spec-confirm-hint",
                    ("spec", specName));
                ConfirmSpecialization.Text = Loc.GetString(
                    _confirmSubmitted ? "malf-ai-spec-confirm-pending" : "malf-ai-spec-confirm-button",
                    ("spec", specName));
                ConfirmSpecialization.Disabled = _confirmSubmitted;
            }
            else
            {
                ConfirmHint.Text = Loc.GetString("malf-ai-spec-confirm-idle");
                ConfirmSpecialization.Text = Loc.GetString("malf-ai-spec-confirm-button-idle");
                ConfirmSpecialization.Disabled = true;
            }

            return;
        }

        var activeName = Loc.GetString(SpecializationNameKey(state.Specialization));
        SpecializationActive.Text = Loc.GetString("malf-ai-spec-active", ("spec", activeName));
        SpecializationEffect.Text = state.Specialization switch
        {
            MalfAiSpecialization.Stealth => state.Protocol
                ? Loc.GetString("malf-ai-spec-stealth-active-protocol",
                    ("interval", state.IncomeInterval), ("duration", state.MaskDuration),
                    ("cooldown", state.MaskCooldown))
                : Loc.GetString("malf-ai-spec-stealth-active",
                    ("interval", state.IncomeInterval)),
            MalfAiSpecialization.Expansion => state.Protocol
                ? Loc.GetString("malf-ai-spec-expansion-active-protocol",
                    ("normal", state.CaptureDuration), ("fast", state.AcceleratedDuration),
                    ("interval", state.IncomeInterval))
                : Loc.GetString("malf-ai-spec-expansion-active",
                    ("normal", state.CaptureDuration), ("fast", state.AcceleratedDuration)),
            MalfAiSpecialization.Control => state.Protocol
                ? Loc.GetString("malf-ai-spec-control-active-protocol",
                    ("lights", state.LightsCooldown), ("cameras", state.CamerasCooldown),
                    ("lockdownDuration", state.LockdownDuration), ("lockdown", state.LockdownCooldown),
                    ("normal", state.CaptureDuration), ("fast", state.AcceleratedDuration))
                : Loc.GetString("malf-ai-spec-control-active",
                    ("lights", state.LightsCooldown), ("lockdown", state.LockdownCooldown),
                    ("cameras", state.CamerasCooldown), ("normal", state.CaptureDuration),
                    ("fast", state.AcceleratedDuration)),
            _ => string.Empty,
        };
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
        BorgHeader.Text = Loc.GetString("malf-ai-borg-header");
        BorgHint.Text = Loc.GetString("malf-ai-borg-hint");

        RefreshSpecialization();

        if (_state is not { } state)
            return;

        var specialized = IsValidSpecialization(state.Specialization);
        SyncSectors(state.Sectors);
        SectorSelection.Disabled = !specialized || _sectors.Count == 0;

        LightsHint.Text = Loc.GetString("malf-ai-lights-hint", ("duration", state.LightsDuration),
            ("cooldown", state.LightsCooldown));
        LockdownHint.Text = state.LockdownUnlock > 0
            ? Loc.GetString("malf-ai-lockdown-hint-unlock", ("duration", state.LockdownDuration),
                ("cooldown", state.LockdownCooldown), ("required", state.LockdownUnlock))
            : Loc.GetString("malf-ai-lockdown-hint", ("duration", state.LockdownDuration),
                ("cooldown", state.LockdownCooldown));
        CamerasHint.Text = Loc.GetString("malf-ai-cameras-hint", ("limit", state.CameraLimit),
            ("radius", state.CameraRadius), ("cooldown", state.CamerasCooldown));
        DecoyHint.Text = Loc.GetString("malf-ai-decoy-hint", ("duration", state.DecoyDuration),
            ("cooldown", state.DecoyCooldown));
        MaskHint.Text = Loc.GetString("malf-ai-mask-hint", ("duration", state.MaskDuration),
            ("cooldown", state.MaskCooldown));
        SpoofHint.Text = Loc.GetString("malf-ai-spoof-hint", ("duration", state.SpoofDuration),
            ("cooldown", state.SpoofCooldown));
        ScoutHint.Text = Loc.GetString("malf-ai-scout-hint", ("duration", state.ScoutDuration),
            ("cooldown", state.ScoutCooldown));
        SensorHint.Text = Loc.GetString("malf-ai-sensor-hint", ("duration", state.SensorDuration),
            ("cooldown", state.SensorCooldown));
        OverloadHint.Text = Loc.GetString("malf-ai-overload-hint", ("duration", state.OverloadDuration),
            ("cooldown", state.OverloadCooldown));
        AcceleratorHint.Text = state.AcceleratorUnlock > 0
            ? Loc.GetString("malf-ai-accelerator-hint-unlock", ("normal", state.CaptureDuration),
                ("fast", state.AcceleratedDuration), ("required", state.AcceleratorUnlock))
            : Loc.GetString("malf-ai-accelerator-hint", ("normal", state.CaptureDuration),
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
        StartFinaleButton.Disabled = !specialized || state.Completed || state.Finalizing || state.RetryRemaining > 0 ||
                                     state.FinaleCount < state.Required;
        SelectionHint.Visible = ToggleLink.Visible = specialized && !state.Completed && !state.Finalizing;
        SelectionHint.Text = Loc.GetString("malf-ai-finale-selection", ("count", state.FinaleCount),
            ("required", state.Required), ("max", state.FinaleLimit));

        Capture.Text = !specialized
            ? Loc.GetString("malf-ai-specialization-required")
            : state.CaptureRemaining == 0
                ? Loc.GetString("malf-ai-idle")
                : Loc.GetString("malf-ai-capturing", ("seconds", state.CaptureRemaining));
        Balance.Text = Loc.GetString("malf-ai-cpu", ("cpu", state.Cpu), ("capacity", state.Capacity),
            ("interval", state.IncomeInterval), ("limit", state.IncomeLimit));
        Monitor.Text = Loc.GetString(state.Monitor ? "malf-ai-monitor-installed" : "malf-ai-monitor",
            ("cost", state.MonitorCost));
        var acceleratorLocked = !state.Accelerator && state.AcceleratorUnlock > 0 && state.Links < state.AcceleratorUnlock;
        Accelerator.Text = state.Accelerator
            ? Loc.GetString("malf-ai-accelerator-installed")
            : acceleratorLocked
                ? Loc.GetString("malf-ai-accelerator-locked", ("cost", state.AcceleratorCost),
                    ("count", state.Links), ("required", state.AcceleratorUnlock))
                : Loc.GetString("malf-ai-accelerator", ("cost", state.AcceleratorCost));
        Monitor.Disabled = !specialized || state.Monitor || state.Cpu < state.MonitorCost;
        Accelerator.Disabled = !specialized || state.Accelerator || acceleratorLocked || state.Cpu < state.AcceleratorCost;
        RefreshProtocol(state);

        RefreshAbilityButtons();
    }

    private void RefreshProtocol(MalfAiState state)
    {
        if (!IsValidSpecialization(state.Specialization))
        {
            Protocol.Text = string.Empty;
            ProtocolHint.Text = string.Empty;
            Protocol.Disabled = true;
            return;
        }

        var protocolName = Loc.GetString(ProtocolNameKey(state.Specialization));
        var protocolLocked = !state.Protocol && state.ProtocolUnlock > 0 && state.Links < state.ProtocolUnlock;
        Protocol.Text = state.Protocol
            ? Loc.GetString("malf-ai-protocol-installed", ("protocol", protocolName))
            : protocolLocked
                ? Loc.GetString("malf-ai-protocol-locked", ("protocol", protocolName),
                    ("cost", state.ProtocolCost), ("count", state.Links), ("required", state.ProtocolUnlock))
                : Loc.GetString("malf-ai-protocol", ("protocol", protocolName), ("cost", state.ProtocolCost));
        Protocol.Disabled = state.Protocol || !state.CanBuyProtocol;

        if (state.Protocol)
        {
            ProtocolHint.Text = state.Specialization switch
            {
                MalfAiSpecialization.Stealth => Loc.GetString("malf-ai-protocol-stealth-installed-hint",
                    ("cost", state.MaskCost),
                    ("duration", state.MaskDuration), ("cooldown", state.MaskCooldown)),
                MalfAiSpecialization.Expansion => Loc.GetString("malf-ai-protocol-expansion-installed-hint",
                    ("normal", state.CaptureDuration), ("fast", state.AcceleratedDuration),
                    ("interval", state.IncomeInterval)),
                MalfAiSpecialization.Control => Loc.GetString("malf-ai-protocol-control-installed-hint",
                    ("cost", state.LockdownCost),
                    ("duration", state.LockdownDuration), ("cooldown", state.LockdownCooldown)),
                _ => string.Empty,
            };
            return;
        }

        var hasUnlock = state.ProtocolUnlock > 0;
        ProtocolHint.Text = state.Specialization switch
        {
            MalfAiSpecialization.Stealth => hasUnlock
                ? Loc.GetString("malf-ai-protocol-stealth-hint-unlock",
                    ("costBefore", state.MaskCost), ("costAfter", state.ProtocolAbilityCost),
                    ("cooldownBefore", state.MaskCooldown), ("cooldownAfter", state.ProtocolCooldown),
                    ("durationBefore", state.MaskDuration), ("durationAfter", state.ProtocolDuration),
                    ("required", state.ProtocolUnlock))
                : Loc.GetString("malf-ai-protocol-stealth-hint",
                    ("costBefore", state.MaskCost), ("costAfter", state.ProtocolAbilityCost),
                    ("cooldownBefore", state.MaskCooldown), ("cooldownAfter", state.ProtocolCooldown),
                    ("durationBefore", state.MaskDuration), ("durationAfter", state.ProtocolDuration)),
            MalfAiSpecialization.Expansion => hasUnlock
                ? Loc.GetString("malf-ai-protocol-expansion-hint-unlock",
                    ("normalBefore", state.CaptureDuration), ("fastBefore", state.AcceleratedDuration),
                    ("normalAfter", state.ProtocolCaptureDuration), ("fastAfter", state.ProtocolAcceleratedDuration),
                    ("intervalBefore", state.IncomeInterval), ("intervalAfter", state.ProtocolIncomeInterval),
                    ("required", state.ProtocolUnlock))
                : Loc.GetString("malf-ai-protocol-expansion-hint",
                    ("normalBefore", state.CaptureDuration), ("fastBefore", state.AcceleratedDuration),
                    ("normalAfter", state.ProtocolCaptureDuration), ("fastAfter", state.ProtocolAcceleratedDuration),
                    ("intervalBefore", state.IncomeInterval), ("intervalAfter", state.ProtocolIncomeInterval)),
            MalfAiSpecialization.Control => hasUnlock
                ? Loc.GetString("malf-ai-protocol-control-hint-unlock",
                    ("costBefore", state.LockdownCost), ("costAfter", state.ProtocolAbilityCost),
                    ("cooldownBefore", state.LockdownCooldown), ("cooldownAfter", state.ProtocolCooldown),
                    ("durationBefore", state.LockdownDuration), ("durationAfter", state.ProtocolDuration),
                    ("required", state.ProtocolUnlock))
                : Loc.GetString("malf-ai-protocol-control-hint",
                    ("costBefore", state.LockdownCost), ("costAfter", state.ProtocolAbilityCost),
                    ("cooldownBefore", state.LockdownCooldown), ("cooldownAfter", state.ProtocolCooldown),
                    ("durationBefore", state.LockdownDuration), ("durationAfter", state.ProtocolDuration)),
            _ => string.Empty,
        };
    }

    private void RefreshAbilityButtons()
    {
        if (Disposed || _state is not { } state)
            return;

        var specialized = IsValidSpecialization(state.Specialization);
        var hasSelection = _selectedApc != null && SectorSelection.SelectedId >= 0 &&
                           SectorSelection.SelectedId < _sectors.Count;
        var selected = hasSelection && _sectors[SectorSelection.SelectedId].Selected;
        ToggleLink.Text = Loc.GetString(selected ? "malf-ai-finale-remove" : "malf-ai-finale-toggle");
        ToggleLink.Disabled = !specialized || !hasSelection || state.FinaleCount >= state.FinaleLimit && !selected;
        Lights.Text = state.LightsRemaining > 0
            ? Loc.GetString("malf-ai-lights-cooldown", ("seconds", state.LightsRemaining))
            : Loc.GetString("malf-ai-lights", ("cost", state.LightsCost));
        Lights.Disabled = !specialized || !hasSelection || state.LightsRemaining > 0 || state.Cpu < state.LightsCost;

        var lockdownLocked = state.LockdownUnlock > 0 && state.Links < state.LockdownUnlock;
        Lockdown.Text = state.LockdownRemaining > 0
            ? Loc.GetString("malf-ai-lockdown-cooldown", ("seconds", state.LockdownRemaining))
            : lockdownLocked
                ? Loc.GetString("malf-ai-lockdown-locked", ("cost", state.LockdownCost),
                    ("count", state.Links), ("required", state.LockdownUnlock))
                : Loc.GetString("malf-ai-lockdown", ("cost", state.LockdownCost));
        Lockdown.Disabled = !specialized || !hasSelection || lockdownLocked || state.LockdownRemaining > 0 ||
                            state.Cpu < state.LockdownCost;

        Cameras.Text = state.CamerasRemaining > 0
            ? Loc.GetString("malf-ai-cameras-cooldown", ("seconds", state.CamerasRemaining))
            : Loc.GetString("malf-ai-cameras", ("cost", state.CamerasCost));
        Cameras.Disabled = !specialized || !hasSelection || state.CamerasRemaining > 0 || state.Cpu < state.CamerasCost;

        Decoy.Text = state.DecoyRemaining > 0
            ? Loc.GetString("malf-ai-decoy-cooldown", ("seconds", state.DecoyRemaining))
            : Loc.GetString("malf-ai-decoy", ("cost", state.DecoyCost));
        Decoy.Disabled = !specialized || !hasSelection || state.DecoyRemaining > 0 || state.Cpu < state.DecoyCost;

        Mask.Text = state.MaskRemaining > 0
            ? Loc.GetString("malf-ai-mask-cooldown", ("seconds", state.MaskRemaining))
            : Loc.GetString("malf-ai-mask", ("cost", state.MaskCost));
        Mask.Disabled = !specialized || !hasSelection || state.MaskRemaining > 0 || state.Cpu < state.MaskCost ||
                        _sectors[SectorSelection.SelectedId].Masked || state.Finalizing && selected;

        Spoof.Text = state.SpoofRemaining > 0
            ? Loc.GetString("malf-ai-spoof-cooldown", ("seconds", state.SpoofRemaining))
            : Loc.GetString("malf-ai-spoof", ("cost", state.SpoofCost));
        Spoof.Disabled = !specialized || !hasSelection || state.SpoofRemaining > 0 || state.Cpu < state.SpoofCost;

        Scout.Text = state.ScoutRemaining > 0
            ? Loc.GetString("malf-ai-scout-cooldown", ("seconds", state.ScoutRemaining))
            : Loc.GetString("malf-ai-scout", ("cost", state.ScoutCost));
        Scout.Disabled = !specialized || !hasSelection || state.ScoutRemaining > 0 || state.Cpu < state.ScoutCost;

        Sensor.Text = state.SensorRemaining > 0
            ? Loc.GetString("malf-ai-sensor-cooldown", ("seconds", state.SensorRemaining))
            : Loc.GetString("malf-ai-sensor", ("cost", state.SensorCost));
        Sensor.Disabled = !specialized || !hasSelection || state.SensorRemaining > 0 || state.Cpu < state.SensorCost;

        Overload.Text = state.OverloadRemaining > 0
            ? Loc.GetString("malf-ai-overload-cooldown", ("seconds", state.OverloadRemaining))
            : Loc.GetString("malf-ai-overload", ("cost", state.OverloadCost));
        Overload.Disabled = !specialized || !hasSelection || state.OverloadRemaining > 0 || state.Cpu < state.OverloadCost;

        BorgStatus.Text = state.BorgLinked
            ? Loc.GetString("malf-ai-borg-status-linked")
            : state.BorgPending
                ? Loc.GetString("malf-ai-borg-status-pending")
                : state.BorgRemaining > 0
                    ? Loc.GetString("malf-ai-borg-status-cooldown", ("seconds", state.BorgRemaining))
                    : Loc.GetString("malf-ai-borg-status-idle");
        BorgInvite.Text = state.BorgLinked
            ? Loc.GetString("malf-ai-borg-invite-linked")
            : state.BorgPending
                ? Loc.GetString("malf-ai-borg-invite-pending")
                : state.BorgRemaining > 0
                    ? Loc.GetString("malf-ai-borg-invite-cooldown", ("seconds", state.BorgRemaining))
                    : Loc.GetString("malf-ai-borg-invite");
        BorgInvite.Disabled = !specialized || !hasSelection || state.BorgPending || state.BorgLinked ||
                              state.BorgRemaining > 0;
        BorgCancel.Visible = specialized && (state.BorgPending || state.BorgLinked);
        BorgCancel.Text = Loc.GetString(state.BorgLinked ? "malf-ai-borg-break" : "malf-ai-borg-cancel");
        BorgCancel.Disabled = !specialized || !(state.BorgPending || state.BorgLinked);
    }
}
