namespace Content.Arcane.Shared.EnvironmentThemes;

/// <summary>
/// Wall atlas and neighbor contract used to conceal a secret door.
/// </summary>
[DataDefinition]
public sealed partial class EnvironmentThemeSecretDoorProfile
{
    /// <summary>
    /// Atlas containing the wall's corner states, relative to Textures.
    /// </summary>
    [DataField(required: true)]
    public ResPath WallRsi;

    /// <summary>
    /// Prefix of the wall corner states.
    /// </summary>
    [DataField(required: true)]
    public string Base = string.Empty;

    /// <summary>
    /// Whether to use legacy corner numbering.
    /// </summary>
    [DataField]
    public bool LegacyFrameOrder;

    /// <summary>
    /// Explicit set of neighboring smoothing keys that the disguise joins.
    /// </summary>
    [DataField(required: true)]
    public HashSet<string> Mask = [];

    /// <summary>
    /// Alternate neighbor keys for cardinal corner smoothing; null uses ordinary corner smoothing.
    /// </summary>
    [DataField]
    public HashSet<string>? AltMask;

    /// <summary>
    /// Keep the native closing animation visible until its existing playback finishes.
    /// </summary>
    [DataField]
    public bool WaitForClosingAnimation;
}
