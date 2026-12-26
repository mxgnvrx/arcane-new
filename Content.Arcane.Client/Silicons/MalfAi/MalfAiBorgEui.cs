using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Eui;
using Content.Shared.Eui;

namespace Content.Arcane.Client.Silicons.MalfAi;

public sealed class MalfAiBorgEui : BaseEui
{
    private readonly MalfAiBorgWindow _window = new();
    private bool _closed;

    public override void Opened()
    {
        _window.OnClose += RequestClose;
        _window.Respond += Respond;
        _window.OpenCentered();
    }

    private void RequestClose()
    {
        if (_closed)
            return;

        _closed = true;
        SendMessage(new CloseEuiMessage());
    }

    private void Respond(bool accept, bool linked, int revision)
    {
        if (_closed)
            return;

        SendMessage(new MalfAiBorgResponseMessage(accept, linked, revision));
    }

    public override void HandleState(EuiStateBase state)
    {
        if (!_closed && state is MalfAiBorgState { Valid: true } data)
            _window.UpdateState(data);
    }

    public override void Closed()
    {
        _closed = true;
        _window.OnClose -= RequestClose;
        _window.Respond -= Respond;
        _window.Close();
        _window.Dispose();
    }
}
