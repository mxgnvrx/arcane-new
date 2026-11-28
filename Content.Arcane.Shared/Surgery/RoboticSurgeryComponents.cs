using Content.Shared.Tools;

namespace Content.Arcane.Shared.Surgery;

/// <summary>
/// Marks a body part that can use an engineering-tool access procedure.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneRoboticSurgeryPartComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneRoboticShellUnscrewedComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneRoboticHatchOpenComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneRoboticElectronicsPreparedComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneRoboticEndoskeletonOpenComponent : Component;

/// <summary>
/// Adds engineering access restrictions without replacing the inherited organic/xeno conditions.
/// </summary>
[RegisterComponent]
public sealed partial class ArcaneRoboticSurgeryConditionComponent : Component
{
    [DataField]
    public bool RequiresUnscrewedShell;
}

/// <summary>
/// Requires the held tool's active engineering quality rather than an organic surgery tool.
/// </summary>
[RegisterComponent]
public sealed partial class ArcaneEngineeringSurgeryStepComponent : Component
{
    [DataField(required: true)]
    public ProtoId<ToolQualityPrototype> Quality;

    [DataField]
    public bool RequireActiveTool;
}

/// <summary>
/// A step a surgeon can perform on their own supported robotic part without a speed penalty.
/// </summary>
[RegisterComponent]
public sealed partial class ArcaneRoboticSelfOperableStepComponent : Component;
