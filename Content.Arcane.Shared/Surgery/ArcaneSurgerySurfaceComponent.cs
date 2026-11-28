namespace Content.Arcane.Shared.Surgery;

/// <summary>
/// An anchored or buckled support surface usable by a surgeon.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneSurgerySurfaceComponent : Component
{
    [DataField]
    public float SpeedModifier = 1f;

    /// <summary>
    /// Use the existing operating-table setting rather than a second modifier.
    /// </summary>
    [DataField]
    public bool UseOperatingTableSpeed;
}
