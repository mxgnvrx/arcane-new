using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared.Photography;

public sealed partial class PhotographySystem
{
    /// <summary>
    /// Issues the selected paper with the subject text recorded at shutter time.
    /// </summary>
    public EntityUid PrintPhotograph(PhotographPrint print, EntityCoordinates coordinates, EntityUid? recipient)
    {
        var uid = Spawn(print.Prototype, coordinates);
        var photo = EnsureComp<PhotographComponent>(uid);
        photo.NameText = print.NameText;
        photo.Description = print.Description;
        Dirty(uid, photo);
        _hands.PickupOrDrop(recipient, uid, dropNear: true);
        return uid;
    }
}

public readonly record struct PhotographPrint(EntProtoId Prototype, string? NameText, FormattedMessage? Description);

/// <summary>
/// Raised on the camera before printing. A scene capture can take responsibility for issuing this print.
/// </summary>
[ByRefEvent]
public record struct PhotographPrintingEvent(PhotographPrint Print, EntityUid? Subject, EntityUid Photographer, bool CaptureAllowed)
{
    public bool Deferred;
}
