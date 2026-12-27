using Robust.Shared.GameStates;

namespace Content.Shared._Arcane.Administration;

/// <summary>
/// Session-level punishment restrictions applied to the currently controlled body.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PunishmentRestrictionComponent : Component
{
    public static readonly TimeSpan PopupCooldown = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Whether this body belongs to a session restricted to D-class roles.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool DClassRestricted;

    /// <summary>
    /// Whether any punishment requires pacifism on this body.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool PacifismRestricted;

    /// <summary>
    /// Whether the D-class or hard-pacifism restrictions apply.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool HardRestricted;

    /// <summary>
    /// Whether the punishment system owns the body's pacified component.
    /// </summary>
    [DataField]
    public bool AppliedPacified;

    /// <summary>
    /// Whether the punishment system owns the body's disarm-prone component.
    /// </summary>
    [DataField]
    public bool AppliedDisarmProne;

    /// <summary>
    /// Whether the punishment system owns the body's antagonist immunity.
    /// </summary>
    [DataField]
    public bool AppliedAntagImmune;

    public TimeSpan NextPopupTime;
    public bool RestoreQueued;
    public bool SavedCombatState;
    public bool PreviousAllCombat;
    public bool PreviousDisallowDisarm;
    public bool? PreviousCanDisarm;
    public bool PreviousCombatMode;

    public override bool SendOnlyToOwner => true;
}
