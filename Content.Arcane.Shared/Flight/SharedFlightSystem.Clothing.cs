using System;
using Content.Shared.Clothing;
using Content.Shared.Damage.Components;
using Content.Shared.Examine;
using Content.Shared.Inventory;

namespace Content.Arcane.Shared.Flight;

public abstract partial class SharedFlightSystem
{
    [Dependency] private InventorySystem _inventory = default!;

    [SubscribeLocalEvent]
    private void OnFlightClothingEquipped(Entity<FlightClothingModifierComponent> ent, ref ClothingGotEquippedEvent args)
    {
        RefreshFlightClothing(args.Wearer);
    }

    [SubscribeLocalEvent]
    private void OnFlightClothingUnequipped(Entity<FlightClothingModifierComponent> ent, ref ClothingGotUnequippedEvent args)
    {
        RefreshFlightClothing(args.Wearer);
    }

    [SubscribeLocalEvent]
    private void OnFlightClothingExamined(Entity<FlightClothingModifierComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var drainDelta = (int) MathF.Round((1f - ent.Comp.StaminaDrainModifier) * 100f);
        var speedDelta = (int) MathF.Round((ent.Comp.SpeedModifier - 1f) * 100f);

        if (drainDelta > 0 && speedDelta > 0)
        {
            args.PushMarkup(Loc.GetString("flight-clothing-examine-both",
                ("stamina", drainDelta),
                ("speed", speedDelta)));
            return;
        }

        if (drainDelta > 0)
        {
            args.PushMarkup(Loc.GetString("flight-clothing-examine-stamina", ("stamina", drainDelta)));
            return;
        }

        if (speedDelta > 0)
            args.PushMarkup(Loc.GetString("flight-clothing-examine-speed", ("speed", speedDelta)));
    }

    private void RefreshFlightClothing(EntityUid wearer)
    {
        if (!TryComp<FlightComponent>(wearer, out var flight))
            return;

        _movementSpeed.RefreshWeightlessModifiers(wearer);

        if (flight.On && flight.StaminaDrainRate > 0f)
            _stamina.ModifyStaminaDrain(wearer, flight.StaminaDrainKey, GetEffectiveFlightStaminaDrainRate(wearer, flight));
    }

    private (float SpeedModifier, float StaminaDrainModifier) GetFlightClothingModifiers(EntityUid uid)
    {
        var speedMod = 1f;
        var drainMod = 1f;

        var slots = _inventory.GetSlotEnumerator(uid, SlotFlags.INNERCLOTHING | SlotFlags.OUTERCLOTHING);
        while (slots.MoveNext(out var container, out var slot))
        {
            if (container.ContainedEntity is not { } item
                || !TryComp<FlightClothingModifierComponent>(item, out var mod)
                || (slot.SlotFlags & mod.RequiredSlots) == SlotFlags.NONE)
                continue;

            speedMod *= mod.SpeedModifier;
            drainMod *= mod.StaminaDrainModifier;
        }

        return (speedMod, drainMod);
    }

    private float GetEffectiveFlightStaminaDrainRate(EntityUid uid, FlightComponent component)
    {
        var rate = component.StaminaDrainRate;
        var modifier = 1f;
        var modified = false;
        foreach (var effect in _statusEffects.EnumerateStatusEffects<StaminaModifierStatusEffectComponent>(uid))
        {
            if (!effect.Comp1.Applied)
                continue;

            modified = true;
            modifier = Math.Max(modifier, effect.Comp2.Modifier);
        }

        if (modified)
            rate *= modifier * component.StaminaDrainMultiplier;

        var (_, clothingDrainMod) = GetFlightClothingModifiers(uid);
        return MathF.Max(0f, rate * clothingDrainMod);
    }
}
