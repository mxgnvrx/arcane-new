// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Weapons.Multishot;
using Content.Shared.Examine;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Goobstation.Common.Weapons.Ranged; // Arcane

namespace Content.Goobstation.Shared.Weapons.Multishot;

public sealed partial class SharedMultishotSystem : EntitySystem
{
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();

        // Arcane-Edit-Start: All held guns can be affected by a cigar.
        SubscribeLocalEvent<GunComponent, GotEquippedHandEvent>(OnEquipWeapon);
        SubscribeLocalEvent<GunComponent, GotUnequippedHandEvent>(OnUnequipWeapon);
        // Arcane-Edit-End
        SubscribeLocalEvent<MultishotComponent, GetRecoilModifiersEvent>(OnGetRecoilModifiers); // Arcane-Edit: GunRefreshModifiersEvent and AmmoShotEvent > GetRecoilModifiersEvent
        SubscribeLocalEvent<MultishotComponent, ExaminedEvent>(OnExamined);
    }

    // Arcane-Edit-Start: Paired fire adds spread through the native shot event.
    private void OnGetRecoilModifiers(Entity<MultishotComponent> ent, ref GetRecoilModifiersEvent args)
    {
        if (args.Gun != ent.Owner || !ent.Comp.MultishotAffected ||
            !_hands.IsHolding(args.User, ent.Owner) || _gun.HasPairedGunMastery(args.User))
            return;

        args.FlatAngle += GetPairedSpread(ent);
    }

    private Angle GetPairedSpread(Entity<MultishotComponent> ent)
        => _gun.IsTwoHandedGun(ent.Owner) ? ent.Comp.TwoHandedSpreadBonus : ent.Comp.OneHandedSpreadBonus;
    // Arcane-Edit-End

    // Arcane-Edit-Start: Derive the effect from current ownership rather than changing gun prototype fields.
    private void OnEquipWeapon(Entity<GunComponent> weapon, ref GotEquippedHandEvent args)
    {
        RefreshHeldGuns(args.User);
    }

    private void OnUnequipWeapon(Entity<GunComponent> weapon, ref GotUnequippedHandEvent args)
    {
        _gun.OnPairedGunUnequipped(weapon, args.User);
        if (TryComp<MultishotComponent>(weapon.Owner, out var multishot) && multishot.MultishotAffected)
        {
            multishot.MultishotAffected = false;
            Dirty(weapon.Owner, multishot);
        }

        _gun.RefreshModifiers((weapon.Owner, weapon.Comp));
        RefreshHeldGuns(args.User);
    }

    /// <summary>
    /// Recomputes effective accuracy and paired penalties for the guns the user currently holds.
    /// </summary>
    public void RefreshHeldGuns(EntityUid user)
    {
        var affected = HasTwoEligibleGuns(user);

        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (!TryComp<GunComponent>(item, out var gun))
                continue;

            if (TryComp<MultishotComponent>(item, out var multishot) &&
                multishot.MultishotAffected != affected)
            {
                multishot.MultishotAffected = affected;
                Dirty(item, multishot);
            }

            // Refresh even cigar-only guns so the wield bonus disappears on removal.
            _gun.RefreshModifiers((item, gun), user);
        }
    }
    // Arcane-Edit-End

    // Arcane-Start
    private bool HolderHasMastery(EntityUid item)
        => _hands.IsHeld(item, out var user) && _gun.HasPairedGunMastery(user.Value);
    // Arcane-End

    private void OnExamined(Entity<MultishotComponent> ent, ref ExaminedEvent args)
    {
        var message = new FormattedMessage();
        // Arcane-Edit-Start: Report the additional spread, accounting for the holder's mastery.
        var spread = HolderHasMastery(ent.Owner) ? Angle.Zero : GetPairedSpread(ent);
        message.AddText(Loc.GetString(ent.Comp.ExamineMessage, ("angle", Math.Round(spread.Degrees, 2))));
        // Arcane-Edit-End
        args.PushMessage(message);
    }

    // Arcane-Edit-Start: Unmarked guns can participate without gaining a temporary component.
    private bool HasTwoEligibleGuns(EntityUid user)
    {
        var mastery = _gun.HasPairedGunMastery(user);
        var count = 0;
        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (HasComp<GunComponent>(item) && (mastery || HasComp<MultishotComponent>(item)) && ++count == 2)
                return true;
        }

        return false;
    }
    // Arcane-Edit-End
}
