// SPDX-License-Identifier: AGPL-3.0-or-later


namespace Content.Goobstation.Common.Weapons.Multishot;

/// <summary>
/// Allows guns to be fired alternately from the holder’s hands. <!-- Arcane-Edit: simultaneous > alternating shots -->
/// </summary>
[RegisterComponent]
[NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MultishotComponent : Component
{
    /// <summary>
    /// Whether this marked gun belongs to an eligible held group, even if mastery suppresses the penalty. <!-- Arcane-Edit: active multishot debuffs > paired eligibility -->
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool MultishotAffected;

    // Arcane-Edit-Start: Use additional spread rather than collision cancellation.
    /// <summary>
    /// Flat spread added to one-handed guns during paired shooting.
    /// </summary>
    [DataField]
    public Angle OneHandedSpreadBonus = Angle.FromDegrees(7.5);

    /// <summary>
    /// Flat spread added to guns designed for two-handed use during paired shooting.
    /// </summary>
    [DataField]
    public Angle TwoHandedSpreadBonus = Angle.FromDegrees(15);
    // Arcane-Edit-End

    [DataField]
    public string ExamineMessage = "multishot-component-examine";
}
