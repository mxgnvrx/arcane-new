using Robust.Shared.Map;

namespace Content.Arcane.Common.Blob;

[ByRefEvent]
public struct BlobCapturedMoveQueryEvent(EntityUid observer, EntityUid core, EntityCoordinates previousPosition)
{
    public readonly EntityUid Observer = observer;
    public readonly EntityUid Core = core;
    public readonly EntityCoordinates PreviousPosition = previousPosition;
    public bool Handled;
    public EntityCoordinates? Correction;
}
