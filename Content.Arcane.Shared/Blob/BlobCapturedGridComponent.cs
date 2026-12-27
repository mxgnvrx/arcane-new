namespace Content.Arcane.Shared.Blob;

/// <summary>
/// Replicates the victorious blob's color once for the captured grid.
/// </summary>
[RegisterComponent, NetworkedComponent, UnsavedComponent, AutoGenerateComponentState]
public sealed partial class BlobCapturedGridComponent : Component
{
    [AutoNetworkedField]
    public Color Color;
}
