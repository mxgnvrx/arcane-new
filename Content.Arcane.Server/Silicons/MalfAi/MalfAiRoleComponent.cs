namespace Content.Arcane.Server.Silicons.MalfAi;

/// <summary>Private state on the antagonist mind role, never on a core, card or borg.</summary>
[RegisterComponent]
public sealed partial class MalfAiRoleComponent : Component
{
    [ViewVariables] public int Cpu;
    [ViewVariables] public bool Monitor;
    [ViewVariables] public bool Accelerator;
    [ViewVariables] public bool Completed;
}

[RegisterComponent]
public sealed partial class MalfAiHoldConditionComponent : Component;
