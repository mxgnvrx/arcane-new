using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.EUI;
using Content.Shared.Eui;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed class MalfAiBorgEui(MalfAiRuleSystem system, EntityUid borg) : BaseEui
{
    private bool _closed;
    private bool _initialized;
    private bool _lastLinked;
    private int _revision;
    private int _respondedRevision;

    public override void Opened() => StateDirty();

    public override void Closed()
    {
        if (_closed)
            return;

        _closed = true;
        system.CloseBorg(this, borg);
    }

    private bool Authorized(out bool linked, out int seconds)
    {
        linked = false;
        seconds = 0;
        return !_closed && !IsShutDown && Player.AttachedEntity == borg &&
               system.TryBorgState(this, borg, out linked, out seconds);
    }

    public override EuiStateBase GetNewState()
    {
        if (!Authorized(out var linked, out var seconds))
            return new MalfAiBorgState();

        if (!_initialized || _lastLinked != linked)
        {
            _initialized = true;
            _lastLinked = linked;
            _revision++;
        }

        return new MalfAiBorgState
        {
            Valid = true,
            Linked = linked,
            Remaining = Math.Max(0, seconds),
            Revision = _revision,
        };
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        if (_closed || IsShutDown)
            return;

        if (msg is not MalfAiBorgResponseMessage response)
        {
            base.HandleMessage(msg);
            return;
        }

        if (!Authorized(out var linked, out _))
        {
            Close();
            return;
        }

        if (!_initialized || response.Revision != _revision || response.Revision == _respondedRevision ||
            response.Linked != linked)
            return;

        if (linked && response.Accept)
            return;

        _respondedRevision = _revision;
        system.RespondBorg(this, borg, response.Accept);

        if (_closed || IsShutDown)
            return;

        if (!Authorized(out var nextLinked, out _))
        {
            Close();
            return;
        }

        if (nextLinked == linked)
        {
            _revision++;
            _respondedRevision = 0;
        }

        StateDirty();
    }
}
