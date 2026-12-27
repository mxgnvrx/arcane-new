// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Arcane.Server.Augments;
using Content.Goobstation.Shared.Wraith.Other;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Common.Targeting;
using Content.Shared._Arcane.Administration;
using Content.Shared.Actions.Components;
using Content.Shared.Alert;
using Content.Shared.Body;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.CombatMode;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Electrocution;
using Content.Shared.Implants;
using Content.Shared.Lock;
using Content.Shared.Medical.SuitSensors;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Wires;
using Content.Trauma.Shared.Silicon.Charge;
using Content.Trauma.Shared.Silicon.Components;
using Content.Trauma.Shared.Silicon.Death;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane.Species;

public sealed class IpcBalanceTest : InteractionTest
{
    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";
    private static readonly EntProtoId WraithWeakening = "StatusEffectWeakenedWraith";

    [Test]
    public async Task PowerCellReplacementRespectsPanelAndCharge()
    {
        await Server.WaitAssertion(() =>
        {
            var ipc = SEntMan.SpawnEntity("MobIPC", MapData.GridCoords);
            var cells = SEntMan.System<PowerCellSystem>();
            var slots = SEntMan.System<ItemSlotsSystem>();
            var battery = SEntMan.System<SharedBatterySystem>();
            var wires = SEntMan.System<SharedWiresSystem>();
            var alerts = SEntMan.System<AlertsSystem>();
            var silicon = SComp<SiliconComponent>(ipc);
            var panel = SComp<WiresPanelComponent>(ipc);

            Assert.That(SEntMan.HasComponent<BatteryComponent>(ipc), Is.False);
            Assert.That(cells.TryGetBatteryFromEntityOrSlot(ipc, out var initial), Is.True);
            var initialBattery = initial!.Value;
            Assert.That(battery.GetCharge(initialBattery.AsNullable()), Is.EqualTo(initialBattery.Comp.MaxCharge));
            Assert.That(SComp<MetaDataComponent>(initialBattery.Owner).EntityPrototype?.ID, Is.EqualTo("PowerCellHigh"));
            Assert.That(wires.TogglePanel(ipc, panel, true), Is.False);
            Assert.That(cells.TryEjectBatteryFromSlot(ipc, out _), Is.False);

            SEntMan.System<LockSystem>().Unlock(ipc, null);
            Assert.That(wires.TogglePanel(ipc, panel, true), Is.True);
            Assert.That(cells.TryEjectBatteryFromSlot(ipc, out var ejected), Is.True);
            Assert.That(ejected, Is.EqualTo(initialBattery.Owner));
            Assert.That(cells.TryGetBatteryFromEntityOrSlot(ipc, out _), Is.False);
            Assert.That(silicon.ChargeDepleted, Is.True);
            Assert.That(SComp<SiliconDownOnDeadComponent>(ipc).Dead, Is.True);
            Assert.That(alerts.GetActiveAlerts(ipc)!.Values.Any(alert => alert.Type == silicon.NoBatteryAlert), Is.True);

            var cell = SEntMan.SpawnEntity("PowerCellMedium", MapData.GridCoords);
            var medium = (cell, SComp<BatteryComponent>(cell));
            battery.SetCharge(medium, 0);
            Assert.That(wires.TogglePanel(ipc, panel, false), Is.True);
            Assert.That(slots.TryInsert(ipc, "cell_slot", cell, user: null), Is.False);
            Assert.That(wires.TogglePanel(ipc, panel, true), Is.True);
            var invalid = SEntMan.SpawnEntity("Screwdriver", MapData.GridCoords);
            Assert.That(slots.TryInsert(ipc, "cell_slot", invalid, user: null), Is.False);
            Assert.That(slots.TryInsert(ipc, "cell_slot", cell, user: null), Is.True);
            Assert.That(cells.TryGetBatteryFromEntityOrSlot(ipc, out var replacement), Is.True);
            var installedBattery = replacement!.Value;
            Assert.That(installedBattery.Owner, Is.EqualTo(cell));
            Assert.That(silicon.ChargeDepleted, Is.True);
            Assert.That(alerts.GetActiveAlerts(ipc)!.Values.Any(alert => alert.Type == silicon.BatteryAlert), Is.True);

            battery.ChangeCharge(ipc, 72);
            Assert.That(battery.GetCharge(installedBattery.AsNullable()), Is.EqualTo(72));
            Assert.That(silicon.ChargeDepleted, Is.False);
            Assert.That(SComp<SiliconDownOnDeadComponent>(ipc).Dead, Is.False);

            SEntMan.EventBus.RaiseLocalEvent(ipc, new ElectrocutedEvent(ipc, null, 1, 1), true);
            Assert.That(battery.GetCharge(installedBattery.AsNullable()), Is.GreaterThan(72));

            Assert.That(cells.TryEjectBatteryFromSlot(ipc, out _), Is.True);
            Assert.That(slots.TryInsert(ipc, "cell_slot", initialBattery.Owner, user: null), Is.True);
            var electrode = SEntMan.SpawnEntity("ArmElectrificationElectrode", MapData.GridCoords);
            var chargeBeforeEmp = battery.GetCharge(initialBattery.AsNullable());
            var empEnergy = SComp<ArmElectrodeComponent>(electrode).EmpEnergy;
            var hit = new MeleeHitEvent([ipc], SPlayer, electrode, new DamageSpecifier(), null, MapData.GridCoords);
            SEntMan.EventBus.RaiseLocalEvent(electrode, hit);
            Assert.That(battery.GetCharge(initialBattery.AsNullable()), Is.EqualTo(MathF.Max(0f, chargeBeforeEmp - empEnergy)));

            battery.SetCharge(initialBattery.AsNullable(), 0);
            SEntMan.System<MobStateSystem>().ChangeMobState(ipc, MobState.Dead);
            SEntMan.EventBus.RaiseLocalEvent(ipc, new ElectrocutedEvent(ipc, null, 1, 1), true);
            Assert.That(battery.GetCharge(initialBattery.AsNullable()), Is.Zero);
        });
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task ChairReleaseRespectsCurrentPower(bool dischargeWhileSeated, bool rechargeWhileSeated)
    {
        await Server.WaitAssertion(() =>
        {
            var ipc = SEntMan.SpawnEntity("MobIPC", MapData.GridCoords);
            var chair = SEntMan.SpawnEntity("Chair", MapData.GridCoords);
            var buckle = SEntMan.System<SharedBuckleSystem>();
            var standing = SEntMan.System<StandingStateSystem>();
            var power = SEntMan.System<SiliconChargeSystem>();
            var cells = SEntMan.System<PowerCellSystem>();
            Assert.That(cells.TryGetBatteryFromEntityOrSlot(ipc, out var cell), Is.True);

            void SetCharge(float fraction)
            {
                var battery = cell!.Value;
                SEntMan.System<SharedBatterySystem>().SetCharge(battery.AsNullable(), battery.Comp.MaxCharge * fraction);
                power.UpdateChargeState((ipc, SComp<SiliconComponent>(ipc)), (short) MathF.Round(10 * fraction), fraction == 0);
            }

            if (!dischargeWhileSeated)
                SetCharge(0);
            Assert.That(buckle.TryBuckle(ipc, null, chair), Is.True);
            if (dischargeWhileSeated)
                SetCharge(0);
            Assert.That(SComp<SiliconDownOnDeadComponent>(ipc).Dead, Is.True);
            Assert.That(standing.IsDown(ipc), Is.False, "The chair still owns the seated posture.");
            if (rechargeWhileSeated)
                SetCharge(0.05f);

            buckle.Unbuckle(ipc, null);
            Assert.That(standing.IsDown(ipc), Is.EqualTo(!rechargeWhileSeated));
            if (!rechargeWhileSeated)
                SetCharge(0.05f);
            Assert.That(SComp<SiliconDownOnDeadComponent>(ipc).Dead, Is.False);
            Assert.That(standing.IsDown(ipc), Is.False);
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(ipc), Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task RemovingDischargedIpcOrChairReleasesStrapSafely(bool deleteIpc)
    {
        await Server.WaitAssertion(() =>
        {
            var ipc = SEntMan.SpawnEntity("MobIPC", MapData.GridCoords);
            var chair = SEntMan.SpawnEntity("Chair", MapData.GridCoords);
            var buckle = SEntMan.System<SharedBuckleSystem>();
            var standing = SEntMan.System<StandingStateSystem>();
            var cells = SEntMan.System<PowerCellSystem>();
            Assert.That(cells.TryGetBatteryFromEntityOrSlot(ipc, out var cell), Is.True);
            Assert.That(buckle.TryBuckle(ipc, null, chair), Is.True);

            SEntMan.System<SharedBatterySystem>().SetCharge(cell!.Value.AsNullable(), 0);
            SEntMan.System<SiliconChargeSystem>().UpdateChargeState((ipc, SComp<SiliconComponent>(ipc)), 0, true);
            Assert.That(standing.IsDown(ipc), Is.False);
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(ipc), Is.False);

            SEntMan.DeleteEntity(deleteIpc ? ipc : chair);
            if (deleteIpc)
            {
                Assert.That(SEntMan.Deleted(ipc), Is.True);
                Assert.That(SEntMan.Deleted(chair), Is.False);
                Assert.That(SComp<StrapComponent>(chair).BuckledEntities, Is.Empty);
            }
            else
            {
                Assert.That(SEntMan.Deleted(chair), Is.True);
                Assert.That(SEntMan.Deleted(ipc), Is.False);
                Assert.That(buckle.IsBuckled(ipc), Is.False);
                Assert.That(standing.IsDown(ipc), Is.True);
                Assert.That(SEntMan.HasComponent<KnockedDownComponent>(ipc), Is.True);
            }
        });
    }

    [Test]
    public async Task CombatToggleRequiresPowerAndPermission()
    {
        await Server.WaitAssertion(() =>
        {
            var ipc = SEntMan.SpawnEntity("MobIPC", MapData.GridCoords);
            var combat = SEntMan.System<SharedCombatModeSystem>();
            var pacification = SEntMan.System<PacificationSystem>();
            var power = SEntMan.System<SiliconChargeSystem>();
            var cells = SEntMan.System<PowerCellSystem>();
            Assert.That(cells.TryGetBatteryFromEntityOrSlot(ipc, out var cell), Is.True);

            void SetCharge(float fraction)
            {
                var battery = cell!.Value;
                SEntMan.System<SharedBatterySystem>().SetCharge(battery.AsNullable(), battery.Comp.MaxCharge * fraction);
                power.UpdateChargeState((ipc, SComp<SiliconComponent>(ipc)), (short) MathF.Round(10 * fraction), fraction == 0);
            }

            void SetHardRestriction(bool restricted)
            {
                if (restricted)
                {
                    combat.SetCombatToggleBlocked<PunishmentRestrictionComponent>(ipc, true);
                    pacification.SetCombatRestrictions((ipc, SEntMan.EnsureComponent<PacifiedComponent>(ipc)), true, true);
                }
                else
                {
                    SEntMan.RemoveComponent<PacifiedComponent>(ipc);
                    Assert.That(ToggleEnabled(), Is.False, "A removed effect does not lift the still active punishment.");
                    combat.SetCombatToggleBlocked<PunishmentRestrictionComponent>(ipc, false);
                }
            }

            bool ToggleEnabled() => SComp<ActionComponent>(SComp<CombatModeComponent>(ipc).CombatToggleActionEntity!.Value).Enabled;

            Assert.That(ToggleEnabled(), Is.True);
            SetHardRestriction(true);
            SetCharge(0);
            SetCharge(0.5f);
            Assert.That(ToggleEnabled(), Is.False, "Recharge does not lift a hard restriction.");
            SetHardRestriction(false);
            Assert.That(ToggleEnabled(), Is.True);

            SetCharge(0);
            SetHardRestriction(true);
            SetCharge(0.5f);
            SetHardRestriction(false);
            Assert.That(ToggleEnabled(), Is.True, "Unblocking does not restore the formerly discharged state.");

            SetHardRestriction(true);
            SetCharge(0);
            SetHardRestriction(false);
            Assert.That(ToggleEnabled(), Is.False, "Removing a restriction does not restore power.");
            SetCharge(0.5f);
            Assert.That(ToggleEnabled(), Is.True);

            SetCharge(0);
            SEntMan.RemoveComponent<SiliconDownOnDeadComponent>(ipc);
            Assert.That(ToggleEnabled(), Is.True);
            SEntMan.EnsureComponent<SiliconDownOnDeadComponent>(ipc);
            Assert.That(ToggleEnabled(), Is.False);
            SetCharge(0.5f);
            Assert.That(ToggleEnabled(), Is.True);
        });
    }

    [Test]
    public async Task CombatTogglePreservesActionAndIndependentOwners()
    {
        await Server.WaitAssertion(() =>
        {
            var ipc = SEntMan.SpawnEntity("MobIPC", MapData.GridCoords);
            var combat = SEntMan.System<SharedCombatModeSystem>();
            var oldAction = SComp<CombatModeComponent>(ipc).CombatToggleActionEntity!.Value;
            combat.SetCombatToggleBlocked<PunishmentRestrictionComponent>(ipc, true);
            SEntMan.RemoveComponent<CombatModeComponent>(ipc);
            var newAction = SEntMan.EnsureComponent<CombatModeComponent>(ipc).CombatToggleActionEntity!.Value;
            Assert.That(newAction, Is.Not.EqualTo(oldAction));
            Assert.That(SComp<ActionComponent>(newAction).Enabled, Is.False);
            combat.SetCombatToggleBlocked<PunishmentRestrictionComponent>(ipc, false);
            Assert.That(SComp<ActionComponent>(newAction).Enabled, Is.True);

            var snail = SEntMan.SpawnEntity("MobSnail", MapData.GridCoords);
            var snailAction = SComp<CombatModeComponent>(snail).CombatToggleActionEntity!.Value;
            Assert.That(SComp<ActionComponent>(snailAction).Enabled, Is.False);
            combat.SetCombatToggleBlocked<PacifiedComponent>(snail, true);
            combat.SetCombatToggleBlocked<PacifiedComponent>(snail, false);
            Assert.That(SComp<ActionComponent>(snailAction).Enabled, Is.False);

            var spiker = SEntMan.SpawnEntity("MobVoidSpiker", MapData.GridCoords);
            var spikerAction = SComp<CombatModeComponent>(spiker).CombatToggleActionEntity!.Value;
            var status = SEntMan.System<StatusEffectsSystem>();
            combat.SetInCombatMode(spiker, true);
            Assert.That(status.TryAddStatusEffect(spiker, WraithWeakening, out var first), Is.True);
            Assert.That(status.TryAddStatusEffect(spiker, WraithWeakening, out var second), Is.True);
            Assert.That(SComp<ActionComponent>(spikerAction).Enabled, Is.False);
            Assert.That(combat.IsInCombatMode(spiker), Is.True, "Weakening does not force the body out of combat mode.");

            SEntMan.RemoveComponent<WraithWeakenedComponent>(second!.Value);
            Assert.That(SComp<ActionComponent>(spikerAction).Enabled, Is.False);
            SEntMan.EnsureComponent<WraithWeakenedComponent>(second.Value);
            SEntMan.DeleteEntity(first!.Value);
            Assert.That(SComp<ActionComponent>(spikerAction).Enabled, Is.False);
            SEntMan.DeleteEntity(second!.Value);
            Assert.That(SComp<ActionComponent>(spikerAction).Enabled, Is.True);
        });
    }

    [Test]
    public async Task TrackingImplantWithoutThresholdsStillReportsVitals()
    {
        await Server.WaitAssertion(() =>
        {
            var luminous = SEntMan.SpawnEntity("MobLuminousPerson", MapData.GridCoords);
            Assert.That(SEntMan.HasComponent<MobThresholdsComponent>(luminous), Is.False);
            var implant = SEntMan.System<SharedSubdermalImplantSystem>().AddImplant(luminous, "TrackingImplant");
            Assert.That(implant, Is.Not.Null);
            var sensors = SEntMan.System<SharedSuitSensorSystem>();
            sensors.SetSensor(implant!.Value, SuitSensorMode.SensorCords);
            var status = sensors.GetSensorState(implant.Value);
            Assert.That(status, Is.Not.Null);
            Assert.That(status!.Value.TotalDamageThreshold, Is.Null);
            Assert.That(status.Value.IsAlive, Is.True);
            Assert.That(status.Value.Coordinates, Is.Not.Null);
        });
    }

    [Test]
    public async Task TargetedIpcArmAndDetachedArmApplyHeatModifierOnce()
    {
        await Server.WaitAssertion(() =>
        {
            var ipc = SEntMan.SpawnEntity("MobIPC", MapData.GridCoords);
            var body = SEntMan.System<BodySystem>();
            var damage = SEntMan.System<DamageableSystem>();
            var arm = body.GetOrgan(ipc, "ArmLeft");
            Assert.That(arm, Is.Not.Null);
            var limb = arm!.Value;
            var heat = new DamageSpecifier { DamageDict = { [Heat] = 10 } };
            var before = damage.GetDamageAmount(limb, Heat);
            damage.ChangeDamage(ipc, new DamageSpecifier(heat), targetPart: TargetBodyPart.LeftArm, canMiss: false);
            var attached = damage.GetDamageAmount(limb, Heat) - before;
            Assert.That(attached.Float(), Is.EqualTo(14f));

            Assert.That(body.RemoveOrgan(ipc, limb), Is.True);
            Assert.That(body.GetBody(limb), Is.Null);
            before = damage.GetDamageAmount(limb, Heat);
            damage.ChangeDamage(limb, new DamageSpecifier(heat));
            Assert.That(damage.GetDamageAmount(limb, Heat) - before, Is.EqualTo(attached));
        });
    }
}
