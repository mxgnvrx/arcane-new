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
        _window.Purchase += Purchase;
        _window.OpenCentered();
    }

    private void RequestClose() => SendMessage(new CloseEuiMessage());

    private void Purchase(MalfAiModule module) => SendMessage(new MalfAiPurchaseMessage(module));

    public override void HandleState(EuiStateBase state)
    {
        if (state is MalfAiState { Capacity: > 0 } data)
            _window.UpdateState(data);
    }

    public override void Closed()
    {
        _window.OnClose -= RequestClose;
        _window.Purchase -= Purchase;
        _window.Close();
        _window.Dispose();
    }
}
