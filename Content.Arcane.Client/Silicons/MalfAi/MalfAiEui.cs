using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Actions;
using Content.Client.Eui;
using Content.Client.Popups;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Eui;
using Content.Shared.GameTicking;
using Content.Shared.Medical.CrewMonitoring;
using Content.Shared.Popups;
using Content.Shared.Silicons.StationAi;
using Content.Shared.UserInterface;
using Robust.Client.Player;
using Robust.Shared.Player;

namespace Content.Arcane.Client.Silicons.MalfAi;

public sealed partial class MalfAiSelectionSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    private EntityUid? _owner;
    private NetEntity? _selectedApc;
    private bool _requiresSelection;
    private bool _cpuCapObservedBelow;
    private bool _cpuCapNotified;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeAllEvent<RoundRestartCleanupEvent>(_ => Clear());
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => Clear());
    }

    public NetEntity? GetRemembered() => _owner != null && _owner == _player.LocalEntity ? _selectedApc : null;

    internal bool RequiresSelection => _owner != null && _owner == _player.LocalEntity && _requiresSelection;

    public void Remember(NetEntity? apc, bool requiresSelection = false)
    {
        var current = _player.LocalEntity;
        if (_owner != current)
        {
            _owner = current;
            _cpuCapObservedBelow = false;
            _cpuCapNotified = false;
        }

        _selectedApc = apc;
        _requiresSelection = requiresSelection;
    }

    public bool TrackCpuCap(MalfAiState state)
    {
        if (_player.LocalEntity is not { } current)
            return false;

        if (_owner != current)
        {
            _owner = current;
            _selectedApc = null;
            _requiresSelection = false;
            _cpuCapObservedBelow = false;
            _cpuCapNotified = false;
        }

        var specialized = state.Specialization is MalfAiSpecialization.Stealth
            or MalfAiSpecialization.Expansion
            or MalfAiSpecialization.Control;
        if (!specialized || state.Completed || state.Capacity <= 0)
        {
            _cpuCapObservedBelow = false;
            _cpuCapNotified = false;
            return false;
        }

        if (state.Cpu < state.Capacity)
        {
            _cpuCapObservedBelow = true;
            _cpuCapNotified = false;
            return false;
        }

        if (!_cpuCapObservedBelow || _cpuCapNotified)
            return false;

        _cpuCapNotified = true;
        return true;
    }

    public void Clear()
    {
        _owner = _player.LocalEntity;
        _selectedApc = null;
        _requiresSelection = false;
        _cpuCapObservedBelow = false;
        _cpuCapNotified = false;
    }
}

public sealed partial class MalfAiEui : BaseEui
{
    [Dependency] private IEntitySystemManager _systems = default!;
    [Dependency] private IPlayerManager _player = default!;

    private readonly MalfAiWindow _window = new();
    private bool _closed;

    public override void Opened()
    {
        _window.OnClose += RequestClose;
        _window.Specialize += Specialize;
        _window.Purchase += Purchase;
        _window.StartFinale += StartFinale;
        _window.StartTransmission += StartTransmission;
        _window.SelectLink += SelectLink;
        _window.CollectFragment += CollectFragment;
        _window.UseAbility += UseAbility;
        _window.ScanDevices += ScanDevices;
        _window.UseDevice += UseDevice;
        _window.PreviewOccupation += PreviewOccupation;
        _window.StartOccupation += StartOccupation;
        _window.InviteBorg += InviteBorg;
        _window.CancelBorg += CancelBorg;
        _window.SelectedApcChanged += OnSelectedApcChanged;
        _window.JumpToCore += JumpToCore;
        _window.OpenCrewMap += OpenCrewMap;
        if (_systems.TryGetEntitySystem<ActionsSystem>(out var actions))
            actions.ActionsUpdated += RefreshNavigation;
        if (_systems.TryGetEntitySystem<MalfAiSelectionSystem>(out var selection))
            _window.SetPreferredApc(selection.GetRemembered(), selection.RequiresSelection);
        RefreshNavigation();
        _window.OpenCentered();
    }

    private void RequestClose()
    {
        if (_closed)
            return;

        _closed = true;
        SendMessage(new CloseEuiMessage());
    }

    private void SendIfOpen(EuiMessageBase message)
    {
        if (!_closed)
            SendMessage(message);
    }

    private void Specialize(MalfAiSpecialization specialization) => SendIfOpen(new MalfAiSpecializeMessage(specialization));

    private void Purchase(MalfAiModule module) => SendIfOpen(new MalfAiPurchaseMessage(module));

    private void StartFinale(NetEntity[] targets) => SendIfOpen(new MalfAiStartMessage(targets));

    private void StartTransmission(NetEntity[] targets) => SendIfOpen(new MalfAiTransmitMessage(targets));

    private void SelectLink(NetEntity apc, bool selected) => SendIfOpen(new MalfAiSelectMessage(apc, selected));

    private void CollectFragment(NetEntity apc) => SendIfOpen(new MalfAiCollectMessage(apc));

    private void PreviewOccupation(NetEntity apc) => SendIfOpen(new MalfAiOccupationPreviewMessage(apc));

    private void StartOccupation(NetEntity apc, Guid previewId) =>
        SendIfOpen(new MalfAiAbilityMessage(MalfAiModule.Occupation, apc, occupationPreviewId: previewId));

    private void ScanDevices(NetEntity apc) => SendIfOpen(new MalfAiDeviceListMessage(apc));

    private void UseDevice(NetEntity device, NetEntity source, Guid previewId) =>
        SendIfOpen(new MalfAiAbilityMessage(MalfAiModule.DeviceIsolation, device, source, devicePreviewId: previewId));

    private void UseAbility(MalfAiModule module, NetEntity apc) => SendIfOpen(new MalfAiAbilityMessage(module, apc));

    private void InviteBorg(NetEntity apc) => SendIfOpen(new MalfAiBorgInviteMessage(apc));

    private void CancelBorg() => SendIfOpen(new MalfAiBorgCancelMessage());

    private void OnSelectedApcChanged(NetEntity? apc)
    {
        if (!_closed && _systems.TryGetEntitySystem<MalfAiSelectionSystem>(out var selection))
            selection.Remember(apc, _window.RequiresSelection);
    }

    private void JumpToCore()
    {
        if (!_closed && TryFindAction(IsJumpToCoreAction, out var action, out _, out var enabled) &&
            enabled && _systems.TryGetEntitySystem<ActionsSystem>(out var actions))
            actions.TriggerAction(action);
    }

    private void OpenCrewMap()
    {
        if (!_closed && TryFindAction(IsCrewMapAction, out var action, out _, out var enabled) &&
            enabled && _systems.TryGetEntitySystem<ActionsSystem>(out var actions))
            actions.TriggerAction(action);
    }

    private void RefreshNavigation()
    {
        if (_closed)
            return;

        TryFindAction(IsJumpToCoreAction, out _, out var hasCore, out var canCore);
        TryFindAction(IsCrewMapAction, out _, out var hasCrewMap, out var canCrewMap);
        _window.SetNavigationAvailability(hasCore, canCore, hasCrewMap, canCrewMap);
    }

    private bool TryFindAction(Func<BaseActionEvent, bool> predicate, out Entity<ActionComponent> found, out bool exists, out bool enabled)
    {
        found = default;
        exists = false;
        enabled = false;
        if (_player.LocalEntity is not { } local || !_systems.TryGetEntitySystem<ActionsSystem>(out var actions))
            return false;

        foreach (var entry in actions.GetActions(local))
        {
            if (actions.GetEvent(entry.Owner) is not { } ev || !predicate(ev))
                continue;

            exists = true;
            if (!entry.Comp.Enabled)
                continue;

            found = entry;
            enabled = true;
            return true;
        }

        return false;
    }

    private static bool IsJumpToCoreAction(BaseActionEvent ev) => ev is JumpToCoreEvent;

    private static bool IsCrewMapAction(BaseActionEvent ev) => ev is ToggleIntrinsicUIEvent { Key: CrewMonitoringUIKey.Key };

    public override void HandleState(EuiStateBase state)
    {
        if (_closed || state is not MalfAiState data)
            return;

        if (data.Capacity <= 0)
        {
            if (_systems.TryGetEntitySystem<MalfAiSelectionSystem>(out var selection))
                selection.Clear();
            _window.Close();
            RequestClose();
            return;
        }

        if (_systems.TryGetEntitySystem<MalfAiSelectionSystem>(out var tracker) && tracker.TrackCpuCap(data) &&
            _systems.TryGetEntitySystem<PopupSystem>(out var popup))
        {
            popup.PopupCursor(Loc.GetString("malf-ai-ui-cpu-cap-popup",
                ("cpu", data.Cpu), ("capacity", data.Capacity)), PopupType.MediumCaution);
        }

        RefreshNavigation();
        _window.UpdateState(data);
    }

    public override void Closed()
    {
        _closed = true;
        if (_systems.TryGetEntitySystem<ActionsSystem>(out var actions))
            actions.ActionsUpdated -= RefreshNavigation;
        _window.OnClose -= RequestClose;
        _window.Specialize -= Specialize;
        _window.Purchase -= Purchase;
        _window.StartFinale -= StartFinale;
        _window.StartTransmission -= StartTransmission;
        _window.SelectLink -= SelectLink;
        _window.CollectFragment -= CollectFragment;
        _window.UseAbility -= UseAbility;
        _window.ScanDevices -= ScanDevices;
        _window.UseDevice -= UseDevice;
        _window.PreviewOccupation -= PreviewOccupation;
        _window.StartOccupation -= StartOccupation;
        _window.InviteBorg -= InviteBorg;
        _window.CancelBorg -= CancelBorg;
        _window.SelectedApcChanged -= OnSelectedApcChanged;
        _window.JumpToCore -= JumpToCore;
        _window.OpenCrewMap -= OpenCrewMap;
        _window.Close();
        _window.Dispose();
    }
}
