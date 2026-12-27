namespace Content.Arcane.Server.Silicons.MalfAi;

/// <summary>
/// Marks a station AI core currently controlled by an active malfunctioning AI for snapshot evacuation hooks.
/// </summary>
[RegisterComponent]
public sealed partial class MalfAiSnapshotCoreComponent : Component;

/// <summary>
/// Marks a station server holding a malfunctioning AI's one-time emergency backup.
/// </summary>
[RegisterComponent]
public sealed partial class MalfAiSnapshotComponent : Component
{
    public TimeSpan DisabledUntil;

    [ViewVariables]
    public EntityUid Rule;

    [ViewVariables]
    public EntityUid Mind;

    [ViewVariables]
    public EntityUid Brain;
}
