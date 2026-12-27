namespace Content.Shared.CombatMode;

/// <summary>
/// Tracks temporary toggle restrictions separately from the combat component and its action's lifetime.
/// </summary>
[RegisterComponent]
[Access(typeof(SharedCombatModeSystem))]
public sealed partial class CombatModeToggleBlockComponent : Component
{
    // Sources are component owner types paired with their owning entities, never networked.
    public readonly Dictionary<(Type Component, EntityUid Source), bool> Blockers = new();

    // Restore only the action whose enabled state was captured.
    public EntityUid? Action;
    public bool WasEnabled;
}
