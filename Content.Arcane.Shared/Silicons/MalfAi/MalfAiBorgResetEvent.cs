using Content.Shared.DoAfter;

namespace Content.Arcane.Shared.Silicons.MalfAi;

/// <summary>
/// Raised on a linked borg when a multitool recovery DoAfter finishes or cancels.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class MalfAiBorgResetEvent : DoAfterEvent
{
    /// <summary>
    /// Identifier of the borg link captured when the recovery attempt started.
    /// </summary>
    [DataField]
    public int LinkId;

    /// <summary>
    /// Initializes an empty borg recovery event for serialization.
    /// </summary>
    public MalfAiBorgResetEvent()
    {
    }

    /// <summary>
    /// Initializes a borg recovery event bound to a specific borg link identifier.
    /// </summary>
    public MalfAiBorgResetEvent(int linkId)
    {
        LinkId = linkId;
    }

    /// <inheritdoc />
    public override DoAfterEvent Clone() => new MalfAiBorgResetEvent(LinkId);

    /// <inheritdoc />
    public override bool IsDuplicate(DoAfterEvent other) =>
        other is MalfAiBorgResetEvent reset && reset.LinkId == LinkId;
}
