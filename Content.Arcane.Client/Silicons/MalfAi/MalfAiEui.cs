using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Eui;
using Content.Shared.Eui;
using Content.Shared.GameTicking;
using Robust.Client.Player;
using Robust.Shared.Player;

namespace Content.Arcane.Client.Silicons.MalfAi;

public sealed partial class MalfAiSelectionSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    private EntityUid? _owner;
    private NetEntity? _selectedApc;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeAllEvent<RoundRestartCleanupEvent>(_ => Clear());
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => Clear());
    }

    public NetEntity? GetRemembered() => _owner != null && _owner == _player.LocalEntity ? _selectedApc : null;

    public void Remember(NetEntity? apc)
    {
        _owner = _player.LocalEntity;
        _selectedApc = apc;
    }

    public void Clear() => Remember(null);
}

public sealed partial class MalfAiEui : BaseEui
{
    [Dependency] private IEntitySystemManager _systems = default!;

    private readonly MalfAiWindow _window = new();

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
        if (_systems.TryGetEntitySystem<MalfAiSelectionSystem>(out var selection))
            _window.SetPreferredApc(selection.GetRemembered());
        _window.OpenCentered();
    }

    private void RequestClose() => SendMessage(new CloseEuiMessage());

    private void Specialize(MalfAiSpecialization specialization) => SendMessage(new MalfAiSpecializeMessage(specialization));

    private void Purchase(MalfAiModule module) => SendMessage(new MalfAiPurchaseMessage(module));

    private void StartFinale(NetEntity[] targets) => SendMessage(new MalfAiStartMessage(targets));

    private void StartTransmission(NetEntity[] targets) => SendMessage(new MalfAiTransmitMessage(targets));

    private void SelectLink(NetEntity apc, bool selected) => SendMessage(new MalfAiSelectMessage(apc, selected));

    private void CollectFragment(NetEntity apc) => SendMessage(new MalfAiCollectMessage(apc));

    private void PreviewOccupation(NetEntity apc) => SendMessage(new MalfAiOccupationPreviewMessage(apc));

    private void StartOccupation(NetEntity apc, Guid previewId) =>
        SendMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, apc, occupationPreviewId: previewId));

    private void ScanDevices(NetEntity apc) => SendMessage(new MalfAiDeviceListMessage(apc));

    private void UseDevice(NetEntity device, NetEntity source, Guid previewId) =>
        SendMessage(new MalfAiAbilityMessage(MalfAiModule.DeviceIsolation, device, source, devicePreviewId: previewId));

    private void UseAbility(MalfAiModule module, NetEntity apc) => SendMessage(new MalfAiAbilityMessage(module, apc));

    private void InviteBorg(NetEntity apc) => SendMessage(new MalfAiBorgInviteMessage(apc));

    private void CancelBorg() => SendMessage(new MalfAiBorgCancelMessage());

    private void OnSelectedApcChanged(NetEntity? apc)
    {
        if (_systems.TryGetEntitySystem<MalfAiSelectionSystem>(out var selection))
            selection.Remember(apc);
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not MalfAiState data)
            return;

        if (data.Capacity <= 0)
        {
            if (_systems.TryGetEntitySystem<MalfAiSelectionSystem>(out var selection))
                selection.Clear();
            _window.Close();
            return;
        }

        _window.UpdateState(data);
    }

    public override void Closed()
    {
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
        _window.Close();
        _window.Dispose();
    }
}
