// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Emoting;
using Content.Goobstation.Common.Weapons.MeleeDash;
using Content.Shared.Emoting;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Standing;
using Content.Shared.Throwing;
using Content.Shared.Timing.Components;
using Content.Shared.Timing.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
// Arcane-Start
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
// Arcane-End

namespace Content.Goobstation.Shared.Weapons.MeleeDash;

public sealed partial class MeleeDashSystem : EntitySystem
{
    [Dependency] private UseDelaySystem _useDelay = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private SharedAnimatedEmotesSystem _animatedEmotes = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    // Arcane-Start
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    // Arcane-End

    private const int DashCollisionLayer = (int) CollisionGroup.MidImpassable;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DashingComponent, LandEvent>(OnLand);
        SubscribeLocalEvent<DashingComponent, StopThrowEvent>(OnStopThrow);
        SubscribeLocalEvent<DashingComponent, StartCollideEvent>(OnCollide);
        SubscribeAllEvent<MeleeDashEvent>(OnDash);
    }

    private void OnCollide(Entity<DashingComponent> ent, ref StartCollideEvent args)
    {
        var (uid, comp) = ent;

        if (!TryComp(uid, out ActorComponent? actor))
            return;

        if (!TryComp(comp.Weapon, out MeleeWeaponComponent? melee))
            return;

        if (comp.HitEntities.Contains(args.OtherEntity))
            return;

        if (!HasComp<MobStateComponent>(args.OtherEntity))
            return;

        if (!_hands.IsHolding(ent.Owner, ent.Comp.Weapon) && ent.Owner != ent.Comp.Weapon)
            return;

        comp.HitEntities.Add(args.OtherEntity);
        Dirty(ent);

        var ev = new LightAttackEvent(GetNetEntity(args.OtherEntity),
            GetNetEntity(comp.Weapon.Value),
            GetNetCoordinates(Transform(args.OtherEntity).Coordinates));
        _melee.DoLightAttack(uid, ev, comp.Weapon.Value, melee, actor.PlayerSession);
    }

    private void OnStopThrow(Entity<DashingComponent> ent, ref StopThrowEvent args)
    {
        StopDash(ent);
    }

    private void OnLand(Entity<DashingComponent> ent, ref LandEvent args)
    {
        StopDash(ent);
    }

    private void StopDash(Entity<DashingComponent> ent)
    {
        var (uid, comp) = ent;

        if (TryComp(uid, out FixturesComponent? fixtureComponent))
        {
            foreach (var key in comp.ChangedFixtures)
            {
                if (!fixtureComponent.Fixtures.TryGetValue(key, out var fixture))
                    continue;

                _physics.SetCollisionMask(uid,
                    key,
                    fixture,
                    fixture.CollisionMask | DashCollisionLayer,
                    fixtureComponent);
            }
        }

        RemCompDeferred(uid, comp);
    }

    private void OnDash(MeleeDashEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not {} user ||
            TerminatingOrDeleted(user) || // Arcane
            _standing.IsDown(user) ||
            _container.IsEntityInContainer(user))
            return;

        // Arcane-Edit-Start: Resolve the selected melee weapon rather than trust the request.
        if (!_combat.IsInCombatMode(user) ||
            !_melee.TryGetWeapon(user, out var weapon, out var melee) ||
            TerminatingOrDeleted(weapon) ||
            GetNetEntity(weapon) != msg.Weapon ||
            // Arcane-Edit-End
            !_hands.IsHolding(user, weapon) && user != weapon ||
            !TryComp(weapon, out MeleeDashComponent? dash) ||
            !TryComp(weapon, out UseDelayComponent? delay) || _useDelay.IsDelayed((weapon, delay)) || // Arcane-Edit: Use-delay gate > also require CanAttack
            !_blocker.CanAttack(user, weapon: (weapon, melee))) // Arcane
            return;

        // Arcane-Edit-Start
        var requestedLength = msg.Direction.Length();
        var length = MathF.Min(requestedLength, dash.MaxDashLength);
        if (!float.IsFinite(requestedLength) || !float.IsFinite(length) || length <= 0f)
        // Arcane-Edit-End
            return;
        var dir = msg.Direction.Normalized() * length;

        _useDelay.TryResetDelay((weapon, delay));

        var dashing = EnsureComp<DashingComponent>(user);

        if (TryComp(user, out FixturesComponent? fixtureComponent))
        {
            foreach (var (key, fixture) in fixtureComponent.Fixtures)
            {
                if ((fixture.CollisionMask & DashCollisionLayer) == 0)
                    continue;

                dashing.ChangedFixtures.Add(key);
                _physics.SetCollisionMask(user,
                    key,
                    fixture,
                    fixture.CollisionMask & ~DashCollisionLayer,
                    manager: fixtureComponent);
            }
        }

        dashing.Weapon = weapon;
        Dirty(user, dashing);

        _throwing.TryThrow(user, dir, dash.DashForce, null, 0f, null, false, false, false, false, false);
        _audio.PlayPredicted(dash.DashSound, user, user);

        if (dash.EmoteOnDash is {} emote)
            _animatedEmotes.PlayEmoteAnimation(user, emote);
    }
}
