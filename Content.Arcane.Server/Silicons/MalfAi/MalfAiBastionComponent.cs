namespace Content.Arcane.Server.Silicons.MalfAi;

/// <summary>Present only on the physical core and on the single APC supplying its bastion.</summary>
[RegisterComponent]
public sealed partial class MalfAiBastionComponent : Component
{
    internal MalfAiRuleComponent Rule = default!;
}

internal sealed record MalfAiBastion(EntityUid Core, EntityUid Apc, TimeSpan Until);

public sealed partial class MalfAiRuleComponent
{
    [DataField] public int BastionCost = 24;
    [DataField] public int BastionUnlock = 2;
    [DataField] public TimeSpan BastionDuration = TimeSpan.FromSeconds(45);
    [DataField] public TimeSpan BastionCooldown = TimeSpan.FromSeconds(120);

    internal MalfAiBastion? Bastion;
}

public sealed partial class MalfAiRoleComponent
{
    [ViewVariables] public TimeSpan BastionReady;
}
