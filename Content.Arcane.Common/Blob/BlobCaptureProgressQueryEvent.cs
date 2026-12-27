namespace Content.Arcane.Common.Blob;

/// <summary>
/// Queries the current capture goal and cached progress for a blob core.
/// </summary>
[ByRefEvent]
public struct BlobCaptureProgressQueryEvent(EntityUid? core)
{
    public readonly EntityUid? Core = core;
    public int Target;
    public float Progress;
}
