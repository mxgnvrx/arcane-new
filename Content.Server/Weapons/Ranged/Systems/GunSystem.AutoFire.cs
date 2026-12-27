using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;

namespace Content.Server.Weapons.Ranged.Systems;

public sealed partial class GunSystem
{
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        /*
         * On server because client doesn't want to predict other's guns.
         */

        // Automatic firing without stopping if the AutoShootGunComponent component is exist and enabled
        var query = EntityQueryEnumerator<GunComponent>();

        while (query.MoveNext(out var uid, out var gun))
        {
            if (gun.NextFire > Timing.CurTime)
                continue;

            if (TryComp(uid, out AutoShootGunComponent? autoShoot))
            {
                if (!autoShoot.Enabled)
                    continue;

                AttemptShoot((uid, gun));
            }
            else if (gun.BurstActivated)
            {
                var parent = TransformSystem.GetParentUid(uid);
                gun.ShootCoordinates ??= new EntityCoordinates(uid, gun.DefaultDirection); // Arcane
                // Arcane-Edit-Start: Preserve the predicted shooter for a held gun even if the holder has no Damageable
                if (HasComp<DamageableComponent>(parent)
                    || _hands.IsHolding(parent, uid)
                    || (TryGetGun(parent, out var heldGun) && heldGun.Owner == uid))
                // Arcane-Edit-End
                    ContinueBurst(parent, (uid, gun)); // Arcane-Edit: AttemptShoot(parent, (uid, gun)) > ContinueBurst(parent, (uid, gun))
                else
                    ContinueBurst(uid, (uid, gun)); // Arcane-Edit: AttemptShoot(uid, (uid, gun)) > ContinueBurst(uid, (uid, gun))
            }
        }
    }
}
