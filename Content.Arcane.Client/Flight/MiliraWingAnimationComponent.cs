namespace Content.Arcane.Client.Flight;

/// <summary>
/// Remembers the wing pose last applied to this body so its initial appearance can be shown immediately.
/// </summary>
[RegisterComponent]
public sealed partial class MiliraWingAnimationComponent : Component
{
    public bool Open;
}
