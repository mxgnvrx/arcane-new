using Content.Goobstation.Common.Weapons.Multishot;
using Content.Shared._Arcane.Weapons.Ranged;
using Content.Shared.Hands.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <summary>
    /// Whether this holder can use unmarked guns as a pair and handle them with one hand.
    /// </summary>
    public bool HasPairedGunMastery(EntityUid user)
    {
        var ev = new GetPairedGunMasteryEvent();
        RaiseLocalEvent(user, ref ev);
        return ev.Granted;
    }

    private bool TryGetPairedGun(EntityUid user, Entity<GunComponent> gun, out Entity<GunComponent> other)
    {
        other = default;
        if (!TryComp<HandsComponent>(user, out var hands) || !_hands.IsHolding((user, hands), gun.Owner))
            return false;

        var mastery = HasPairedGunMastery(user);
        if (!mastery && !HasComp<MultishotComponent>(gun))
            return false;

        foreach (var name in hands.SortedHands)
        {
            if (_hands.GetHeldItem((user, hands), name) is not {} item ||
                item == gun.Owner || !TryComp<GunComponent>(item, out var component) ||
                !mastery && !HasComp<MultishotComponent>(item))
                continue;

            other = (item, component);
            return true;
        }

        return false;
    }

    protected bool HasPairTrigger(EntityUid user)
        => TryComp<PairedGunInputComponent>(user, out var state) && state.TriggerHeld &&
           (!state.SingleTurn || !TryComp<GunComponent>(state.LastGun, out var gun) || !gun.BurstActivated);

    protected bool HasPairBurst(EntityUid user)
        => TryComp<PairedGunInputComponent>(user, out var state) && !state.SingleTurn && IsInputBurstActive(user, state);

    private bool IsInputBurstActive(EntityUid user, PairedGunInputComponent state)
        => (state.SingleTurn ? state.LastGun : state.BurstGun) is {} burst && _hands.IsHolding(user, burst) &&
           TryComp<GunComponent>(burst, out var gun) && gun.BurstActivated;

    private bool PairInputBlocked(EntityUid user, bool continuous, bool pairing)
        => TryComp<PairedGunInputComponent>(user, out var state) && (!state.SingleTurn || pairing) &&
           (IsInputBurstActive(user, state) || state.NextFire > Timing.CurTime ||
            state.TriggerHeld && (state.RetryAfter > Timing.CurTime || state.RequiresRelease && !continuous));

    protected bool CanShootFromInput(EntityUid user, Entity<GunComponent> gun, bool continuous)
    {
        var paired = TryGetPairedGun(user, gun, out var other);
        if (_hands.IsHolding(user, gun.Owner) && PairInputBlocked(user, continuous, paired))
            return false;

        if (!paired)
            return !gun.Comp.BurstActivated && CanShoot(gun.Comp);

        return !gun.Comp.BurstActivated && !other.Comp.BurstActivated &&
               (CanShoot(gun.Comp) || CanShoot(other.Comp));
    }

    // Carry a real shot's clock or a dry press's latch, never a dry gun's local safety delay.
    private void RememberSingleTurn(EntityUid user, Entity<GunComponent> gun, bool continuous, bool fired)
    {
        var requiresRelease = !continuous && gun.Comp.SelectedMode != SelectiveFire.FullAuto;
        if (!fired && !requiresRelease)
            return;

        var state = EnsureComp<PairedGunInputComponent>(user);
        var clockOnly = state.SingleTurn && state.TriggerHeld && state.LastGun == gun.Owner &&
            state.RequiresRelease == requiresRelease;
        if (fired)
        {
            state.NextFire = gun.Comp.NextFire;
            if (clockOnly)
                DirtyField(new Entity<PairedGunInputComponent>(user, state).AsNullable(), nameof(PairedGunInputComponent.NextFire));
        }

        if (clockOnly)
            return;

        state.SingleTurn = true;
        state.LastGun = gun.Owner;
        state.BurstGun = null;
        state.TriggerHeld = true;
        state.RequiresRelease = requiresRelease;
        state.RetryAfter = TimeSpan.Zero;
        Dirty(user, state);
    }

    private void ShootPairFromInput(EntityUid user, Entity<GunComponent> active, Entity<GunComponent> other,
        EntityCoordinates coordinates, EntityUid? target, bool continuous)
    {
        // A queue that started before the other gun was picked up must finish first.
        if (active.Comp.BurstActivated || other.Comp.BurstActivated || !CanShoot(active.Comp) && !CanShoot(other.Comp))
            return;

        var state = EnsureComp<PairedGunInputComponent>(user);
        var continueTurn = !state.SingleTurn || state.TriggerHeld;
        var first = continueTurn && state.LastGun == active.Owner ? other : active;
        var second = first.Owner == active.Owner ? other : active;

        var firstResult = TryShootPairTurn(user, first, second, state, coordinates, target, continuous, PairTurn.Unavailable);
        if (firstResult != PairTurn.Fired)
        {
            var secondResult = TryShootPairTurn(user, second, first, state, coordinates, target, continuous, firstResult);
            if (secondResult != PairTurn.Fired)
            {
                if (firstResult == PairTurn.Unavailable && secondResult == PairTurn.Unavailable)
                    return;

                // An early veto may clear while the key stays down. A processed semi/burst dry pull needs release.
                var dry = firstResult == PairTurn.Empty ? first : second;
                state.RequiresRelease = !continuous && (firstResult == PairTurn.Empty || secondResult == PairTurn.Empty) &&
                    dry.Comp.SelectedMode != SelectiveFire.FullAuto;
                state.RetryAfter = Timing.CurTime + TimeSpan.FromSeconds(SafetyNextFire);
                state.BurstGun = null;
            }
        }

        state.SingleTurn = false;
        state.TriggerHeld = true;
        Dirty(user, state);
    }

    private enum PairTurn : byte
    {
        Unavailable,
        Blocked,
        Empty,
        Fired,
    }

    private PairTurn TryShootPairTurn(EntityUid user, Entity<GunComponent> gun, Entity<GunComponent> other,
        PairedGunInputComponent state, EntityCoordinates coordinates, EntityUid? target, bool continuous, PairTurn preceding)
    {
        if (!_hands.IsHolding(user, gun.Owner) || !CanShoot(gun.Comp))
            return PairTurn.Unavailable;

        var comp = gun.Comp;
        var mode = comp.SelectedMode;
        var count = mode == SelectiveFire.Burst ? Math.Max(1, comp.ShotsPerBurstModified) : 1;
        var ownInterval = PairInterval(comp);
        var otherInterval = PairInterval(other.Comp);

        // The trigger latch belongs to the pair. A fresh turn must not inherit
        // this gun's counter from the preceding turn.
        if (comp.ShotCounter != 0)
        {
            comp.ShotCounter = 0;
            DirtyField(gun.AsNullable(), nameof(GunComponent.ShotCounter));
        }
        comp.ShootCoordinates = coordinates;
        comp.Target = target;

        // Only native held full-auto carries tick remainder. A fresh press or hold-to-repeat starts at this tick.
        TimeSpan? due = !continuous && mode == SelectiveFire.FullAuto && state.TriggerHeld &&
            state.LastGun != null && state.RetryAfter <= state.NextFire ? state.NextFire : null;
        if (!AttemptShoot(user, gun, due, preceding, out var empty))
            return empty ? PairTurn.Empty : PairTurn.Blocked;

        if (continuous)
        {
            comp.ShotCounter = 0;
            DirtyField(gun.AsNullable(), nameof(GunComponent.ShotCounter));
        }

        state.LastGun = gun.Owner;
        state.RetryAfter = TimeSpan.Zero;
        state.RequiresRelease = !continuous && mode != SelectiveFire.FullAuto;
        state.BurstGun = comp.BurstActivated ? gun.Owner : null;

        // Preserve the actual native cycle, including every intra-burst step and
        // its final cooldown. A mixed pair can never use the faster average rate.
        var next = comp.NextFire;
        if (comp.BurstActivated)
        {
            var step = TimeSpan.FromSeconds(1f / comp.BurstFireRateModified);
            next += step * (count - comp.BurstShotsCount) + TimeSpan.FromSeconds(comp.BurstCooldownModified);
        }

        if (otherInterval > ownInterval)
        {
            var mixed = Timing.CurTime + otherInterval * count;
            if (mixed > next)
                next = mixed;
        }

        if (next > state.NextFire)
            state.NextFire = next;
        return PairTurn.Fired;
    }

    private static TimeSpan PairInterval(GunComponent gun)
    {
        if (gun.SelectedMode == SelectiveFire.Burst && gun.BurstFireRateModified > 0)
        {
            var count = Math.Max(1, gun.ShotsPerBurstModified);
            return TimeSpan.FromSeconds(1f / gun.BurstFireRateModified) +
                   TimeSpan.FromSeconds(gun.BurstCooldownModified) / count;
        }

        return gun.FireRateModified > 0 ? TimeSpan.FromSeconds(1f / gun.FireRateModified) : TimeSpan.Zero;
    }

    protected void ContinueBurst(EntityUid user, Entity<GunComponent> gun)
    {
        var paired = TryComp<PairedGunInputComponent>(user, out var state) && state.BurstGun == gun.Owner;
        if (!paired)
        {
            AttemptShoot(user, gun);
            if (!gun.Comp.BurstActivated && state is { SingleTurn: true } && state.LastGun == gun.Owner &&
                _hands.IsHolding(user, gun.Owner))
            {
                state.NextFire = gun.Comp.NextFire;
                DirtyField(new Entity<PairedGunInputComponent>(user, state).AsNullable(), nameof(PairedGunInputComponent.NextFire));
                if (!state.TriggerHeld)
                    StopShooting(gun);
            }
            return;
        }

        if (!_hands.IsHolding(user, gun.Owner))
            CancelPairBurst(gun);
        else if (!AttemptShoot(user, gun) && gun.Comp.BurstActivated && gun.Comp.NextFire <= Timing.CurTime)
            CancelPairBurst(gun);

        if (gun.Comp.BurstActivated)
            return;

        state!.BurstGun = null;
        if (!state.TriggerHeld)
            StopShooting(gun);
        if (gun.Comp.NextFire > state.NextFire)
            state.NextFire = gun.Comp.NextFire;
        Dirty(user, state);
    }

    private bool ReleasePairInput(EntityUid user)
    {
        if (!TryComp<PairedGunInputComponent>(user, out var state) || !state.TriggerHeld)
            return false;

        state.TriggerHeld = false;
        state.RequiresRelease = false;
        state.RetryAfter = TimeSpan.Zero;
        if (!IsInputBurstActive(user, state))
            state.BurstGun = null;
        Dirty(user, state);

        if (state.SingleTurn)
        {
            if (state.LastGun is {} prior && _hands.IsHolding(user, prior) &&
                TryComp<GunComponent>(prior, out var gun) && !gun.BurstActivated)
                StopShooting((prior, gun));
            return true;
        }

        foreach (var item in _hands.EnumerateHeld(user))
        {
            // The native burst still needs its shot counter to carry the fractional interval.
            if (TryComp<GunComponent>(item, out var gun) && !gun.BurstActivated)
                StopShooting((item, gun));
        }
        return true;
    }

    /// <summary>
    /// Detaches this gun from its prior holder's turn without resetting the shared firing cooldown.
    /// </summary>
    public void OnPairedGunUnequipped(Entity<GunComponent> gun, EntityUid user)
    {
        if (Timing.ApplyingState || !TryComp<PairedGunInputComponent>(user, out var state))
            return;

        // Do not carry a previously accepted trigger counter to the next owner.
        if (state.TriggerHeld && (!state.SingleTurn || !gun.Comp.BurstActivated))
            StopShooting(gun);

        if (state.LastGun != gun.Owner && state.BurstGun != gun.Owner)
            return;

        if (state.LastGun == gun.Owner)
        {
            state.LastGun = null;
            if (state.SingleTurn)
            {
                state.TriggerHeld = false;
                state.RequiresRelease = false;
            }
        }
        if (state.BurstGun == gun.Owner)
        {
            CancelPairBurst(gun);
            state.BurstGun = null;
        }
        Dirty(user, state);
    }

    private void CancelPairBurst(Entity<GunComponent> gun)
    {
        gun.Comp.BurstActivated = false;
        gun.Comp.BurstShotsCount = 0;
        gun.Comp.ShotCounter = 0;
        gun.Comp.ShootCoordinates = null;
        gun.Comp.Target = null;
        DirtyField(gun.AsNullable(), nameof(GunComponent.BurstActivated));
        DirtyField(gun.AsNullable(), nameof(GunComponent.BurstShotsCount));
        DirtyField(gun.AsNullable(), nameof(GunComponent.ShotCounter));
    }
}
