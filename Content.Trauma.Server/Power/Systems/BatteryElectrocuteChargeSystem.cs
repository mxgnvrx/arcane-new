// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Electrocution;
using Content.Server.Power.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Power.Components;
using Content.Shared.Electrocution;
using Robust.Shared.Random;
// Arcane-Start
using Content.Shared.Mobs.Systems;
using Content.Shared.PowerCell;
using Content.Trauma.Shared.Silicon.Components;
// Arcane-End

namespace Content.Trauma.Server.Power.Systems;

public sealed partial class BatteryElectrocuteChargeSystem : EntitySystem
{
    [Dependency] private BatterySystem _battery = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    // Arcane-Start
    [Dependency] private PowerCellSystem _powerCell = default!;
    [Dependency] private MobStateSystem _mob = default!;
    // Arcane-End

    private const float DamagePerWatt = 0.0030f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BatteryComponent, ElectrocutedEvent>(OnElectrocuted);
        SubscribeLocalEvent<SiliconComponent, ElectrocutedEvent>(OnSiliconElectrocuted); // Arcane
    }

    // Arcane-Start: Recharge the IPC's inserted cell without processing a built-in battery twice.
    private void OnSiliconElectrocuted(Entity<SiliconComponent> ent, ref ElectrocutedEvent args)
    {
        if (!ent.Comp.BatteryPowered || _mob.IsDead(ent.Owner) || HasComp<BatteryComponent>(ent) ||
            !_powerCell.TryGetBatteryFromSlot(ent.Owner, out var battery))
            return;

        ChargeFromShock(ent.Owner, battery.Value, args);
    }

    private void OnElectrocuted(Entity<BatteryComponent> ent, ref ElectrocutedEvent args)
    {
        ChargeFromShock(ent.Owner, ent, args);
    }
    // Arcane-End

    private void ChargeFromShock(EntityUid target, Entity<BatteryComponent> ent, ElectrocutedEvent args) // Arcane-Edit: OnElectrocuted > ChargeFromShock (shared calculation for both battery sources)
    {
        if (args.ShockDamage == null || args.ShockDamage <= 0)
            return;

        var charge = Math.Min(args.ShockDamage.Value * args.SiemensCoefficient / 0.0030f, ent.Comp.MaxCharge * 0.25f)
            * _random.NextFloat(0.75f, 1.25f);

        _battery.ChangeCharge(ent.AsNullable(), charge);

        _popup.PopupEntity(Loc.GetString("battery-electrocute-charge"), target, target); // Arcane-Edit: ent > target
    }
}
