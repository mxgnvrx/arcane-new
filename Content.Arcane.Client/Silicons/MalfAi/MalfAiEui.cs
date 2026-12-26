using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Eui;
using Content.Shared.Eui;

namespace Content.Arcane.Client.Silicons.MalfAi;

public sealed class MalfAiEui : BaseEui
{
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
        _window.InviteBorg += InviteBorg;
        _window.CancelBorg += CancelBorg;
        _window.OpenCentered();
    }

    private void RequestClose() => SendMessage(new CloseEuiMessage());

    private void Specialize(MalfAiSpecialization specialization) => SendMessage(new MalfAiSpecializeMessage(specialization));

    private void Purchase(MalfAiModule module) => SendMessage(new MalfAiPurchaseMessage(module));

    private void StartFinale() => SendMessage(new MalfAiStartMessage());

    private void StartTransmission() => SendMessage(new MalfAiTransmitMessage());

    private void SelectLink(NetEntity apc, bool selected) => SendMessage(new MalfAiSelectMessage(apc, selected));

    private void CollectFragment(NetEntity apc) => SendMessage(new MalfAiCollectMessage(apc));

    private void UseAbility(MalfAiModule module, NetEntity apc) => SendMessage(new MalfAiAbilityMessage(module, apc));

    private void InviteBorg(NetEntity apc) => SendMessage(new MalfAiBorgInviteMessage(apc));

    private void CancelBorg() => SendMessage(new MalfAiBorgCancelMessage());

    public override void HandleState(EuiStateBase state)
    {
        if (state is MalfAiState { Capacity: > 0 } data)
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
        _window.InviteBorg -= InviteBorg;
        _window.CancelBorg -= CancelBorg;
        _window.Close();
        _window.Dispose();
    }
}
