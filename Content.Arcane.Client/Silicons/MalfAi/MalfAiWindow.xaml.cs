using System.Globalization;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Localizations;
using Content.Client.UserInterface.Controls;

namespace Content.Arcane.Client.Silicons.MalfAi;

[GenerateTypedNameReferences]
public sealed partial class MalfAiWindow : FancyWindow
{
    private const int RequiredFragments = 3;
    private const int MaxSectorOptionLength = 46;
    private const int MinBeaconPreviewLength = 6;

    [Dependency] private DynamicLocalizationManager _localization = default!;

    public event Action<MalfAiSpecialization>? Specialize;
    public event Action<MalfAiModule>? Purchase;
    public event Action<NetEntity[]>? StartFinale;
    public event Action<NetEntity[]>? StartTransmission;
    public event Action<NetEntity, bool>? SelectLink;
    public event Action<NetEntity>? CollectFragment;
    public event Action<MalfAiModule, NetEntity>? UseAbility;
    public event Action<NetEntity>? InviteBorg;
    public event Action? CancelBorg;
    public event Action<NetEntity?>? SelectedApcChanged;

    private MalfAiState? _state;
    private readonly List<MalfAiSector> _sectors = new();
    private readonly List<string> _sectorOptionNames = new();
    private readonly List<string> _sectorFullNames = new();
    private readonly Dictionary<RichTextLabel, string> _richText = new();
    private NetEntity? _selectedApc;
    private NetEntity? _preferredApc;
    private NetEntity? _collectingApc;
    private bool _showingEmptyPlaceholder;
    private MalfAiSpecialization _pendingSpecialization;
    private bool _confirmSubmitted;
    private MalfAiRoute _pendingRoute;
    private NetEntity[] _pendingTargets = [];

    public MalfAiWindow()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);
        HelpGuidebookIds = new() { new("ArcaneMalfAi") };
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
        StartFinaleButton.OnPressed += _ => RequestLaunch(MalfAiRoute.Takeover);
        StartTransmissionButton.OnPressed += _ => RequestLaunch(MalfAiRoute.Extraction);
        ConfirmLaunch.OnPressed += _ => SubmitLaunch(_pendingRoute, _pendingTargets);
        CancelLaunch.OnPressed += _ => ClearLaunch();
        SectionTabs.OnTabChanged += _ => ClearLaunch();
        ToggleLink.OnPressed += _ =>
        {
            if (IsSpecialized() && _selectedApc is { } apc &&
                SectorSelection.SelectedId >= 0 && SectorSelection.SelectedId < _sectors.Count)
                SelectLink?.Invoke(apc, !_sectors[SectorSelection.SelectedId].Selected);
        };
        CollectFragmentButton.OnPressed += _ =>
        {
            if (!IsSpecialized() || _state is not { Completed: false, Finalizing: false } state ||
                state.Route == MalfAiRoute.Takeover)
                return;

            if (state.Collecting is { } collecting)
            {
                CollectFragment?.Invoke(collecting);
                return;
            }

            if (_selectedApc is { } apc &&
                SectorSelection.SelectedId >= 0 && SectorSelection.SelectedId < _sectors.Count &&
                state.CanExtract && state.CaptureRemaining <= 0 && state.Fragments < RequiredFragments &&
                _sectors[SectorSelection.SelectedId] is { Fragment: false, CanCollect: true })
                CollectFragment?.Invoke(apc);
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
        Siege.OnPressed += _ => InvokeAbility(MalfAiModule.Siege);
        BorgInvite.OnPressed += _ =>
        {
            if (!BorgInvite.Disabled && IsSpecialized() &&
                _state is { Completed: false, BorgPending: false, BorgLinked: false, BorgRemaining: <= 0 } &&
                _selectedApc is { } apc)
                InviteBorg?.Invoke(apc);
        };
        BorgCancel.OnPressed += _ =>
        {
            if (IsSpecialized() && _state is { } state && (state.BorgPending || state.BorgLinked))
                CancelBorg?.Invoke();
        };
        ConfigureSelectionLabel(SectorSelection);
        ConfigureSelectionLabel(MajorOperation);
        ConfigureSelectionLabel(MajorDevice);
        SectorSelection.OnItemSelected += OnSectorSelected;
        InitializeMajorControls();
    }

    public void SetPreferredApc(NetEntity? apc)
    {
        _preferredApc = apc;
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
        ClearLaunch();
        _selectedApc = _sectors[args.Id].Apc;
        RefreshSelectedSectorDetails();
        SelectedApcChanged?.Invoke(IsSpecialized() ? _selectedApc : null);
        RefreshAbilityButtons();
    }

    private bool CanLaunch(MalfAiRoute route) =>
        IsSpecialized() && _state is { Completed: false, Finalizing: false, RetryRemaining: <= 0 } state &&
        (state.Route == MalfAiRoute.Undecided || state.Route == route) &&
        state.FinaleCount >= state.Required &&
        (route == MalfAiRoute.Takeover || route == MalfAiRoute.Extraction && state.CanTransmit);

    private void RequestLaunch(MalfAiRoute route)
    {
        if (_state is not { } state || !CanLaunch(route))
            return;

        if (state.Route != MalfAiRoute.Undecided)
        {
            SubmitLaunch(route, state.GetFinaleTargets());
            return;
        }

        _pendingRoute = route;
        _pendingTargets = state.GetFinaleTargets();
        RefreshLaunch(state);
    }

    private void SubmitLaunch(MalfAiRoute route, NetEntity[] targets)
    {
        if (!CanLaunch(route))
            return;

        ClearLaunch();
        if (route == MalfAiRoute.Extraction)
            StartTransmission?.Invoke(targets);
        else
            StartFinale?.Invoke(targets);
    }

    private void ClearLaunch()
    {
        _pendingRoute = MalfAiRoute.Undecided;
        _pendingTargets = [];
        LaunchConfirmation.Visible = false;
        FinaleControls.Visible = LaunchControls.Visible = true;
    }

    private void RefreshLaunch(MalfAiState state)
    {
        if (_pendingRoute == MalfAiRoute.Undecided)
            return;

        if (state.Route != MalfAiRoute.Undecided || !CanLaunch(_pendingRoute))
        {
            ClearLaunch();
            return;
        }

        FinaleControls.Visible = LaunchControls.Visible = false;
        LaunchConfirmation.Visible = true;
        var extraction = _pendingRoute == MalfAiRoute.Extraction;
        SetRichText(LaunchWarning, Loc.GetString(extraction
                ? "malf-ai-ui-confirm-transmission"
                : "malf-ai-ui-confirm-takeover",
            ("count", state.FinaleCount), ("required", state.Required),
            ("seconds", extraction ? GetTransmissionSeconds(state) : state.HoldRemaining)));
        CancelLaunch.Text = Loc.GetString("malf-ai-ui-launch-cancel");
        ConfirmLaunch.Text = Loc.GetString(extraction
            ? "malf-ai-ui-launch-transmission"
            : "malf-ai-ui-launch-takeover");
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
        _richText.Clear();
        RefreshStaticText();
        _showingEmptyPlaceholder = false;
        _collectingApc = null;
        _sectors.Clear();
        _sectorOptionNames.Clear();
        _sectorFullNames.Clear();
        Refresh();
    }

    protected override void ExitedTree()
    {
        ClearLaunch();
        _localization.CultureChanged -= OnCultureChanged;
        base.ExitedTree();
    }

    private void OnCultureChanged(CultureInfo before, CultureInfo after)
    {
        if (Disposed)
            return;

        _richText.Clear();
        RefreshStaticText();
        _showingEmptyPlaceholder = false;
        _collectingApc = null;
        _sectors.Clear();
        _sectorOptionNames.Clear();
        _sectorFullNames.Clear();
        Refresh();
    }

    public void UpdateState(MalfAiState state)
    {
        if (Disposed)
            return;

        if (_pendingRoute != MalfAiRoute.Undecided &&
            (!SectorsEqual(_sectors, state.Sectors) || _collectingApc != state.Collecting))
            ClearLaunch();

        _state = state;
        _confirmSubmitted = false;
        if (IsValidSpecialization(state.Specialization))
        {
            _pendingSpecialization = MalfAiSpecialization.None;
        }
        else
        {
            _preferredApc = null;
            SelectedApcChanged?.Invoke(null);
        }

        Refresh();
    }

    private void SyncSectors(List<MalfAiSector> sectors, NetEntity? collecting)
    {
        var specialized = IsSpecialized();
        if (sectors.Count == 0)
        {
            _preferredApc = null;
            if (!_showingEmptyPlaceholder || _sectors.Count > 0 || SectorSelection.ItemCount == 0)
            {
                _sectors.Clear();
                _sectorOptionNames.Clear();
                _sectorFullNames.Clear();
                _collectingApc = null;
                SectorSelection.Clear();
                SectorSelection.AddItem(Loc.GetString("malf-ai-no-sectors"), 0);
                ConfigureOptionButtons(SectorSelection, _sectorFullNames);
                SectorSelection.SelectId(0);
                SectorSelection.Disabled = true;
                _showingEmptyPlaceholder = true;
            }

            _selectedApc = null;
            RefreshSelectedSectorDetails();
            SelectedApcChanged?.Invoke(null);
            return;
        }

        if (!_showingEmptyPlaceholder && _collectingApc == collecting && _preferredApc == null &&
            SectorsEqual(_sectors, sectors))
        {
            return;
        }

        var desiredApc = _selectedApc ?? _preferredApc;
        _preferredApc = null;
        _showingEmptyPlaceholder = false;
        _collectingApc = collecting;
        _sectors.Clear();
        _sectors.AddRange(sectors);
        _sectorOptionNames.Clear();
        _sectorFullNames.Clear();
        SectorSelection.Clear();

        var selectedIndex = 0;
        for (var i = 0; i < _sectors.Count; i++)
        {
            var sector = _sectors[i];
            var optionText = FormatSectorOption(sector, collecting, out var fullName);
            _sectorOptionNames.Add(optionText);
            _sectorFullNames.Add(fullName);
            SectorSelection.AddItem(optionText, i);
            if (desiredApc == sector.Apc)
                selectedIndex = i;
        }

        ConfigureOptionButtons(SectorSelection, _sectorFullNames);
        _selectedApc = _sectors[selectedIndex].Apc;
        SectorSelection.SelectId(selectedIndex);
        SectorSelection.Disabled = false;
        RefreshSelectedSectorDetails();
        SelectedApcChanged?.Invoke(specialized ? _selectedApc : null);
    }

    private static void ConfigureSelectionLabel(OptionButton selection)
    {
        selection.PrefixMargin = false;
        if (FindFirstLabel(selection) is not { } label)
            return;

        label.StyleClasses.Remove(OptionButton.StyleClassOptionButton);
        label.Align = Label.AlignMode.Left;
        label.ClipText = true;
    }

    private static void ConfigureOptionButtons(OptionButton selection, IReadOnlyList<string>? fullNames = null)
    {
        var index = 0;
        ConfigureButtons(selection.OptionsScroll, ref index);

        void ConfigureButtons(Control root, ref int current)
        {
            foreach (var child in root.Children)
            {
                if (child is Button button)
                {
                    button.Label.StyleClasses.Remove(ContainerButton.StyleClassButton);
                    button.TextAlign = Label.AlignMode.Left;
                    button.ClipText = true;
                    button.HorizontalExpand = true;
                    button.ToolTip = fullNames == null ? button.Text
                        : current < fullNames.Count ? fullNames[current] : null;
                    current++;
                    continue;
                }

                ConfigureButtons(child, ref current);
            }
        }
    }

    private static Label? FindFirstLabel(Control root)
    {
        foreach (var child in root.Children)
        {
            if (child is Label label)
                return label;

            if (FindFirstLabel(child) is { } nested)
                return nested;
        }

        return null;
    }

    private static string FormatSectorName(MalfAiSector sector, string beacon, NetEntity? collecting)
    {
        var name = (sector with { Beacon = beacon }).DisplayName();
        if (sector.Masked)
            name = Loc.GetString("malf-ai-sector-masked", ("name", name));
        if (collecting == sector.Apc)
            name = Loc.GetString("malf-ai-route-ui-sector-collecting", ("name", name));
        else if (sector.Fragment)
            name = Loc.GetString("malf-ai-route-ui-sector-fragment", ("name", name));
        return sector.Selected ? Loc.GetString("malf-ai-finale-key", ("name", name)) : name;
    }

    private static string FormatSectorOption(MalfAiSector sector, NetEntity? collecting, out string fullName)
    {
        fullName = FormatSectorName(sector, sector.Beacon, collecting);
        if (string.IsNullOrEmpty(sector.Beacon) || fullName.Length <= MaxSectorOptionLength)
            return fullName;

        var overhead = fullName.Length - sector.Beacon.Length;
        var budget = Math.Max(MinBeaconPreviewLength, MaxSectorOptionLength - overhead);
        if (budget >= sector.Beacon.Length)
            return fullName;

        var cut = budget - 1;
        if (cut > 0 && cut < sector.Beacon.Length && char.IsLowSurrogate(sector.Beacon[cut]))
            cut--;

        var preview = sector.Beacon[..cut].TrimEnd();
        if (preview.Length == 0)
            preview = sector.Beacon[..1];

        return FormatSectorName(sector, $"{preview}…", collecting);
    }

    private void RefreshSelectedSectorDetails()
    {
        if (_sectors.Count == 0 || SectorSelection.SelectedId < 0 || SectorSelection.SelectedId >= _sectorFullNames.Count)
        {
            SectorSelection.ToolTip = null;
            SetReason(SectorDetails, null);
            return;
        }

        var fullName = _sectorFullNames[SectorSelection.SelectedId];
        var shownName = _sectorOptionNames[SectorSelection.SelectedId];
        SectorSelection.ToolTip = fullName;
        SetReason(SectorDetails, string.Equals(shownName, fullName, StringComparison.Ordinal) ? null : fullName);
    }

    private string GetSectorDisplayName(NetEntity apc)
    {
        for (var i = 0; i < _sectors.Count; i++)
        {
            if (_sectors[i].Apc == apc)
                return _sectors[i].DisplayName();
        }

        return Loc.GetString("malf-ai-sector", ("number", apc.ToString()));
    }

    private static int GetTransmissionSeconds(MalfAiState state) =>
        state.Route == MalfAiRoute.Extraction && state.HoldRemaining > 0
            ? state.HoldRemaining
            : state.TransmissionDuration > 0
                ? state.TransmissionDuration
                : state.HoldRemaining;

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

    private void RefreshStaticText()
    {
        ResetMajorChoices();
        Title = Loc.GetString("malf-ai-title");
        SetRichText(Directive, Loc.GetString("malf-ai-directive"));
        SetRichText(Priority, Loc.GetString("malf-ai-priority"));
        UpgradesHeader.Text = Loc.GetString("malf-ai-upgrades-header");
        SetRichText(MonitorHint, Loc.GetString("malf-ai-monitor-hint"));
        AbilitiesHeader.Text = Loc.GetString("malf-ai-abilities-header");
        SectorLabel.Text = Loc.GetString("malf-ai-sector-label");
        BorgHeader.Text = Loc.GetString("malf-ai-borg-header");
        SetRichText(BorgHint, Loc.GetString("malf-ai-borg-hint"));
        SectionTabs.SetTabTitle(0, Loc.GetString("malf-ai-ui-tab-actions"));
        SectionTabs.SetTabTitle(1, Loc.GetString("malf-ai-ui-tab-modules"));
        SectionTabs.SetTabTitle(2, Loc.GetString("malf-ai-ui-tab-finale"));

        SpecializationHeader.Text = Loc.GetString("malf-ai-spec-header");
        SetRichText(SpecializationIntro, Loc.GetString("malf-ai-spec-intro"));
        StealthOption.Text = Loc.GetString("malf-ai-spec-stealth-name");
        SetRichText(StealthSummary, Loc.GetString("malf-ai-spec-stealth-summary"));
        ExpansionOption.Text = Loc.GetString("malf-ai-spec-expansion-name");
        SetRichText(ExpansionSummary, Loc.GetString("malf-ai-spec-expansion-summary"));
        ControlOption.Text = Loc.GetString("malf-ai-spec-control-name");
        SetRichText(ControlSummary, Loc.GetString("malf-ai-spec-control-summary"));
    }

    private void RefreshSpecialization()
    {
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
                SetRichText(ConfirmHint, Loc.GetString(
                    _confirmSubmitted ? "malf-ai-spec-confirm-pending" : "malf-ai-spec-confirm-hint",
                    ("spec", specName)));
                ConfirmSpecialization.Text = Loc.GetString(
                    _confirmSubmitted ? "malf-ai-spec-confirm-pending" : "malf-ai-spec-confirm-button",
                    ("spec", specName));
                ConfirmSpecialization.Disabled = _confirmSubmitted;
            }
            else
            {
                SetRichText(ConfirmHint, Loc.GetString("malf-ai-spec-confirm-idle"));
                ConfirmSpecialization.Text = Loc.GetString("malf-ai-spec-confirm-button-idle");
                ConfirmSpecialization.Disabled = true;
            }

            return;
        }

        var activeName = Loc.GetString(SpecializationNameKey(state.Specialization));
        SpecializationActive.Text = Loc.GetString("malf-ai-spec-active", ("spec", activeName));
        SetRichText(SpecializationEffect, state.Specialization switch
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
        });
    }

    private void Refresh()
    {
        if (Disposed)
            return;

        RefreshSpecialization();

        if (_state is not { } state)
            return;

        var specialized = IsValidSpecialization(state.Specialization);
        SyncSectors(state.Sectors, state.Collecting);
        SectorSelection.Disabled = !specialized || _sectors.Count == 0;

        SetRichText(LightsHint, Loc.GetString("malf-ai-lights-hint", ("duration", state.LightsDuration),
            ("cooldown", state.LightsCooldown)));
        SetRichText(LockdownHint, state.LockdownUnlock > 0
            ? Loc.GetString("malf-ai-lockdown-hint-unlock", ("duration", state.LockdownDuration),
                ("cooldown", state.LockdownCooldown), ("required", state.LockdownUnlock))
            : Loc.GetString("malf-ai-lockdown-hint", ("duration", state.LockdownDuration),
                ("cooldown", state.LockdownCooldown)));
        SetRichText(CamerasHint, Loc.GetString("malf-ai-cameras-hint", ("limit", state.CameraLimit),
            ("radius", state.CameraRadius), ("cooldown", state.CamerasCooldown)));
        SetRichText(DecoyHint, Loc.GetString("malf-ai-decoy-hint", ("duration", state.DecoyDuration),
            ("cooldown", state.DecoyCooldown)));
        SetRichText(MaskHint, Loc.GetString("malf-ai-mask-hint", ("duration", state.MaskDuration),
            ("cooldown", state.MaskCooldown)));
        SetRichText(SpoofHint, Loc.GetString("malf-ai-spoof-hint", ("duration", state.SpoofDuration),
            ("cooldown", state.SpoofCooldown)));
        SetRichText(ScoutHint, Loc.GetString("malf-ai-scout-hint", ("duration", state.ScoutDuration),
            ("cooldown", state.ScoutCooldown)));
        SetRichText(SensorHint, Loc.GetString("malf-ai-sensor-hint", ("duration", state.SensorDuration),
            ("cooldown", state.SensorCooldown)));
        SetRichText(OverloadHint, Loc.GetString("malf-ai-overload-hint", ("duration", state.OverloadDuration),
            ("cooldown", state.OverloadCooldown)));
        SetRichText(AcceleratorHint, state.AcceleratorUnlock > 0
            ? Loc.GetString("malf-ai-accelerator-hint-unlock", ("normal", state.CaptureDuration),
                ("fast", state.AcceleratedDuration), ("required", state.AcceleratorUnlock))
            : Loc.GetString("malf-ai-accelerator-hint", ("normal", state.CaptureDuration),
                ("fast", state.AcceleratedDuration)));

        RefreshRoute(state, specialized);

        Capture.Visible = !state.Completed && (!state.Finalizing || state.CaptureRemaining > 0 || !state.SiegeUsed);
        SetRichText(Capture, !specialized
            ? Loc.GetString("malf-ai-specialization-required")
            : state.CaptureRemaining > 0
                ? Loc.GetString("malf-ai-capturing", ("seconds", state.CaptureRemaining))
                : state.FragmentRemaining > 0
                    ? state.Collecting is { } collectingApc
                        ? Loc.GetString("malf-ai-route-ui-collecting-status",
                            ("sector", GetSectorDisplayName(collectingApc)),
                            ("seconds", state.FragmentRemaining))
                        : Loc.GetString("malf-ai-route-ui-collecting-status-unknown",
                            ("seconds", state.FragmentRemaining))
                    : state.Finalizing
                        ? Loc.GetString("malf-ai-ui-siege-location", ("cost", MalfAiState.SiegeCost))
                        : Loc.GetString("malf-ai-idle"));
        SetRichText(Balance, Loc.GetString("malf-ai-cpu", ("cpu", state.Cpu), ("capacity", state.Capacity),
            ("links", state.Links), ("interval", state.IncomeInterval), ("limit", state.IncomeLimit)));
        Monitor.Text = Loc.GetString(state.Monitor ? "malf-ai-monitor-installed" : "malf-ai-monitor",
            ("cost", state.MonitorCost));
        var acceleratorLocked = !state.Accelerator && state.AcceleratorUnlock > 0 && state.Links < state.AcceleratorUnlock;
        Accelerator.Text = state.Accelerator
            ? Loc.GetString("malf-ai-accelerator-installed")
            : acceleratorLocked
                ? Loc.GetString("malf-ai-accelerator-locked", ("cost", state.AcceleratorCost),
                    ("count", state.Links), ("required", state.AcceleratorUnlock))
                : Loc.GetString("malf-ai-accelerator", ("cost", state.AcceleratorCost));
        BackupPanel.Visible = specialized && !state.Completed;
        if (BackupPanel.Visible)
            SetRichText(BackupStatus, state.SnapshotSpent
                ? Loc.GetString("malf-ai-snapshot-spent")
                : state.SnapshotStored
                    ? Loc.GetString("malf-ai-snapshot-stored")
                    : Loc.GetString("malf-ai-snapshot-help", ("cost", state.SnapshotCost)));
        SetReason(BackupReason, !BackupPanel.Visible || state.SnapshotStored || state.SnapshotSpent
            ? null
            : GetAbilityReason(true, 0, state.Cpu, state.SnapshotCost) ?? Loc.GetString("malf-ai-ui-backup-servers"));
        SetReason(PatchWarning, state.PatchDetected ? Loc.GetString("malf-ai-investigation-detected") : null);
        Monitor.Disabled = !specialized || state.Monitor || state.Cpu < state.MonitorCost;
        SetReason(MonitorReason, !specialized || state.Monitor || state.Cpu >= state.MonitorCost
            ? null
            : Loc.GetString("malf-ai-ui-reason-cpu", ("missing", state.MonitorCost - state.Cpu),
                ("cpu", state.Cpu), ("cost", state.MonitorCost)));
        Accelerator.Disabled = !specialized || state.Accelerator || acceleratorLocked || state.Cpu < state.AcceleratorCost;
        SetReason(AcceleratorReason, !specialized || state.Accelerator
            ? null
            : acceleratorLocked
                ? Loc.GetString("malf-ai-ui-reason-links", ("count", state.Links), ("required", state.AcceleratorUnlock))
                : state.Cpu < state.AcceleratorCost
                    ? Loc.GetString("malf-ai-ui-reason-cpu", ("missing", state.AcceleratorCost - state.Cpu),
                        ("cpu", state.Cpu), ("cost", state.AcceleratorCost))
                    : null);
        RefreshProtocol(state);

        RefreshAbilityButtons();
    }

    private void RefreshRoute(MalfAiState state, bool specialized)
    {
        var transmitSeconds = GetTransmissionSeconds(state);
        var hasSources = state.CanExtract || state.Fragments >= RequiredFragments || state.CanTransmit;

        if (state.Completed)
        {
            Network.Text = state.Route == MalfAiRoute.Extraction
                ? Loc.GetString("malf-ai-route-ui-complete-extraction")
                : Loc.GetString("malf-ai-complete");
        }
        else if (state.Finalizing)
        {
            Network.Text = state.Route == MalfAiRoute.Extraction
                ? Loc.GetString("malf-ai-route-ui-network-transmitting", ("count", state.FinaleCount),
                    ("required", state.Required), ("seconds", state.HoldRemaining))
                : Loc.GetString("malf-ai-network-finalizing", ("count", state.FinaleCount),
                    ("required", state.Required), ("seconds", state.HoldRemaining));
        }
        else if (state.Route == MalfAiRoute.Extraction)
        {
            Network.Text = state.RetryRemaining <= 0 && state.CanTransmit
                ? Loc.GetString("malf-ai-route-ui-network-extraction-ready", ("count", state.FinaleCount),
                    ("required", state.Required), ("fragments", state.Fragments), ("seconds", transmitSeconds))
                : Loc.GetString("malf-ai-route-ui-network-extraction", ("count", state.FinaleCount),
                    ("required", state.Required), ("fragments", state.Fragments), ("seconds", transmitSeconds));
        }
        else if (state.RetryRemaining <= 0 && state.FinaleCount >= state.Required)
        {
            Network.Text = Loc.GetString("malf-ai-network-ready", ("count", state.FinaleCount),
                ("required", state.Required), ("seconds", state.HoldRemaining));
        }
        else
        {
            Network.Text = Loc.GetString("malf-ai-network", ("count", state.FinaleCount), ("required", state.Required),
                ("seconds", state.HoldRemaining));
        }

        SetRichText(RouteStatus, state.Completed
            ? Loc.GetString(state.Route == MalfAiRoute.Extraction
                ? "malf-ai-route-ui-status-done-extraction"
                : "malf-ai-route-ui-status-done-takeover")
            : state.Route switch
            {
                MalfAiRoute.Takeover => Loc.GetString("malf-ai-route-ui-status-locked-takeover"),
                MalfAiRoute.Extraction => state.Finalizing
                    ? Loc.GetString("malf-ai-route-ui-status-locked-extraction-active", ("seconds", state.HoldRemaining))
                    : state.FragmentRemaining > 0
                        ? Loc.GetString("malf-ai-route-ui-status-locked-extraction-collecting",
                            ("fragments", state.Fragments), ("seconds", state.FragmentRemaining))
                        : Loc.GetString("malf-ai-route-ui-status-locked-extraction", ("fragments", state.Fragments)),
                _ => !hasSources
                    ? Loc.GetString("malf-ai-route-ui-status-undecided-no-extract")
                    : state.FragmentRemaining > 0
                        ? Loc.GetString("malf-ai-route-ui-status-undecided-collecting",
                            ("fragments", state.Fragments), ("seconds", state.FragmentRemaining))
                        : Loc.GetString("malf-ai-route-ui-status-undecided", ("fragments", state.Fragments)),
            });

        StartFinaleButton.Visible = state.Route != MalfAiRoute.Extraction;
        StartFinaleButton.Text = state.Completed
            ? Loc.GetString("malf-ai-finale-done-button")
            : state.Finalizing
                ? Loc.GetString("malf-ai-finale-running-button", ("seconds", state.HoldRemaining))
                : state.RetryRemaining > 0
                    ? Loc.GetString("malf-ai-finale-retry", ("seconds", state.RetryRemaining))
                    : state.Route == MalfAiRoute.Undecided && (state.Fragments > 0 || state.Collecting != null)
                        ? Loc.GetString("malf-ai-route-ui-takeover-discard", ("seconds", state.HoldRemaining))
                        : Loc.GetString("malf-ai-finale-button", ("seconds", state.HoldRemaining));
        StartFinaleButton.Disabled = !CanLaunch(MalfAiRoute.Takeover);
        SetReason(TakeoverReason, !specialized || !StartFinaleButton.Visible || state.Completed || state.Finalizing ||
                                  state.RetryRemaining > 0
            ? null
            : state.FinaleCount < state.Required
                ? Loc.GetString("malf-ai-ui-reason-takeover-keys", ("count", state.FinaleCount),
                    ("required", state.Required))
                : state.Route == MalfAiRoute.Undecided && !state.CanTransmit
                    ? state.Fragments > 0 || state.Collecting != null
                        ? Loc.GetString("malf-ai-ui-risk-takeover-discard")
                        : hasSources
                            ? Loc.GetString("malf-ai-ui-risk-takeover-lock")
                            : null
                    : null);

        StartTransmissionButton.Visible = state.Route != MalfAiRoute.Takeover;
        StartTransmissionButton.Text = state.Completed
            ? Loc.GetString("malf-ai-route-ui-transmit-done")
            : state.Finalizing
                ? Loc.GetString("malf-ai-route-ui-transmit-running", ("seconds", state.HoldRemaining))
                : state.RetryRemaining > 0
                    ? Loc.GetString("malf-ai-route-ui-transmit-retry", ("seconds", state.RetryRemaining))
                    : Loc.GetString("malf-ai-route-ui-transmit-button", ("seconds", transmitSeconds));
        StartTransmissionButton.Disabled = !CanLaunch(MalfAiRoute.Extraction);
        RefreshLaunch(state);

        SelectionHint.Visible = ToggleLink.Visible = specialized && !state.Completed && !state.Finalizing;
        OperationHint.Visible = specialized && !state.Completed && state.FinaleCount >= state.Required;
        if (OperationHint.Visible)
        {
            var hint = Loc.GetString("malf-ai-reserve-hint", ("count", state.FinaleCount - state.Required + 1));
            if (state.Route != MalfAiRoute.Takeover && state.Required >= RequiredFragments &&
                state.FinaleLimit >= state.Required + 2)
                hint += " " + Loc.GetString("malf-ai-signal-bonus");
            SetRichText(OperationHint, hint);
        }
        Siege.Visible = specialized && state.Finalizing && !state.Completed;
        SiegeHint.Visible = Siege.Visible && !state.SiegeUsed;
        SetReason(SiegeReason, !SiegeHint.Visible ? null
            : !state.SiegeUnlocked ? Loc.GetString("malf-ai-ui-siege-locked")
            : _selectedApc == null ? Loc.GetString("malf-ai-ui-reason-key-no-sector")
            : GetAbilityReason(true, 0, state.Cpu, MalfAiState.SiegeCost));
        if (Siege.Visible)
        {
            Siege.Disabled = state.SiegeUsed || SiegeReason.Visible;
            Siege.Text = state.SiegeUsed
                ? Loc.GetString("malf-ai-siege-used")
                : Loc.GetString("malf-ai-siege", ("cost", MalfAiState.SiegeCost));
            SetRichText(SiegeHint, state.SiegeUsed ? string.Empty :
                Loc.GetString("malf-ai-siege-hint", ("seconds", MalfAiState.SiegeSeconds)));
        }
        SetRichText(SelectionHint, state.Route == MalfAiRoute.Extraction
            ? Loc.GetString("malf-ai-route-ui-selection-extraction", ("count", state.FinaleCount),
                ("required", state.Required), ("max", state.FinaleLimit))
            : state.Route == MalfAiRoute.Undecided && hasSources
                ? Loc.GetString("malf-ai-route-ui-selection-undecided", ("count", state.FinaleCount),
                    ("required", state.Required), ("max", state.FinaleLimit))
                : Loc.GetString("malf-ai-finale-selection", ("count", state.FinaleCount),
                    ("required", state.Required), ("max", state.FinaleLimit)));

        if (!specialized || state.Completed || state.Finalizing || state.Route == MalfAiRoute.Takeover)
        {
            RouteHint.Visible = false;
            SetRichText(RouteHint, string.Empty);
            return;
        }

        RouteHint.Visible = true;
        if (state.Route == MalfAiRoute.Undecided && !hasSources)
        {
            SetRichText(RouteHint, state.Required < RequiredFragments
                ? Loc.GetString("malf-ai-route-ui-reason-quota", ("required", state.Required))
                : Loc.GetString("malf-ai-route-ui-reason-areas"));
            return;
        }

        if (state.RetryRemaining > 0)
        {
            SetRichText(RouteHint, Loc.GetString("malf-ai-route-ui-reason-retry", ("seconds", state.RetryRemaining)));
            return;
        }

        if (state.CanTransmit)
        {
            SetRichText(RouteHint, state.Route == MalfAiRoute.Undecided
                ? Loc.GetString("malf-ai-route-ui-ready-undecided", ("seconds", transmitSeconds))
                : Loc.GetString("malf-ai-route-ui-ready-extraction", ("seconds", transmitSeconds)));
            return;
        }

        if (state.FragmentRemaining > 0 || state.Collecting != null)
        {
            SetRichText(RouteHint, Loc.GetString("malf-ai-route-ui-reason-collecting", ("seconds", state.FragmentRemaining)));
            return;
        }

        if (state.Fragments < RequiredFragments && state.CaptureRemaining > 0)
        {
            SetRichText(RouteHint, Loc.GetString("malf-ai-route-ui-reason-capturing", ("seconds", state.CaptureRemaining)));
            return;
        }

        if (state.Route == MalfAiRoute.Extraction && !hasSources)
        {
            SetRichText(RouteHint, Loc.GetString("malf-ai-route-ui-reason-areas-extraction"));
            return;
        }

        if (state.Fragments < RequiredFragments)
        {
            SetRichText(RouteHint, state.Route == MalfAiRoute.Undecided
                ? Loc.GetString("malf-ai-route-ui-reason-fragments-undecided", ("count", state.Fragments),
                    ("duration", state.FragmentDuration))
                : Loc.GetString("malf-ai-route-ui-reason-fragments-extraction", ("count", state.Fragments),
                    ("duration", state.FragmentDuration)));
            return;
        }

        if (state.FinaleCount < state.Required)
        {
            SetRichText(RouteHint, Loc.GetString("malf-ai-route-ui-reason-keys", ("count", state.FinaleCount),
                ("required", state.Required)));
            return;
        }

        var selectedFragmentSectors = 0;
        for (var i = 0; i < _sectors.Count; i++)
        {
            if (_sectors[i].Fragment && _sectors[i].Selected)
                selectedFragmentSectors++;
        }

        SetRichText(RouteHint, selectedFragmentSectors < RequiredFragments
            ? Loc.GetString("malf-ai-route-ui-reason-fragment-keys", ("count", selectedFragmentSectors))
            : Loc.GetString("malf-ai-route-ui-reason-unavailable"));
    }

    private void RefreshProtocol(MalfAiState state)
    {
        if (!IsValidSpecialization(state.Specialization))
        {
            Protocol.Text = string.Empty;
            SetRichText(ProtocolHint, string.Empty);
            Protocol.Disabled = true;
            SetReason(ProtocolReason, null);
            SetReason(ProtocolRisk, null);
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
        SetReason(ProtocolRisk, state.Protocol ? null : Loc.GetString("malf-ai-ui-protocol-risk"));
        SetReason(ProtocolReason, state.Protocol || state.CanBuyProtocol
            ? null
            : state.Completed
                ? Loc.GetString("malf-ai-ui-reason-protocol-completed")
                : state.Finalizing
                    ? Loc.GetString("malf-ai-ui-reason-protocol-finale")
                    : state.CaptureRemaining > 0
                        ? Loc.GetString("malf-ai-ui-reason-protocol-capturing", ("seconds", state.CaptureRemaining))
                        : protocolLocked
                            ? Loc.GetString("malf-ai-ui-reason-links", ("count", state.Links),
                                ("required", state.ProtocolUnlock))
                            : state.Cpu < state.ProtocolCost
                                ? Loc.GetString("malf-ai-ui-reason-cpu", ("missing", state.ProtocolCost - state.Cpu),
                                    ("cpu", state.Cpu), ("cost", state.ProtocolCost))
                                : state.Specialization == MalfAiSpecialization.Stealth && state.MaskRemaining > 0
                                    ? Loc.GetString("malf-ai-ui-reason-protocol-mask", ("seconds", state.MaskRemaining))
                                    : state.Specialization == MalfAiSpecialization.Control && state.LockdownRemaining > 0
                                        ? Loc.GetString("malf-ai-ui-reason-protocol-lockdown",
                                            ("seconds", state.LockdownRemaining))
                                        : Loc.GetString("malf-ai-ui-reason-protocol-busy"));

        if (state.Protocol)
        {
            SetRichText(ProtocolHint, state.Specialization switch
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
            });
            return;
        }

        var hasUnlock = state.ProtocolUnlock > 0;
        SetRichText(ProtocolHint, state.Specialization switch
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
        });
    }

    private void RefreshAbilityButtons()
    {
        if (Disposed || _state is not { } state)
            return;

        var specialized = IsValidSpecialization(state.Specialization);
        var hasSelection = _selectedApc != null && SectorSelection.SelectedId >= 0 &&
                           SectorSelection.SelectedId < _sectors.Count;
        var sector = hasSelection ? _sectors[SectorSelection.SelectedId] : default;
        RefreshMajorControls(state, specialized && hasSelection);
        var selected = hasSelection && sector.Selected;
        ToggleLink.Text = Loc.GetString(selected ? "malf-ai-finale-remove" : "malf-ai-finale-toggle");
        ToggleLink.Disabled = !specialized || !hasSelection || state.FinaleCount >= state.FinaleLimit && !selected;
        SetReason(ToggleLinkReason, !ToggleLink.Visible || !ToggleLink.Disabled
            ? null
            : !hasSelection
                ? Loc.GetString("malf-ai-ui-reason-key-no-sector")
                : Loc.GetString("malf-ai-ui-reason-key-limit", ("count", state.FinaleCount),
                    ("max", state.FinaleLimit)));
        RefreshCollection(state, specialized, hasSelection, sector);
        SetReason(ActionsUnavailable, specialized && !hasSelection
            ? Loc.GetString("malf-ai-ui-actions-no-sector")
            : null);

        Lights.Text = state.LightsRemaining > 0
            ? Loc.GetString("malf-ai-lights-cooldown", ("seconds", state.LightsRemaining))
            : Loc.GetString("malf-ai-lights", ("cost", state.LightsCost));
        Lights.Disabled = !specialized || !hasSelection || state.LightsRemaining > 0 || state.Cpu < state.LightsCost;
        SetReason(LightsReason, GetAbilityReason(specialized && hasSelection, state.LightsRemaining, state.Cpu,
            state.LightsCost));

        var lockdownLocked = state.LockdownUnlock > 0 && state.Links < state.LockdownUnlock;
        Lockdown.Text = state.LockdownRemaining > 0
            ? Loc.GetString("malf-ai-lockdown-cooldown", ("seconds", state.LockdownRemaining))
            : lockdownLocked
                ? Loc.GetString("malf-ai-lockdown-locked", ("cost", state.LockdownCost),
                    ("count", state.Links), ("required", state.LockdownUnlock))
                : Loc.GetString("malf-ai-lockdown", ("cost", state.LockdownCost));
        Lockdown.Disabled = !specialized || !hasSelection || lockdownLocked || state.LockdownRemaining > 0 ||
                            state.Cpu < state.LockdownCost;
        SetReason(LockdownReason, !specialized || !hasSelection || state.LockdownRemaining > 0
            ? GetAbilityReason(specialized && hasSelection, state.LockdownRemaining, state.Cpu, state.LockdownCost)
            : lockdownLocked
                ? Loc.GetString("malf-ai-ui-reason-links", ("count", state.Links), ("required", state.LockdownUnlock))
                : GetAbilityReason(true, 0, state.Cpu, state.LockdownCost));

        Cameras.Text = state.CamerasRemaining > 0
            ? Loc.GetString("malf-ai-cameras-cooldown", ("seconds", state.CamerasRemaining))
            : Loc.GetString("malf-ai-cameras", ("cost", state.CamerasCost));
        Cameras.Disabled = !specialized || !hasSelection || state.CamerasRemaining > 0 || state.Cpu < state.CamerasCost;
        SetReason(CamerasReason, GetAbilityReason(specialized && hasSelection, state.CamerasRemaining, state.Cpu,
            state.CamerasCost));

        Decoy.Text = state.DecoyRemaining > 0
            ? Loc.GetString("malf-ai-decoy-cooldown", ("seconds", state.DecoyRemaining))
            : Loc.GetString("malf-ai-decoy", ("cost", state.DecoyCost));
        Decoy.Disabled = !specialized || !hasSelection || state.DecoyRemaining > 0 || state.Cpu < state.DecoyCost;
        SetReason(DecoyReason, GetAbilityReason(specialized && hasSelection, state.DecoyRemaining, state.Cpu,
            state.DecoyCost));

        Mask.Text = state.MaskRemaining > 0
            ? Loc.GetString("malf-ai-mask-cooldown", ("seconds", state.MaskRemaining))
            : Loc.GetString("malf-ai-mask", ("cost", state.MaskCost));
        Mask.Disabled = !specialized || !hasSelection || state.MaskRemaining > 0 || state.Cpu < state.MaskCost ||
                        sector.Masked || state.Finalizing && selected;
        SetReason(MaskReason, !specialized || !hasSelection || state.MaskRemaining > 0
            ? GetAbilityReason(specialized && hasSelection, state.MaskRemaining, state.Cpu, state.MaskCost)
            : sector.Masked
                ? Loc.GetString("malf-ai-ui-reason-mask-active")
                : state.Finalizing && selected
                    ? Loc.GetString("malf-ai-ui-reason-mask-finale")
                    : GetAbilityReason(true, 0, state.Cpu, state.MaskCost));

        var spoofMissingBeacon = hasSelection && string.IsNullOrWhiteSpace(sector.Beacon);
        Spoof.Text = state.SpoofRemaining > 0
            ? Loc.GetString("malf-ai-spoof-cooldown", ("seconds", state.SpoofRemaining))
            : Loc.GetString("malf-ai-spoof", ("cost", state.SpoofCost));
        Spoof.Disabled = !specialized || !hasSelection || state.SpoofRemaining > 0 || spoofMissingBeacon ||
                         state.Cpu < state.SpoofCost;
        SetReason(SpoofReason, !specialized || !hasSelection || state.SpoofRemaining > 0
            ? GetAbilityReason(specialized && hasSelection, state.SpoofRemaining, state.Cpu, state.SpoofCost)
            : spoofMissingBeacon
                ? Loc.GetString("malf-ai-ui-reason-spoof-no-beacon")
                : GetAbilityReason(true, 0, state.Cpu, state.SpoofCost));

        Scout.Text = state.ScoutRemaining > 0
            ? Loc.GetString("malf-ai-scout-cooldown", ("seconds", state.ScoutRemaining))
            : Loc.GetString("malf-ai-scout", ("cost", state.ScoutCost));
        Scout.Disabled = !specialized || !hasSelection || state.ScoutRemaining > 0 || state.Cpu < state.ScoutCost;
        SetReason(ScoutReason, GetAbilityReason(specialized && hasSelection, state.ScoutRemaining, state.Cpu,
            state.ScoutCost));

        Sensor.Text = state.SensorRemaining > 0
            ? Loc.GetString("malf-ai-sensor-cooldown", ("seconds", state.SensorRemaining))
            : Loc.GetString("malf-ai-sensor", ("cost", state.SensorCost));
        Sensor.Disabled = !specialized || !hasSelection || state.SensorRemaining > 0 || state.Cpu < state.SensorCost;
        SetReason(SensorReason, GetAbilityReason(specialized && hasSelection, state.SensorRemaining, state.Cpu,
            state.SensorCost));

        Overload.Text = state.OverloadRemaining > 0
            ? Loc.GetString("malf-ai-overload-cooldown", ("seconds", state.OverloadRemaining))
            : Loc.GetString("malf-ai-overload", ("cost", state.OverloadCost));
        Overload.Disabled = !specialized || !hasSelection || state.OverloadRemaining > 0 || state.Cpu < state.OverloadCost;
        SetReason(OverloadReason, GetAbilityReason(specialized && hasSelection, state.OverloadRemaining, state.Cpu,
            state.OverloadCost));

        var hasBorg = state.BorgPending || state.BorgLinked;
        SetRichText(BorgStatus, state.BorgLinked
            ? Loc.GetString("malf-ai-borg-status-linked")
            : state.BorgPending
                ? Loc.GetString("malf-ai-borg-status-pending")
                : state.BorgHackStage > 0 ? Loc.GetString("malf-ai-major-borg-conflict")
                : state.Completed
                    ? Loc.GetString("malf-ai-ui-reason-protocol-completed")
                    : state.BorgRemaining > 0
                        ? Loc.GetString("malf-ai-borg-status-cooldown", ("seconds", state.BorgRemaining))
                        : Loc.GetString("malf-ai-borg-status-idle"));
        BorgInvite.Text = state.BorgLinked
            ? Loc.GetString("malf-ai-borg-invite-linked")
            : state.BorgPending
                ? Loc.GetString("malf-ai-borg-invite-pending")
                : !state.Completed && state.BorgRemaining > 0
                    ? Loc.GetString("malf-ai-borg-invite-cooldown", ("seconds", state.BorgRemaining))
                    : Loc.GetString("malf-ai-borg-invite");
        BorgInvite.Disabled = !specialized || state.Completed || !hasSelection || hasBorg ||
                              state.BorgHackStage > 0 || state.BorgRemaining > 0;
        BorgCancel.Visible = specialized && hasBorg;
        BorgCancel.Text = Loc.GetString(state.BorgLinked ? "malf-ai-borg-break" : "malf-ai-borg-cancel");
        BorgCancel.Disabled = !specialized || !hasBorg;
    }

    private void RefreshCollection(MalfAiState state, bool specialized, bool hasSelection, MalfAiSector sector)
    {
        var visible = specialized && !state.Completed && !state.Finalizing && state.Route != MalfAiRoute.Takeover;
        CollectFragmentButton.Visible = CollectHint.Visible = visible;
        if (!visible)
            return;

        if (state.Collecting is { } collectingApc)
        {
            var isThis = hasSelection && collectingApc == sector.Apc;
            CollectFragmentButton.Text = Loc.GetString(
                isThis ? "malf-ai-route-ui-collect-cancel" : "malf-ai-route-ui-collect-cancel-other",
                ("seconds", state.FragmentRemaining));
            CollectFragmentButton.Disabled = false;
            SetRichText(CollectHint, isThis
                ? Loc.GetString("malf-ai-route-ui-collect-hint-active-this", ("seconds", state.FragmentRemaining),
                    ("count", state.Fragments))
                : Loc.GetString("malf-ai-route-ui-collect-hint-active-other",
                    ("sector", GetSectorDisplayName(collectingApc)),
                    ("seconds", state.FragmentRemaining), ("count", state.Fragments)));
            return;
        }

        if (state.FragmentRemaining > 0)
        {
            CollectFragmentButton.Text = Loc.GetString("malf-ai-route-ui-collect-running",
                ("seconds", state.FragmentRemaining));
            CollectFragmentButton.Disabled = true;
            SetRichText(CollectHint, Loc.GetString("malf-ai-route-ui-collect-hint-running",
                ("seconds", state.FragmentRemaining), ("count", state.Fragments)));
            return;
        }

        CollectFragmentButton.Text = hasSelection && sector.Fragment
            ? Loc.GetString("malf-ai-route-ui-collect-done")
            : state.Fragments >= RequiredFragments
                ? Loc.GetString("malf-ai-route-ui-collect-full")
                : Loc.GetString("malf-ai-route-ui-collect-button", ("seconds", state.FragmentDuration),
                    ("count", state.Fragments));
        CollectFragmentButton.Disabled = !hasSelection || !state.CanExtract || !sector.CanCollect ||
                                         sector.Fragment || state.Fragments >= RequiredFragments ||
                                         state.CaptureRemaining > 0;

        if (!state.CanExtract && state.Fragments < RequiredFragments && !state.CanTransmit)
        {
            SetRichText(CollectHint, state.Required < RequiredFragments
                ? Loc.GetString("malf-ai-route-ui-reason-quota", ("required", state.Required))
                : Loc.GetString("malf-ai-route-ui-reason-areas"));
            return;
        }

        if (!hasSelection)
        {
            SetRichText(CollectHint, Loc.GetString("malf-ai-route-ui-collect-reason-no-sector"));
            return;
        }

        if (sector.Fragment)
        {
            SetRichText(CollectHint, Loc.GetString(sector.Selected
                ? "malf-ai-route-ui-collect-hint-collected-key"
                : "malf-ai-route-ui-collect-hint-collected-not-key"));
            return;
        }

        if (state.Fragments >= RequiredFragments)
        {
            SetRichText(CollectHint, Loc.GetString("malf-ai-route-ui-collect-hint-full"));
            return;
        }

        if (state.CaptureRemaining > 0)
        {
            SetRichText(CollectHint, Loc.GetString("malf-ai-route-ui-collect-reason-capturing",
                ("seconds", state.CaptureRemaining)));
            return;
        }

        if (!sector.CanCollect)
        {
            if (string.IsNullOrEmpty(sector.Beacon))
            {
                SetRichText(CollectHint, Loc.GetString("malf-ai-route-ui-collect-reason-no-beacon"));
                return;
            }

            if (HasFragmentInBeacon(sector.Apc, sector.Beacon))
            {
                SetRichText(CollectHint, Loc.GetString("malf-ai-route-ui-collect-reason-duplicate-area",
                    ("area", sector.Beacon)));
                return;
            }

            SetRichText(CollectHint, Loc.GetString("malf-ai-route-ui-collect-reason-sector-unavailable"));
            return;
        }

        SetRichText(CollectHint, Loc.GetString("malf-ai-route-ui-collect-hint-ready",
            ("duration", state.FragmentDuration), ("count", state.Fragments)));
    }

    // Replacing the message rebuilds the rich text entry even when only an unrelated countdown changed.
    // Use plain text so dynamic sector or beacon names cannot be parsed as markup.
    private void SetRichText(RichTextLabel label, string text)
    {
        if (_richText.TryGetValue(label, out var previous) && previous == text)
            return;

        _richText[label] = text;
        label.SetMessage(text);
    }

    private void SetReason(RichTextLabel label, string? text)
    {
        var visible = !string.IsNullOrEmpty(text);
        label.Visible = visible;
        SetRichText(label, text ?? string.Empty);
    }

    private static string? GetAbilityReason(bool canCheck, int remaining, int cpu, int cost)
    {
        if (!canCheck)
            return null;

        if (remaining > 0)
            return Loc.GetString("malf-ai-ui-cooldown-cost", ("cost", cost));

        return cpu < cost
            ? Loc.GetString("malf-ai-ui-reason-cpu", ("missing", cost - cpu), ("cpu", cpu), ("cost", cost))
            : null;
    }

    private bool HasFragmentInBeacon(NetEntity currentApc, string beacon)
    {
        for (var i = 0; i < _sectors.Count; i++)
        {
            var other = _sectors[i];
            if (other.Apc != currentApc && other.Fragment &&
                string.Equals(other.Beacon, beacon, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
