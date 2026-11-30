using Robust.Shared.GameStates;

namespace Content.Arcane.Shared.Surgery;

/// <summary>
/// The surgeon's confirmed chart selection. Only that surgeon receives it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ArcaneSurgeryPlanComponent : Component
{
    [AutoNetworkedField]
    public EntityUid? Patient;

    [AutoNetworkedField]
    public EntityUid? Part;

    [AutoNetworkedField]
    public EntProtoId? Surgery;

    [AutoNetworkedField]
    public EntProtoId? Step;

    public override bool SendOnlyToOwner => true;
}

[Serializable, NetSerializable]
public sealed class ArcaneSurgeryPlanBuiMsg(NetEntity part, EntProtoId? surgery, EntProtoId? step = null) : BoundUserInterfaceMessage
{
    public readonly NetEntity Part = part;
    public readonly EntProtoId? Surgery = surgery;
    public readonly EntProtoId? Step = step;
}
