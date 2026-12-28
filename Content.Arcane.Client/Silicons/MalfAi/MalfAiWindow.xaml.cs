using System.Globalization;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Localizations;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;

namespace Content.Arcane.Client.Silicons.MalfAi;

[GenerateTypedNameReferences]
public sealed partial class MalfAiWindow : FancyWindow
{
    private const int RequiredFragments = 3;
    private const int MaxSectorOptionLength = 46;
    private const int MinBeaconPreviewLength = 6;
    private const int MaxLostHistory = 3;

    private static readonly Color AccentColor = Color.FromHex("#9befff");
    private static readonly Color AlertColor = Color.FromHex("#ffbc82");
    private static readonly Color CpuBarBackgroundColor = Color.FromHex("#14191f");
    private static readonly Color CpuBarBorderColor = Color.FromHex("#3d5360");
    private static readonly Color CpuBarFillColor = Color.FromHex("#53c9e8");
    private static readonly Color CpuBarFullColor = Color.FromHex("#ff9e5e");

    private enum SectorFilterMode : byte
    {
        All,
        Key,
        Alert,
    }

    private enum SpendTargetKind : byte
    {
        None,
        Target,
        Source,
    }

    private readonly record struct LostSectorEntry(
        NetEntity Apc,
        string Beacon,
        bool WasKey,
        bool WasFragment,
        bool WasOccupationAnchor);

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
    public event Action? JumpToCore;
    public event Action? OpenCrewMap;

    private readonly StyleBoxFlat _cpuBarBg;
    private readonly StyleBoxFlat _cpuBarNormalFg;
    private readonly StyleBoxFlat _cpuBarFullFg;
    private MalfAiState? _state;
    private readonly List<MalfAiSector> _sectors = new();
    private readonly List<string> _sectorOptionNames = new();
    private readonly List<string> _sectorFullNames = new();
    private readonly List<int> _visibleSectorIndices = new();
    private readonly List<string> _visibleSectorFullNames = new();
    private readonly List<LostSectorEntry> _lostSectors = new();
    private readonly Dictionary<RichTextLabel, string> _richText = new();
    private NetEntity? _selectedApc;
    private NetEntity? _preferredApc;
    private NetEntity? _collectingApc;
    private NetEntity? _occupationAnchor;
    private bool _finalizingForSectors;
    private bool _showingEmptyPlaceholder;
    private bool _showingNoFilterMatch;
    private bool _showingSelectPlaceholder;
    private bool _awaitingExplicitSectorSelection;
    private bool _hasObservedSectors;
    private bool _lostOverflow;
    private SectorFilterMode _sectorFilter = SectorFilterMode.All;
    private SectorFilterMode _renderedFilter = SectorFilterMode.All;
    private string _sectorSearch = string.Empty;
    private string _renderedSearch = string.Empty;
    private bool _hasNavJumpCore;
    private bool _canNavJumpCore;
    private bool _hasNavCrewMap;
    private bool _canNavCrewMap;
    private MalfAiSpecialization _pendingSpecialization;
    private bool _confirmSubmitted;
    private MalfAiRoute _pendingRoute;
    private NetEntity[] _pendingTargets = [];

    public MalfAiWindow()
    {
        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);
        HelpGuidebookIds = new() { new("ArcaneMalfAi") };
        _cpuBarBg = new StyleBoxFlat(CpuBarBackgroundColor)
        {
            BorderColor = CpuBarBorderColor,
            BorderThickness = new Thickness(1),
        };
        _cpuBarBg.SetContentMarginOverride(StyleBox.Margin.Vertical, 3);
        _cpuBarNormalFg = new StyleBoxFlat(CpuBarFillColor);
        _cpuBarNormalFg.SetContentMarginOverride(StyleBox.Margin.Vertical, 3);
        _cpuBarFullFg = new StyleBoxFlat(CpuBarFullColor);
        _cpuBarFullFg.SetContentMarginOverride(StyleBox.Margin.Vertical, 3);
        CpuProgress.BackgroundStyleBoxOverride = _cpuBarBg;
        CpuProgress.ForegroundStyleBoxOverride = _cpuBarNormalFg;
        ConfirmSpecialization.AddStyleClass(StyleClass.Positive);
        ConfirmLaunch.AddStyleClass(StyleClass.Negative);
        BorgCancel.AddStyleClass(StyleClass.Negative);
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
            if (IsSpecialized() && HasActiveSectorSelection() && _selectedApc is { } apc)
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

            if (HasActiveSectorSelection() && _selectedApc is { } apc &&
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
        Siege.OnPressed += _ =>
        {
            if (IsSpecialized() && TryGetSiegeAnchor(out var apc))
                UseAbility?.Invoke(MalfAiModule.Siege, apc);
        };
        BorgInvite.OnPressed += _ =>
        {
            if (!BorgInvite.Disabled && IsSpecialized() && HasActiveSectorSelection() &&
                _state is { Completed: false, BorgPending: false, BorgLinked: false, BorgRemaining: <= 0 } &&
                _selectedApc is { } apc)
                InviteBorg?.Invoke(apc);
        };
        BorgCancel.OnPressed += _ =>
        {
            if (IsSpecialized() && _state is { } state && (state.BorgPending || state.BorgLinked))
                CancelBorg?.Invoke();
        };
        NavJumpCore.OnPressed += _ =>
        {
            if (!NavJumpCore.Disabled && IsSpecialized())
                JumpToCore?.Invoke();
        };
        NavCrewMap.OnPressed += _ =>
        {
            if (!NavCrewMap.Disabled && IsSpecialized())
                OpenCrewMap?.Invoke();
        };
        SectorFilterAll.OnPressed += _ => SetSectorFilter(SectorFilterMode.All);
        SectorFilterKey.OnPressed += _ => SetSectorFilter(SectorFilterMode.Key);
        SectorFilterAlert.OnPressed += _ => SetSectorFilter(SectorFilterMode.Alert);
        SectorSearch.OnTextChanged += OnSectorSearchChanged;
        SectorNextAlert.OnPressed += _ => SelectNextPrioritySector();
        ClearSectorAlert.OnPressed += _ =>
        {
            _lostSectors.Clear();
            _lostOverflow = false;
            RefreshSectorAlert();
        };
        ConfigureSelectionLabel(SectorSelection);
        ConfigureSelectionLabel(MajorOperation);
        ConfigureSelectionLabel(MajorDevice);
        SectorSelection.OnItemSelected += OnSectorSelected;
        InitializeMajorControls();
    }

    internal bool RequiresSelection => _awaitingExplicitSectorSelection;

    public void SetPreferredApc(NetEntity? apc, bool requiresSelection = false)
    {
        _preferredApc = apc;
        _awaitingExplicitSectorSelection = requiresSelection;
    }

    public void SetNavigationAvailability(bool hasCore, bool canCore, bool hasCrewMap, bool canCrewMap)
    {
        if (Disposed)
            return;

        _hasNavJumpCore = hasCore;
        _canNavJumpCore = canCore;
        _hasNavCrewMap = hasCrewMap;
        _canNavCrewMap = canCrewMap;
        RefreshNavigationButtons();
    }

    private bool HasActiveSectorSelection() =>
        !_showingNoFilterMatch && !_showingSelectPlaceholder && !_awaitingExplicitSectorSelection &&
        _selectedApc != null &&
        SectorSelection.SelectedId >= 0 && SectorSelection.SelectedId < _sectors.Count &&
        _sectors[SectorSelection.SelectedId].Apc == _selectedApc;

    private string GetNoSelectionReason() =>
        _showingNoFilterMatch ? Loc.GetString("malf-ai-ui-filter-no-match")
        : _awaitingExplicitSectorSelection && _sectors.Count > 0 ? Loc.GetString("malf-ai-ui-select-sector-reason")
        : Loc.GetString("malf-ai-ui-actions-no-sector");

    private bool TryGetSiegeAnchor(out NetEntity apc)
    {
        if (HasActiveSectorSelection() && _selectedApc is { } selected)
        {
            apc = selected;
            return true;
        }

        for (var i = 0; i < _sectors.Count; i++)
        {
            if (!_sectors[i].Selected)
                continue;
            apc = _sectors[i].Apc;
            return true;
        }

        if (_sectors.Count > 0)
        {
            apc = _sectors[0].Apc;
            return true;
        }

        apc = default;
        return false;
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

        ClearLaunch();
        _awaitingExplicitSectorSelection = false;
        _selectedApc = _sectors[args.Id].Apc;
        if (_showingSelectPlaceholder && _state is { } state)
        {
            SyncSectors(state, fromServerUpdate: false, forceRebuild: true);
        }
        else
        {
            SectorSelection.SelectId(args.Id);
            RefreshSelectedSectorDetails();
            SelectedApcChanged?.Invoke(IsSpecialized() ? _selectedApc : null);
        }

        RefreshSectorFlags();
        if (_state is { } currentState)
            RefreshRoute(currentState, IsSpecialized());
        RefreshAbilityButtons();
    }

    private void SetSectorFilter(SectorFilterMode mode)
    {
        if (Disposed || _state == null || !IsSpecialized())
            return;

        _sectorFilter = mode;
        ApplySectorViewChange();
    }

    private void OnSectorSearchChanged(LineEdit.LineEditEventArgs args)
    {
        if (Disposed)
            return;

        _sectorSearch = args.Text;
        ApplySectorViewChange();
    }

    private void ApplySectorViewChange()
    {
        if (Disposed || _state is not { } state || !IsSpecialized())
            return;

        SyncSectors(state, fromServerUpdate: false, forceRebuild: true);
        RefreshSectorTools(state, true);
        RefreshSectorFlags();
        RefreshRoute(state, true);
        RefreshAbilityButtons();
    }

    private void SelectNextPrioritySector()
    {
        if (Disposed || _state is not { } state || !IsSpecialized() || _sectors.Count == 0)
            return;

        var candidates = new List<(int Index, int Rank)>();
        for (var i = 0; i < _sectors.Count; i++)
        {
            var rank = GetSectorAttentionRank(state, _sectors[i]);
            if (rank < int.MaxValue)
                candidates.Add((i, rank));
        }

        if (candidates.Count > 0)
        {
            candidates.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.Index.CompareTo(b.Index));
        }
        else
        {
            for (var i = 0; i < _sectors.Count; i++)
            {
                if (_sectors[i].Selected)
                    candidates.Add((i, 0));
            }

            if (candidates.Count == 0)
            {
                for (var i = 0; i < _sectors.Count; i++)
                    candidates.Add((i, 0));
            }
        }

        if (candidates.Count == 0)
            return;

        var currentPos = -1;
        for (var i = 0; i < candidates.Count; i++)
        {
            if (_sectors[candidates[i].Index].Apc != _selectedApc)
                continue;
            currentPos = i;
            break;
        }

        var nextIndex = currentPos >= 0
            ? candidates[(currentPos + 1) % candidates.Count].Index
            : candidates[0].Index;

        ClearLaunch();
        _awaitingExplicitSectorSelection = false;
        _selectedApc = _sectors[nextIndex].Apc;
        if (!_visibleSectorIndices.Contains(nextIndex) || _showingSelectPlaceholder)
        {
            if (!_visibleSectorIndices.Contains(nextIndex))
            {
                _sectorFilter = SectorFilterMode.All;
                _sectorSearch = string.Empty;
                SectorSearch.SetText(string.Empty);
            }

            SyncSectors(state, fromServerUpdate: false, forceRebuild: true);
        }
        else
        {
            SectorSelection.SelectId(nextIndex);
            RefreshSelectedSectorDetails();
            SelectedApcChanged?.Invoke(_selectedApc);
        }

        RefreshSectorTools(state, true);
        RefreshSectorFlags();
        RefreshRoute(state, true);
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
        if (IsSpecialized() && HasActiveSectorSelection() && _selectedApc is { } apc)
            UseAbility?.Invoke(module, apc);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _localization.CultureChanged += OnCultureChanged;
        _richText.Clear();
        RefreshStaticText();
        ResetSectorCache();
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
        ResetSectorCache();
        Refresh();
    }

    private void ResetSectorCache()
    {
        _showingEmptyPlaceholder = false;
        _showingNoFilterMatch = false;
        _showingSelectPlaceholder = false;
        _collectingApc = null;
        _occupationAnchor = null;
        _finalizingForSectors = false;
        _sectors.Clear();
        _sectorOptionNames.Clear();
        _sectorFullNames.Clear();
        _visibleSectorIndices.Clear();
        _visibleSectorFullNames.Clear();
    }

    public void UpdateState(MalfAiState state)
    {
        if (Disposed)
            return;

        if (_pendingRoute != MalfAiRoute.Undecided &&
            (!SectorsEqual(_sectors, state.Sectors) || _collectingApc != state.Collecting))
            ClearLaunch();

        TrackLostSectors(state);
        _state = state;
        _confirmSubmitted = false;
        if (IsValidSpecialization(state.Specialization))
        {
            _pendingSpecialization = MalfAiSpecialization.None;
        }
        else
        {
            _preferredApc = null;
            _awaitingExplicitSectorSelection = false;
            _sectorFilter = SectorFilterMode.All;
            _sectorSearch = string.Empty;
            SectorSearch.SetText(string.Empty);
            SelectedApcChanged?.Invoke(null);
        }

        Refresh(fromServerUpdate: true);
    }

    private void TrackLostSectors(MalfAiState state)
    {
        var specialized = IsValidSpecialization(state.Specialization);
        if (!specialized || state.Completed || !state.Monitor)
        {
            _hasObservedSectors = false;
            _lostSectors.Clear();
            _lostOverflow = false;
            return;
        }

        if (_hasObservedSectors && _state is { } previous &&
            IsValidSpecialization(previous.Specialization) && !previous.Completed && previous.Monitor)
        {
            var prevAnchor = previous.OccupationStage > 0 ? previous.OccupationAnchor : null;
            for (var i = 0; i < _sectors.Count; i++)
            {
                var oldSector = _sectors[i];
                if (ContainsApc(state.Sectors, oldSector.Apc))
                    continue;

                RemoveLostSector(oldSector.Apc);
                _lostSectors.Insert(0, new LostSectorEntry(
                    oldSector.Apc,
                    oldSector.Beacon,
                    oldSector.Selected,
                    oldSector.Fragment,
                    prevAnchor == oldSector.Apc));
                if (_lostSectors.Count > MaxLostHistory)
                {
                    _lostSectors.RemoveAt(_lostSectors.Count - 1);
                    _lostOverflow = true;
                }
            }

            for (var i = 0; i < state.Sectors.Count; i++)
                RemoveLostSector(state.Sectors[i].Apc);
            if (_lostSectors.Count == 0)
                _lostOverflow = false;
        }

        _hasObservedSectors = true;
    }

    private void RemoveLostSector(NetEntity apc)
    {
        for (var i = _lostSectors.Count - 1; i >= 0; i--)
        {
            if (_lostSectors[i].Apc == apc)
                _lostSectors.RemoveAt(i);
        }
    }

    private static bool ContainsApc(List<MalfAiSector> sectors, NetEntity apc)
    {
        for (var i = 0; i < sectors.Count; i++)
        {
            if (sectors[i].Apc == apc)
                return true;
        }

        return false;
    }

    private static int GetSectorAttentionRank(MalfAiState state, MalfAiSector sector)
    {
        if (state.OccupationStage > 0 && state.OccupationAnchor == sector.Apc)
            return 0;
        if (state.Finalizing && sector.Selected)
            return 1;
        if (sector.Fragment && !sector.Selected && state.Route != MalfAiRoute.Takeover)
            return 2;
        if (state.Collecting == sector.Apc)
            return 3;
        if (sector.Masked)
            return 4;
        if (string.IsNullOrEmpty(sector.Beacon))
            return 5;
        return int.MaxValue;
    }

    private static bool IsAttentionSector(MalfAiState state, MalfAiSector sector) =>
        GetSectorAttentionRank(state, sector) < int.MaxValue;

    private bool MatchesSectorFilter(MalfAiState state, MalfAiSector sector, string fullName, string query)
    {
        var matchesMode = _sectorFilter switch
        {
            SectorFilterMode.Key => sector.Selected,
            SectorFilterMode.Alert => IsAttentionSector(state, sector),
            _ => true,
        };
        if (!matchesMode)
            return false;

        if (query.Length == 0)
            return true;

        if (query.StartsWith('#') || query.StartsWith('№'))
        {
            var idQuery = query.TrimStart('#', '№').Trim();
            return idQuery.Length == 0 ||
                   string.Equals(sector.Apc.ToString(), idQuery, StringComparison.OrdinalIgnoreCase);
        }

        return fullName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               sector.Beacon.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               sector.Apc.ToString().Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SyncSectors(MalfAiState state, bool fromServerUpdate, bool forceRebuild = false)
    {
        var sectors = state.Sectors;
        var collecting = state.Collecting;
        var occupationAnchor = state.OccupationStage > 0 ? state.OccupationAnchor : null;
        var specialized = IsSpecialized();
        var desiredApc = _selectedApc ?? _preferredApc;
        if (sectors.Count == 0)
        {
            _preferredApc = null;
            _awaitingExplicitSectorSelection = specialized && (_awaitingExplicitSectorSelection || desiredApc != null);
            if (!_showingEmptyPlaceholder || _showingNoFilterMatch || _showingSelectPlaceholder ||
                _sectors.Count > 0 || SectorSelection.ItemCount == 0)
            {
                ResetSectorCache();
                SectorSelection.Clear();
                SectorSelection.AddItem(Loc.GetString("malf-ai-no-sectors"), 0);
                ConfigureOptionButtons(SectorSelection, _visibleSectorFullNames);
                SectorSelection.SelectId(0);
                SectorSelection.Disabled = true;
                _showingEmptyPlaceholder = true;
            }

            _selectedApc = null;
            RefreshSelectedSectorDetails();
            SelectedApcChanged?.Invoke(null);
            return;
        }

        if (!forceRebuild && !_showingEmptyPlaceholder && _collectingApc == collecting &&
            _occupationAnchor == occupationAnchor && _finalizingForSectors == state.Finalizing &&
            _renderedFilter == _sectorFilter && _renderedSearch == _sectorSearch &&
            _preferredApc == null && (_showingNoFilterMatch || _showingSelectPlaceholder == _awaitingExplicitSectorSelection) &&
            SectorsEqual(_sectors, sectors))
        {
            return;
        }

        _preferredApc = null;
        _showingEmptyPlaceholder = false;
        _collectingApc = collecting;
        _occupationAnchor = occupationAnchor;
        _finalizingForSectors = state.Finalizing;
        _renderedFilter = _sectorFilter;
        _renderedSearch = _sectorSearch;
        _sectors.Clear();
        _sectors.AddRange(sectors);
        _sectorOptionNames.Clear();
        _sectorFullNames.Clear();
        _visibleSectorIndices.Clear();
        _visibleSectorFullNames.Clear();

        var query = _sectorSearch.Trim();
        for (var i = 0; i < _sectors.Count; i++)
        {
            var sector = _sectors[i];
            var optionText = FormatSectorOption(sector, collecting, occupationAnchor, out var fullName);
            _sectorOptionNames.Add(optionText);
            _sectorFullNames.Add(fullName);
            if (!MatchesSectorFilter(state, sector, fullName, query))
                continue;

            _visibleSectorIndices.Add(i);
            _visibleSectorFullNames.Add(fullName);
        }

        if (desiredApc is { } currentSelected && !ContainsApc(_sectors, currentSelected))
        {
            _selectedApc = null;
            _awaitingExplicitSectorSelection = specialized;
            SelectedApcChanged?.Invoke(null);
        }

        SectorSelection.Clear();
        if (_visibleSectorIndices.Count == 0)
        {
            if (specialized && desiredApc != null)
                _awaitingExplicitSectorSelection = true;
            _showingNoFilterMatch = true;
            _showingSelectPlaceholder = false;
            SectorSelection.AddItem(Loc.GetString("malf-ai-ui-filter-no-match"), -1);
            ConfigureOptionButtons(SectorSelection, _visibleSectorFullNames);
            SectorSelection.SelectId(-1);
            SectorSelection.Disabled = true;
            RefreshSelectedSectorDetails();
            return;
        }

        _showingNoFilterMatch = false;
        var matchedId = -1;
        if (desiredApc != null)
        {
            for (var k = 0; k < _visibleSectorIndices.Count; k++)
            {
                var index = _visibleSectorIndices[k];
                if (_sectors[index].Apc != desiredApc)
                    continue;
                matchedId = index;
                break;
            }
        }

        if (matchedId >= 0)
        {
            _awaitingExplicitSectorSelection = false;
            _showingSelectPlaceholder = false;
            for (var k = 0; k < _visibleSectorIndices.Count; k++)
            {
                var index = _visibleSectorIndices[k];
                SectorSelection.AddItem(_sectorOptionNames[index], index);
            }

            ConfigureOptionButtons(SectorSelection, _visibleSectorFullNames);
            _selectedApc = _sectors[matchedId].Apc;
            SectorSelection.SelectId(matchedId);
            SectorSelection.Disabled = !specialized;
            RefreshSelectedSectorDetails();
            SelectedApcChanged?.Invoke(specialized ? _selectedApc : null);
            return;
        }

        var requireExplicit = specialized &&
                              (_awaitingExplicitSectorSelection || (fromServerUpdate && desiredApc != null));
        if (requireExplicit)
        {
            _awaitingExplicitSectorSelection = true;
            _showingSelectPlaceholder = true;
            SectorSelection.AddItem(Loc.GetString("malf-ai-ui-select-sector"), -1);
            SectorSelection.SetItemDisabled(0, true);
            var tooltips = new List<string?>(_visibleSectorFullNames.Count + 1) { null };
            for (var k = 0; k < _visibleSectorIndices.Count; k++)
            {
                var index = _visibleSectorIndices[k];
                SectorSelection.AddItem(_sectorOptionNames[index], index);
                tooltips.Add(_visibleSectorFullNames[k]);
            }

            ConfigureOptionButtons(SectorSelection, tooltips);
            SectorSelection.SelectId(-1);
            SectorSelection.Disabled = !specialized;
            RefreshSelectedSectorDetails();
            return;
        }

        _showingSelectPlaceholder = false;
        var selectedId = _visibleSectorIndices[0];
        for (var k = 0; k < _visibleSectorIndices.Count; k++)
        {
            var index = _visibleSectorIndices[k];
            SectorSelection.AddItem(_sectorOptionNames[index], index);
        }

        ConfigureOptionButtons(SectorSelection, _visibleSectorFullNames);
        _selectedApc = _sectors[selectedId].Apc;
        SectorSelection.SelectId(selectedId);
        SectorSelection.Disabled = !specialized;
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

    private static void ConfigureOptionButtons(OptionButton selection, IReadOnlyList<string?>? fullNames = null)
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

    private static string FormatSectorName(MalfAiSector sector, string beacon, NetEntity? collecting,
        NetEntity? occupationAnchor)
    {
        var name = (sector with { Beacon = beacon }).DisplayName();
        if (sector.Masked)
            name = Loc.GetString("malf-ai-sector-masked", ("name", name));
        if (collecting == sector.Apc)
            name = Loc.GetString("malf-ai-route-ui-sector-collecting", ("name", name));
        else if (sector.Fragment)
            name = Loc.GetString("malf-ai-route-ui-sector-fragment", ("name", name));
        if (occupationAnchor == sector.Apc)
            name = Loc.GetString("malf-ai-sector-occupation", ("name", name));
        return sector.Selected ? Loc.GetString("malf-ai-finale-key", ("name", name)) : name;
    }

    private static string FormatSectorOption(MalfAiSector sector, NetEntity? collecting, NetEntity? occupationAnchor,
        out string fullName)
    {
        fullName = FormatSectorName(sector, sector.Beacon, collecting, occupationAnchor);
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

        return FormatSectorName(sector, $"{preview}…", collecting, occupationAnchor);
    }

    private static string TruncatePreview(string text, int maxLength)
    {
        if (text.Length <= maxLength || maxLength <= 1)
            return text;

        var cut = maxLength - 1;
        if (cut > 0 && cut < text.Length && char.IsLowSurrogate(text[cut]))
            cut--;

        var preview = text[..cut].TrimEnd();
        if (preview.Length == 0)
            preview = text[..1];

        return $"{preview}…";
    }

    private void RefreshSelectedSectorDetails()
    {
        if (!HasActiveSectorSelection() || SectorSelection.SelectedId >= _sectorFullNames.Count)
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

    private void RefreshNavigationButtons()
    {
        var specialized = IsSpecialized();
        NavJumpCore.Visible = specialized && _hasNavJumpCore;
        NavJumpCore.Disabled = !_canNavJumpCore;
        NavCrewMap.Visible = specialized && _hasNavCrewMap;
        NavCrewMap.Disabled = !_canNavCrewMap;
    }

    private void RefreshSectorTools(MalfAiState state, bool specialized)
    {
        var showTools = specialized &&
                        (_sectors.Count > 1 || _sectorFilter != SectorFilterMode.All || _sectorSearch.Length > 0);
        SectorTools.Visible = showTools;
        if (!showTools)
            return;

        var keyCount = 0;
        var alertCount = 0;
        for (var i = 0; i < _sectors.Count; i++)
        {
            var sector = _sectors[i];
            if (sector.Selected)
                keyCount++;
            if (IsAttentionSector(state, sector))
                alertCount++;
        }

        SectorFilterAll.Text = Loc.GetString("malf-ai-ui-filter-all", ("count", _sectors.Count));
        SectorFilterKey.Text = Loc.GetString("malf-ai-ui-filter-key", ("count", keyCount));
        SectorFilterAlert.Text = Loc.GetString("malf-ai-ui-filter-alert", ("count", alertCount));
        SectorFilterAll.Pressed = _sectorFilter == SectorFilterMode.All;
        SectorFilterKey.Pressed = _sectorFilter == SectorFilterMode.Key;
        SectorFilterAlert.Pressed = _sectorFilter == SectorFilterMode.Alert;
        SectorFilterKey.Disabled = keyCount == 0 && _sectorFilter != SectorFilterMode.Key;
        SectorFilterAlert.Disabled = alertCount == 0 && _sectorFilter != SectorFilterMode.Alert;
        if (alertCount > 0 && (state.Finalizing || state.OccupationStage > 0))
            SectorFilterAlert.AddStyleClass(StyleClass.Negative);
        else
            SectorFilterAlert.RemoveStyleClass(StyleClass.Negative);

        SectorNextAlert.Disabled = _sectors.Count == 0 || (alertCount == 0 && keyCount == 0 && _sectors.Count <= 1);
        SectorNextAlert.ToolTip = alertCount > 0
            ? Loc.GetString("malf-ai-ui-next-priority-alert-tooltip", ("count", alertCount))
            : keyCount > 0
                ? Loc.GetString("malf-ai-ui-next-priority-key-tooltip", ("count", keyCount))
                : Loc.GetString("malf-ai-ui-next-priority-any-tooltip");
    }

    private void RefreshSectorFlags()
    {
        if (_state is not { } state || !IsSpecialized() || !HasActiveSectorSelection())
        {
            SetReason(SectorFlags, null);
            return;
        }

        var sector = _sectors[SectorSelection.SelectedId];
        var parts = new List<string>(4);
        var warn = false;

        if (state.OccupationStage > 0 && state.OccupationAnchor == sector.Apc)
        {
            parts.Add(Loc.GetString("malf-ai-ui-sector-flag-occupation", ("seconds", state.OccupationSeconds)));
            warn = true;
        }

        if (state.Finalizing && sector.Selected)
        {
            parts.Add(Loc.GetString("malf-ai-ui-sector-flag-finale-key"));
            warn = true;
        }

        if (sector.Fragment && !sector.Selected && state.Route != MalfAiRoute.Takeover)
        {
            parts.Add(Loc.GetString("malf-ai-ui-sector-flag-fragment-unkeyed"));
            warn = true;
        }

        if (state.Collecting == sector.Apc && state.FragmentRemaining > 0)
            parts.Add(Loc.GetString("malf-ai-ui-sector-flag-collecting", ("seconds", state.FragmentRemaining)));

        if (sector.Masked)
            parts.Add(Loc.GetString("malf-ai-ui-sector-flag-masked"));

        if (string.IsNullOrEmpty(sector.Beacon))
        {
            parts.Add(Loc.GetString("malf-ai-ui-sector-flag-no-beacon"));
            warn = true;
        }

        SectorFlags.Modulate = warn ? AlertColor : AccentColor;
        SetReason(SectorFlags, parts.Count > 0 ? string.Join(" · ", parts) : null);
    }

    private void RefreshSectorAlert()
    {
        if (_state is not { } state || !IsSpecialized() || state.Completed)
        {
            SectorAlertRow.Visible = false;
            SectorAlert.ToolTip = null;
            SetRichText(SectorAlert, string.Empty);
            return;
        }

        var hasLost = state.Monitor && _lostSectors.Count > 0;
        var hasPatch = state.PatchDetected;
        if (!hasLost && !hasPatch)
        {
            SectorAlertRow.Visible = false;
            SectorAlert.ToolTip = null;
            SetRichText(SectorAlert, string.Empty);
            return;
        }

        var lines = new List<string>(2);
        string? tooltip = null;
        if (hasLost)
        {
            var latest = _lostSectors[0];
            var lostSector = new MalfAiSector(latest.Apc, latest.Beacon, latest.WasKey, false, latest.WasFragment);
            var anchor = latest.WasOccupationAnchor ? latest.Apc : (NetEntity?) null;
            var shortName = FormatSectorOption(lostSector, null, anchor, out var fullName);
            lines.Add(!_lostOverflow && _lostSectors.Count == 1
                ? Loc.GetString("malf-ai-ui-sector-lost-single", ("sector", shortName))
                : Loc.GetString("malf-ai-ui-sector-lost-multi",
                    ("count", _lostOverflow ? $"{MaxLostHistory}+" : _lostSectors.Count.ToString()),
                    ("sector", shortName)));
            tooltip = fullName;
        }

        if (hasPatch)
            lines.Add(Loc.GetString("malf-ai-investigation-detected"));

        SectorAlertRow.Visible = true;
        ClearSectorAlert.Visible = hasLost;
        SectorAlert.ToolTip = tooltip;
        SetRichText(SectorAlert, string.Join("\n", lines));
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
        NavJumpCore.Text = Loc.GetString("malf-ai-ui-nav-core");
        NavJumpCore.ToolTip = Loc.GetString("malf-ai-ui-nav-core-tooltip");
        NavCrewMap.Text = Loc.GetString("malf-ai-ui-nav-crew-map");
        NavCrewMap.ToolTip = Loc.GetString("malf-ai-ui-nav-crew-map-tooltip");
        SectorFilterAlert.ToolTip = Loc.GetString("malf-ai-ui-filter-alert-tooltip");
        SectorSearch.PlaceHolder = Loc.GetString("malf-ai-ui-search-placeholder");
        SectorNextAlert.Text = Loc.GetString("malf-ai-ui-next-priority");
        ClearSectorAlert.Text = Loc.GetString("malf-ai-ui-sector-alert-clear");
        ClearSectorAlert.ToolTip = Loc.GetString("malf-ai-ui-sector-alert-clear-tooltip");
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

    private void Refresh(bool fromServerUpdate = false)
    {
        if (Disposed)
            return;

        RefreshSpecialization();

        if (_state is not { } state)
            return;

        var specialized = IsValidSpecialization(state.Specialization);
        SyncSectors(state, fromServerUpdate);
        SectorSelection.Disabled = !specialized || _sectors.Count == 0 || _showingNoFilterMatch;
        RefreshNavigationButtons();
        RefreshSectorTools(state, specialized);
        RefreshSectorFlags();
        RefreshSectorAlert();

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
        var atCpuCap = specialized && !state.Completed && state.Capacity > 0 && state.Cpu >= state.Capacity;
        Balance.Modulate = atCpuCap ? AlertColor : AccentColor;
        SetRichText(Balance, Loc.GetString("malf-ai-cpu", ("cpu", state.Cpu), ("capacity", state.Capacity),
            ("links", state.Links), ("interval", state.IncomeInterval), ("limit", state.IncomeLimit)));
        CpuProgress.Visible = specialized && !state.Completed && state.Capacity > 0;
        if (CpuProgress.Visible)
        {
            CpuProgress.MaxValue = Math.Max(1, state.Capacity);
            CpuProgress.Value = Math.Clamp(state.Cpu, 0, state.Capacity);
            CpuProgress.ForegroundStyleBoxOverride = atCpuCap ? _cpuBarFullFg : _cpuBarNormalFg;
        }
        SetReason(CpuCapNotice, atCpuCap
            ? Loc.GetString("malf-ai-ui-cpu-cap-banner", ("cpu", state.Cpu), ("capacity", state.Capacity))
            : null);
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
        var monitorReason = !specialized || state.Monitor || state.Cpu >= state.MonitorCost
            ? null
            : Loc.GetString("malf-ai-ui-reason-cpu", ("missing", state.MonitorCost - state.Cpu),
                ("cpu", state.Cpu), ("cost", state.MonitorCost));
        SetReason(MonitorReason, monitorReason);
        SetSpendToolTip(Monitor, !Monitor.Disabled, state.Cpu, state.MonitorCost, SpendTargetKind.None, null, monitorReason);
        Accelerator.Disabled = !specialized || state.Accelerator || acceleratorLocked || state.Cpu < state.AcceleratorCost;
        var acceleratorReason = !specialized || state.Accelerator
            ? null
            : acceleratorLocked
                ? Loc.GetString("malf-ai-ui-reason-links", ("count", state.Links), ("required", state.AcceleratorUnlock))
                : state.Cpu < state.AcceleratorCost
                    ? Loc.GetString("malf-ai-ui-reason-cpu", ("missing", state.AcceleratorCost - state.Cpu),
                        ("cpu", state.Cpu), ("cost", state.AcceleratorCost))
                    : null;
        SetReason(AcceleratorReason, acceleratorReason);
        SetSpendToolTip(Accelerator, !Accelerator.Disabled, state.Cpu, state.AcceleratorCost, SpendTargetKind.None, null, acceleratorReason);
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
        var siegeReason = !SiegeHint.Visible ? null
            : !state.SiegeUnlocked ? Loc.GetString("malf-ai-ui-siege-locked")
            : _sectors.Count == 0 ? Loc.GetString("malf-ai-ui-reason-key-no-sector")
            : GetAbilityReason(true, 0, state.Cpu, MalfAiState.SiegeCost);
        SetReason(SiegeReason, siegeReason);
        if (Siege.Visible)
        {
            Siege.Disabled = state.SiegeUsed || SiegeReason.Visible;
            Siege.Text = state.SiegeUsed
                ? Loc.GetString("malf-ai-siege-used")
                : Loc.GetString("malf-ai-siege", ("cost", MalfAiState.SiegeCost));
            SetRichText(SiegeHint, state.SiegeUsed ? string.Empty :
                Loc.GetString("malf-ai-siege-hint", ("seconds", MalfAiState.SiegeSeconds)));
            SetSpendToolTip(Siege, !Siege.Disabled, state.Cpu, MalfAiState.SiegeCost, SpendTargetKind.None, null, siegeReason);
        }
        else
        {
            Siege.ToolTip = null;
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
            Protocol.ToolTip = null;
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
        var protocolReason = state.Protocol || state.CanBuyProtocol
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
                                        : Loc.GetString("malf-ai-ui-reason-protocol-busy");
        SetReason(ProtocolReason, protocolReason);
        SetSpendToolTip(Protocol, !Protocol.Disabled, state.Cpu, state.ProtocolCost, SpendTargetKind.None, null, protocolReason);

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
        var hasSelection = HasActiveSectorSelection();
        var sector = hasSelection ? _sectors[SectorSelection.SelectedId] : default;
        var targetName = hasSelection ? TruncatePreview(sector.DisplayName(), MaxSectorOptionLength) : null;
        RefreshMajorControls(state, specialized && hasSelection);
        var selected = hasSelection && sector.Selected;
        ToggleLink.Text = Loc.GetString(selected ? "malf-ai-finale-remove" : "malf-ai-finale-toggle");
        ToggleLink.Disabled = !specialized || !hasSelection || state.FinaleCount >= state.FinaleLimit && !selected;
        SetReason(ToggleLinkReason, !ToggleLink.Visible || !ToggleLink.Disabled
            ? null
            : !hasSelection
                ? _sectors.Count == 0
                    ? Loc.GetString("malf-ai-ui-reason-key-no-sector")
                    : GetNoSelectionReason()
                : Loc.GetString("malf-ai-ui-reason-key-limit", ("count", state.FinaleCount),
                    ("max", state.FinaleLimit)));
        RefreshCollection(state, specialized, hasSelection, sector);
        SetReason(ActionsUnavailable, specialized && !hasSelection
            ? GetNoSelectionReason()
            : null);

        Lights.Text = state.LightsRemaining > 0
            ? Loc.GetString("malf-ai-lights-cooldown", ("seconds", state.LightsRemaining))
            : Loc.GetString("malf-ai-lights", ("cost", state.LightsCost));
        Lights.Disabled = !specialized || !hasSelection || state.LightsRemaining > 0 || state.Cpu < state.LightsCost;
        var lightsReason = GetAbilityReason(specialized && hasSelection, state.LightsRemaining, state.Cpu,
            state.LightsCost);
        SetReason(LightsReason, lightsReason);
        SetSpendToolTip(Lights, !Lights.Disabled, state.Cpu, state.LightsCost, SpendTargetKind.Target, targetName, lightsReason);

        var lockdownLocked = state.LockdownUnlock > 0 && state.Links < state.LockdownUnlock;
        Lockdown.Text = state.LockdownRemaining > 0
            ? Loc.GetString("malf-ai-lockdown-cooldown", ("seconds", state.LockdownRemaining))
            : lockdownLocked
                ? Loc.GetString("malf-ai-lockdown-locked", ("cost", state.LockdownCost),
                    ("count", state.Links), ("required", state.LockdownUnlock))
                : Loc.GetString("malf-ai-lockdown", ("cost", state.LockdownCost));
        Lockdown.Disabled = !specialized || !hasSelection || lockdownLocked || state.LockdownRemaining > 0 ||
                            state.Cpu < state.LockdownCost;
        var lockdownReason = !specialized || !hasSelection || state.LockdownRemaining > 0
            ? GetAbilityReason(specialized && hasSelection, state.LockdownRemaining, state.Cpu, state.LockdownCost)
            : lockdownLocked
                ? Loc.GetString("malf-ai-ui-reason-links", ("count", state.Links), ("required", state.LockdownUnlock))
                : GetAbilityReason(true, 0, state.Cpu, state.LockdownCost);
        SetReason(LockdownReason, lockdownReason);
        SetSpendToolTip(Lockdown, !Lockdown.Disabled, state.Cpu, state.LockdownCost, SpendTargetKind.Target, targetName, lockdownReason);

        Cameras.Text = state.CamerasRemaining > 0
            ? Loc.GetString("malf-ai-cameras-cooldown", ("seconds", state.CamerasRemaining))
            : Loc.GetString("malf-ai-cameras", ("cost", state.CamerasCost));
        Cameras.Disabled = !specialized || !hasSelection || state.CamerasRemaining > 0 || state.Cpu < state.CamerasCost;
        var camerasReason = GetAbilityReason(specialized && hasSelection, state.CamerasRemaining, state.Cpu,
            state.CamerasCost);
        SetReason(CamerasReason, camerasReason);
        SetSpendToolTip(Cameras, !Cameras.Disabled, state.Cpu, state.CamerasCost, SpendTargetKind.Target, targetName, camerasReason);

        Decoy.Text = state.DecoyRemaining > 0
            ? Loc.GetString("malf-ai-decoy-cooldown", ("seconds", state.DecoyRemaining))
            : Loc.GetString("malf-ai-decoy", ("cost", state.DecoyCost));
        Decoy.Disabled = !specialized || !hasSelection || state.DecoyRemaining > 0 || state.Cpu < state.DecoyCost;
        var decoyReason = GetAbilityReason(specialized && hasSelection, state.DecoyRemaining, state.Cpu,
            state.DecoyCost);
        SetReason(DecoyReason, decoyReason);
        SetSpendToolTip(Decoy, !Decoy.Disabled, state.Cpu, state.DecoyCost, SpendTargetKind.Source, targetName, decoyReason);

        Mask.Text = state.MaskRemaining > 0
            ? Loc.GetString("malf-ai-mask-cooldown", ("seconds", state.MaskRemaining))
            : Loc.GetString("malf-ai-mask", ("cost", state.MaskCost));
        Mask.Disabled = !specialized || !hasSelection || state.MaskRemaining > 0 || state.Cpu < state.MaskCost ||
                        sector.Masked || state.Finalizing && selected;
        var maskReason = !specialized || !hasSelection || state.MaskRemaining > 0
            ? GetAbilityReason(specialized && hasSelection, state.MaskRemaining, state.Cpu, state.MaskCost)
            : sector.Masked
                ? Loc.GetString("malf-ai-ui-reason-mask-active")
                : state.Finalizing && selected
                    ? Loc.GetString("malf-ai-ui-reason-mask-finale")
                    : GetAbilityReason(true, 0, state.Cpu, state.MaskCost);
        SetReason(MaskReason, maskReason);
        SetSpendToolTip(Mask, !Mask.Disabled, state.Cpu, state.MaskCost, SpendTargetKind.Target, targetName, maskReason);

        var spoofMissingBeacon = hasSelection && string.IsNullOrWhiteSpace(sector.Beacon);
        Spoof.Text = state.SpoofRemaining > 0
            ? Loc.GetString("malf-ai-spoof-cooldown", ("seconds", state.SpoofRemaining))
            : Loc.GetString("malf-ai-spoof", ("cost", state.SpoofCost));
        Spoof.Disabled = !specialized || !hasSelection || state.SpoofRemaining > 0 || spoofMissingBeacon ||
                         state.Cpu < state.SpoofCost;
        var spoofReason = !specialized || !hasSelection || state.SpoofRemaining > 0
            ? GetAbilityReason(specialized && hasSelection, state.SpoofRemaining, state.Cpu, state.SpoofCost)
            : spoofMissingBeacon
                ? Loc.GetString("malf-ai-ui-reason-spoof-no-beacon")
                : GetAbilityReason(true, 0, state.Cpu, state.SpoofCost);
        SetReason(SpoofReason, spoofReason);
        SetSpendToolTip(Spoof, !Spoof.Disabled, state.Cpu, state.SpoofCost, SpendTargetKind.Source, targetName, spoofReason);

        Scout.Text = state.ScoutRemaining > 0
            ? Loc.GetString("malf-ai-scout-cooldown", ("seconds", state.ScoutRemaining))
            : Loc.GetString("malf-ai-scout", ("cost", state.ScoutCost));
        Scout.Disabled = !specialized || !hasSelection || state.ScoutRemaining > 0 || state.Cpu < state.ScoutCost;
        var scoutReason = GetAbilityReason(specialized && hasSelection, state.ScoutRemaining, state.Cpu,
            state.ScoutCost);
        SetReason(ScoutReason, scoutReason);
        SetSpendToolTip(Scout, !Scout.Disabled, state.Cpu, state.ScoutCost, SpendTargetKind.Target, targetName, scoutReason);

        Sensor.Text = state.SensorRemaining > 0
            ? Loc.GetString("malf-ai-sensor-cooldown", ("seconds", state.SensorRemaining))
            : Loc.GetString("malf-ai-sensor", ("cost", state.SensorCost));
        Sensor.Disabled = !specialized || !hasSelection || state.SensorRemaining > 0 || state.Cpu < state.SensorCost;
        var sensorReason = GetAbilityReason(specialized && hasSelection, state.SensorRemaining, state.Cpu,
            state.SensorCost);
        SetReason(SensorReason, sensorReason);
        SetSpendToolTip(Sensor, !Sensor.Disabled, state.Cpu, state.SensorCost, SpendTargetKind.Target, targetName, sensorReason);

        Overload.Text = state.OverloadRemaining > 0
            ? Loc.GetString("malf-ai-overload-cooldown", ("seconds", state.OverloadRemaining))
            : Loc.GetString("malf-ai-overload", ("cost", state.OverloadCost));
        Overload.Disabled = !specialized || !hasSelection || state.OverloadRemaining > 0 || state.Cpu < state.OverloadCost;
        var overloadReason = GetAbilityReason(specialized && hasSelection, state.OverloadRemaining, state.Cpu,
            state.OverloadCost);
        SetReason(OverloadReason, overloadReason);
        SetSpendToolTip(Overload, !Overload.Disabled, state.Cpu, state.OverloadCost, SpendTargetKind.Target, targetName, overloadReason);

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
            SetRichText(CollectHint, _sectors.Count == 0
                ? Loc.GetString("malf-ai-route-ui-collect-reason-no-sector")
                : GetNoSelectionReason());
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

    private static void SetSpendToolTip(Button button, bool ready, int cpu, int cost, SpendTargetKind targetKind,
        string? target, string? reason)
    {
        if (!ready)
        {
            button.ToolTip = string.IsNullOrEmpty(reason) ? null : reason;
            return;
        }

        if (targetKind == SpendTargetKind.None || string.IsNullOrEmpty(target))
        {
            button.ToolTip = Loc.GetString("malf-ai-ui-spend-preview",
                ("cost", cost), ("before", cpu), ("after", cpu - cost));
            return;
        }

        button.ToolTip = targetKind == SpendTargetKind.Source
            ? Loc.GetString("malf-ai-ui-spend-preview-source",
                ("cost", cost), ("before", cpu), ("after", cpu - cost), ("source", target))
            : Loc.GetString("malf-ai-ui-spend-preview-target",
                ("cost", cost), ("before", cpu), ("after", cpu - cost), ("target", target));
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
