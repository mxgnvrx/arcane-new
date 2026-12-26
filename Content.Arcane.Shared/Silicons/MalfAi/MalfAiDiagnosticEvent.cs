using Content.Shared.DoAfter;

namespace Content.Arcane.Shared.Silicons.MalfAi;

/// <summary>
/// Raised on an interfered device when a multitool diagnostic DoAfter finishes or cancels.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class MalfAiDiagnosticEvent : DoAfterEvent
{
    /// <summary>
    /// Server-assigned diagnostic attempt identifier used to reject stale completions.
    /// </summary>
    [DataField]
    public int Token;

    /// <summary>
    /// Initializes an empty diagnostic event for serialization.
    /// </summary>
    public MalfAiDiagnosticEvent()
    {
    }

    /// <summary>
    /// Initializes a diagnostic event bound to a specific server-tracked attempt token.
    /// </summary>
    public MalfAiDiagnosticEvent(int token)
    {
        Token = token;
    }

    /// <inheritdoc />
    public override DoAfterEvent Clone() => new MalfAiDiagnosticEvent(Token);
}
