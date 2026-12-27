using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Arcane.Weapons.Ranged;

/// <summary>
/// Predictable input state shared by the two guns, not ammunition or recoil state.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true), AutoGenerateComponentPause]
public sealed partial class PairedGunInputComponent : Component
{
    // Only the input owner predicts this schedule; other players receive the native gun state and effects.
    public override bool SendOnlyToOwner => true;

    [AutoNetworkedField]
    public EntityUid? LastGun;

    /// <summary>
    /// The latest turn was a real single-gun input. Its clock only gates entry into a pair, not other solo inputs.
    /// </summary>
    [AutoNetworkedField]
    public bool SingleTurn;

    [AutoNetworkedField]
    public EntityUid? BurstGun;

    /// <summary>
    /// Native firing deadline carried into the next paired turn. A solo burst updates it when it ends,
    /// even if it ran out of ammunition.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField, AutoNetworkedField]
    public TimeSpan NextFire;

    /// <summary>
    /// Throttles unsuccessful attempts on this held trigger, independently of the accepted firing cadence.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField, AutoNetworkedField]
    public TimeSpan RetryAfter;

    [AutoNetworkedField]
    public bool TriggerHeld;

    [AutoNetworkedField]
    public bool RequiresRelease;
}
