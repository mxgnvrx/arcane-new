using Content.Shared.Actions;

namespace Content.Arcane.Shared.Blob;

/// <summary>
/// Removes a structure, or returns it to a normal blob tile when downgrading.
/// </summary>
public sealed partial class BlobDismantleTileActionEvent : WorldTargetActionEvent
{
    /// <summary>
    /// Whether to replace the structure with a normal tile instead of removing it.
    /// </summary>
    [DataField]
    public bool Downgrade;
}
