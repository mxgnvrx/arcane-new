// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.CCVar;
using Content.Shared.Alert;
using Content.Shared.Atmos.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Content.Shared.Temperature.Components;
using Content.Trauma.Shared.Silicon.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Timing;
// Arcane-Start
using Content.Shared.Power;
using Content.Shared.Power.Components;
// Arcane-End

namespace Content.Trauma.Shared.Silicon.Charge;

public sealed partial class SiliconChargeSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private MovementSpeedModifierSystem _moveMod = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private PowerCellSystem _powerCell = default!;
    [Dependency] private AlertsSystem _alerts = default!;
    [Dependency] private SharedBatterySystem _battery = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<MindContainerComponent> _mindConQuery = default!;

    private TimeSpan _npcUpdateDelay;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, GoobCVars.SiliconNpcUpdateTime, x => _npcUpdateDelay = TimeSpan.FromSeconds(x), true);
        // Arcane-Start
        SubscribeLocalEvent<SiliconComponent, PowerCellChangedEvent>(OnPowerCellChanged);
        SubscribeLocalEvent<SiliconComponent, BatteryStateChangedEvent>(OnBatteryStateChanged);
        // Arcane-End
    }

    // TODO: kill this slop, just have ipcs set power cell draw while alive with a mind
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<SiliconComponent>();
        foreach (var ent in query)
        {
            if (!ent.Comp.BatteryPowered || _mob.IsDead(ent.Owner))
                continue;

            // Check if the Silicon is an NPC, and if so, follow the delay as specified in the CVAR.
            if (!_actorQuery.HasComp(ent))
            {
                var remaining = now - ent.Comp.LastDrainTime;
                if (remaining < _npcUpdateDelay)
                    continue;

                ent.Comp.LastDrainTime = now;
            }

            // If you can't find a battery, set the indicator and skip it.
            if (!_powerCell.TryGetBatteryFromEntityOrSlot(ent.Owner, out var battery))
            {
                SetMissingBatteryState(ent); // Arcane-Edit: Inline missing-cell state > SetMissingBatteryState
                continue;
            }

            // If the silicon ghosted or is SSD while still being powered, skip it.
            if (_mindConQuery.TryComp(ent, out var mc) && !mc.HasMind)
                continue;

            // TODO: fucking kid named PowerCellDraw holy shit, this spams states
            var drainRate = ent.Comp.DrainPerSecond;

            // All multipliers will be subtracted by 1, and then added together, and then multiplied by the drain rate. This is then added to the base drain rate.
            // This is to stop exponential increases, while still allowing for less-than-one multipliers.
            var drainRateFinalAddi = 0f;

            // Ensures that the drain rate is at least 10% of normal,
            // and would allow at least 4 minutes of life with a max charge, to prevent cheese.
            var batt = battery.Value.AsNullable();
            var batteryComp = battery.Value.Comp;
            drainRate += Math.Clamp(drainRateFinalAddi, drainRate * -0.9f, batteryComp.MaxCharge / 240);

            // Drain the battery.
            _battery.UseCharge(batt, frameTime * drainRate); // Arcane-Edit: TryUseCharge > UseCharge (Drain the last fractional charge)

            // Figure out the current state of the Silicon.
            UpdateChargeFromBattery(ent, battery.Value); // Arcane-Edit: Inline charge calculation > UpdateChargeFromBattery
        }
    }

    // Arcane-Start: Battery swaps and charge-state transitions must also update unattended silicons.
    private void OnPowerCellChanged(Entity<SiliconComponent> ent, ref PowerCellChangedEvent args)
    {
        RefreshSlottedChargeState(ent);
    }

    private void OnBatteryStateChanged(Entity<SiliconComponent> ent, ref BatteryStateChangedEvent args)
    {
        if (HasComp<PowerCellSlotComponent>(ent))
            RefreshSlottedChargeState(ent);
    }

    private void RefreshSlottedChargeState(Entity<SiliconComponent> ent)
    {
        if (_timing.ApplyingState || TerminatingOrDeleted(ent) || !ent.Comp.BatteryPowered || _mob.IsDead(ent.Owner))
            return;

        if (!_powerCell.TryGetBatteryFromEntityOrSlot(ent.Owner, out var battery))
        {
            SetMissingBatteryState(ent);
            return;
        }

        UpdateChargeFromBattery(ent, battery.Value);
        // Even an empty cell replaces the missing-cell alert.
        _alerts.ShowAlert(ent.Owner, ent.Comp.BatteryAlert, ent.Comp.ChargeState);
    }

    private void SetMissingBatteryState(Entity<SiliconComponent> ent)
    {
        UpdateChargeState(ent, 0, true);
        _alerts.ShowAlert(ent.Owner, ent.Comp.NoBatteryAlert);
    }

    private void UpdateChargeFromBattery(Entity<SiliconComponent> ent, Entity<BatteryComponent> battery)
    {
        var batt = battery.AsNullable();
        var chargePercent = (short) _battery.GetRemainingUses(batt, battery.Comp.MaxCharge * 0.1f);
        var depleted = _battery.GetChargeLevel(batt) <= 0f;
        UpdateChargeState(ent, chargePercent, depleted);
    }
    // Arcane-End

    /// <summary>
    ///     Checks if anything needs to be updated, and updates it.
    /// </summary>
    public void UpdateChargeState(Entity<SiliconComponent> ent, short chargePercent, bool depleted) // Arcane-Edit: short chargePercent > short chargePercent, bool depleted
    {
        if (chargePercent == ent.Comp.ChargeState && depleted == ent.Comp.ChargeDepleted) // Arcane-Edit: ChargeState > ChargeState and ChargeDepleted
            return;

        ent.Comp.ChargeState = chargePercent;
        ent.Comp.ChargeDepleted = depleted; // Arcane

        var ev = new SiliconChargeStateUpdateEvent(chargePercent, depleted); // Arcane-Edit: chargePercent > chargePercent, depleted
        RaiseLocalEvent(ent, ref ev);

        _moveMod.RefreshMovementSpeedModifiers(ent.Owner);

        /* // Arcane-Edit-Start: Charge-state events update the shared battery alert category.
        // If the battery was replaced and the no battery indicator is showing, replace the indicator
        if (_alerts.IsShowingAlert(ent.Owner, ent.Comp.NoBatteryAlert) && !depleted) // Arcane-Edit: chargePercent != 0 > !depleted
        {
            _alerts.ClearAlert(ent.Owner, ent.Comp.NoBatteryAlert);
            _alerts.ShowAlert(ent.Owner, ent.Comp.BatteryAlert, chargePercent);
        }
        */ // Arcane-Edit-End
    }
}
