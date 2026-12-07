using Content.Shared.Inventory;
using Robust.Shared.GameStates;

namespace Content.Arcane.Shared.Flight;

/// <summary>
/// Modifies flight speed and flight stamina drain when worn by an entity with <see cref="FlightComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class FlightClothingModifierComponent : Component
{
    /// <summary>
    /// Multiplier applied to flight weightless acceleration. Values above 1 increase speed.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float SpeedModifier = 1f;

    /// <summary>
    /// Multiplier applied to flight stamina drain rate. Values below 1 reduce stamina cost.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float StaminaDrainModifier = 1f;

    /// <summary>
    /// Inventory slots in which this item grants its flight modifier.
    /// </summary>
    [DataField, AutoNetworkedField]
    public SlotFlags RequiredSlots = SlotFlags.INNERCLOTHING | SlotFlags.OUTERCLOTHING;
}
