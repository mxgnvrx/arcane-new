namespace Content.Server.Power.Components;

/// <summary>Independent external circuit interlocks. Local power controls, wiring and EMP retain ownership of their own state.</summary>
public sealed partial class ApcPowerReceiverComponent
{
    private HashSet<object>? _externalCircuitInhibitors;

    public bool ExternalCircuitIsolated => _externalCircuitInhibitors != null;

    public void AddCircuitInhibitor(object owner)
    {
        (_externalCircuitInhibitors ??= new()).Add(owner);
    }

    public void RemoveCircuitInhibitor(object owner)
    {
        if (_externalCircuitInhibitors?.Remove(owner) == true && _externalCircuitInhibitors.Count == 0)
            _externalCircuitInhibitors = null;
    }
}
