using Content.Arcane.Shared.Silicons.MalfAi;

namespace Content.Arcane.Server.Silicons.MalfAi;

/// <summary>Private state on the antagonist mind role, never on a core, card or borg.</summary>
[RegisterComponent]
public sealed partial class MalfAiRoleComponent : Component
{
    [ViewVariables] public int Cpu;
    [ViewVariables] public bool Monitor;
    [ViewVariables] public bool Accelerator;
    [ViewVariables] public MalfAiSpecialization Specialization;
    [ViewVariables] public bool Protocol;
    [ViewVariables] public bool Completed;
    [ViewVariables] public TimeSpan LightsReady;
    [ViewVariables] public TimeSpan LockdownReady;
    [ViewVariables] public TimeSpan CamerasReady;
    [ViewVariables] public TimeSpan DecoyReady;
    [ViewVariables] public TimeSpan MaskReady;
    [ViewVariables] public TimeSpan SpoofReady;
    [ViewVariables] public TimeSpan ScoutReady;
    [ViewVariables] public TimeSpan SensorReady;
    [ViewVariables] public TimeSpan OverloadReady;
}

[RegisterComponent]
public sealed partial class MalfAiHoldConditionComponent : Component
{
    // The objective outlives the antagonist role after successful treatment.
    public bool Completed;
}
