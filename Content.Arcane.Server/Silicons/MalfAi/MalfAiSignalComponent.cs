namespace Content.Arcane.Server.Silicons.MalfAi;

/// <summary>
/// Marks a compromised APC emitting an active external return-signal lock before drone arrival.
/// </summary>
[RegisterComponent]
public sealed partial class MalfAiSignalComponent : Component
{
    public MalfAiRuleComponent? Rule;
    public EntityUid Station;
    public EntityUid Grid;
    public TimeSpan ArrivalTime;
    public string Sector = string.Empty;
}

/// <summary>
/// Marks an NPC drone spawned by the malfunctioning AI return signal so cleanup only touches its own NPCs.
/// </summary>
[RegisterComponent]
public sealed partial class MalfAiSignalDroneComponent : Component
{
    public MalfAiRuleComponent? Rule;
    public EntityUid Source;
    public TimeSpan ExpiresAt;
    internal EntityUid? IgnoredAlly;
    public string Sector = string.Empty;
}
