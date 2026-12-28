#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.StatusEffectNew;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private EntityUid FindOccupationGuard(MalfAiOccupation occupation)
    {
        var query = SEntMan.EntityQueryEnumerator<MalfAiOccupationGuardComponent>();
        var guards = new List<EntityUid>();
        while (query.MoveNext(out var uid, out var guard))
        {
            if (guard.Occupation == occupation)
                guards.Add(uid);
        }

        Assert.That(guards, Has.Count.EqualTo(1));
        return guards[0];
    }

    private float OccupationStaminaDamage(EntityUid uid) => SComp<StaminaComponent>(uid).StaminaDamage;

    [Test]
    public async Task OccupationGuardUnownedPrototypeIsInertForOrdinaryAi()
    {
        await StartStation();
        EntityUid guard = default, crew = default;
        await Server.WaitAssertion(() =>
        {
            guard = SpawnAtCenter("MalfAiOccupationGuard");
            crew = SEntMan.SpawnAttachedTo("MobHuman", _center.Offset(new Vector2(1, 0)));
            Assert.That(SComp<MalfAiOccupationGuardComponent>(guard).Occupation, Is.Null);
            Assert.That(SComp<FixturesComponent>(guard).Fixtures.Values.Any(f => f.Hard), Is.False);
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.False);
        });
        await RunSeconds(12);
        await Server.WaitAssertion(() =>
        {
            Assert.That(OccupationStaminaDamage(crew), Is.Zero);
            Assert.That(SEntMan.System<StatusEffectsSystem>().HasStatusEffect(crew,
                MalfAiRuleSystem.OccupationSlowProto), Is.False);
            Assert.That(SEntMan.EntityExists(guard), Is.True);
        });
    }

    [Test]
    public async Task OccupationGuardWarnsPulsesAndCanBeDisabledByEngineer()
    {
        var sector = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(sector.Apc);
        EntityUid guard = default, engineer = default, unrelated = default;
        await Server.WaitAssertion(() =>
        {
            guard = FindOccupationGuard(occupation);
            var marker = SComp<MalfAiOccupationGuardComponent>(guard);
            Assert.That(marker.PulseAt, Is.Not.Null, "The first warning should precede the pulse.");
            Assert.That(SComp<FixturesComponent>(guard).Fixtures.Values.Any(f => f.Hard), Is.False);
            Assert.That(SComp<TransformComponent>(guard).GridUid, Is.EqualTo(occupation.Grid));
            var position = SComp<TransformComponent>(guard).Coordinates;
            engineer = SEntMan.SpawnAttachedTo("MobHuman", position);
            Assert.That(OccupationStaminaDamage(engineer), Is.Zero);
            unrelated = SEntMan.SpawnAttachedTo("MalfAiOccupationGuard", _center);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(OccupationStaminaDamage(engineer), Is.Positive);
            Assert.That(SEntMan.System<StatusEffectsSystem>().HasStatusEffect(engineer,
                MalfAiRuleSystem.OccupationSlowProto), Is.True);
            var tool = SEntMan.SpawnAttachedTo("Multitool", SComp<TransformComponent>(engineer).Coordinates);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(engineer, tool), Is.True);
            var verbs = SEntMan.System<SharedVerbSystem>();
            var verb = verbs.GetLocalVerbs(guard, engineer, typeof(AlternativeVerb))
                .Single(v => v.Text == Loc.GetString("malf-ai-occupation-guard-disable"));
            verbs.ExecuteVerb(verb, engineer, guard);
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(guard), Is.False);
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
            Assert.That(occupation.Active, Is.True);
            Assert.That(SEntMan.EntityExists(unrelated), Is.True, "Cleanup must not delete an unowned prototype.");
            Assert.That(SEntMan.System<StatusEffectsSystem>().HasStatusEffect(engineer,
                MalfAiRuleSystem.OccupationSlowProto), Is.False);
        });
        await RunSeconds(11);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityQuery<MalfAiOccupationGuardComponent>().Any(g => g.Occupation == occupation), Is.False);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(unrelated), Is.True));
    }

    [Test]
    public async Task BreakingTheGuardClearsItsPulseButDoesNotReleaseTheRelay()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        EntityUid guard = default, user = default, wrench = default;
        await Server.WaitAssertion(() =>
        {
            guard = FindOccupationGuard(occupation);
            var position = SComp<TransformComponent>(guard).Coordinates;
            user = SEntMan.SpawnAttachedTo("MobHuman", position);
            wrench = SEntMan.SpawnAttachedTo("Wrench", position);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, wrench), Is.True);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(user, true);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<StatusEffectsSystem>().HasStatusEffect(user,
                MalfAiRuleSystem.OccupationSlowProto), Is.True);
            var melee = SEntMan.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.AttemptLightAttack(user, wrench, SComp<MeleeWeaponComponent>(wrench), guard), Is.True);
            var damage = SEntMan.System<DamageableSystem>();
            Assert.That(damage.GetTotalDamage(guard).Float(), Is.Positive);
            damage.ChangeDamage(guard, new DamageSpecifier { DamageDict = { ["Blunt"] = 50 } });
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(guard), Is.True);
            Assert.That(SEntMan.System<StatusEffectsSystem>().HasStatusEffect(user,
                MalfAiRuleSystem.OccupationSlowProto), Is.False);
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);
        });
    }

    [Test]
    public async Task OccupationGuardIgnoresNearbyForeignGridAndBreakerEndsOwnGuard()
    {
        var sector = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(sector.Apc);
        EntityUid guard = default, local = default, remote = default, foreign = default;
        await Server.WaitAssertion(() =>
        {
            guard = FindOccupationGuard(occupation);
            var origin = SComp<TransformComponent>(guard);
            local = SEntMan.SpawnAttachedTo("MobHuman", origin.Coordinates);
            var transform = SEntMan.System<SharedTransformSystem>();
            var maps = SEntMan.System<SharedMapSystem>();
            // A foreign grid cannot overlap our floor: the transform system will
            // legitimately reparent an ordinary mob to the station on the next tick.
            // Clear a vacant 2x2 pocket and center a one-tile independent grid inside it,
            // preserving half a tile of separation while remaining within the pulse.
            Entity<MapGridComponent> stationGrid = (occupation.Grid, SComp<MapGridComponent>(occupation.Grid));
            var guardTile = maps.LocalToTile(occupation.Grid, stationGrid.Comp, origin.Coordinates);
            Vector2i[] directions = [new(0, -1), new(0, 1), new(-1, 0), new(1, 0)];
            Vector2i[]? pocket = null;
            foreach (var direction in directions)
            {
                var perpendicular = new Vector2i(-direction.Y, direction.X);
                var near = guardTile + direction * 2;
                Vector2i[] candidate = [near, near + direction, near + perpendicular, near + direction + perpendicular];
                var occupants = new List<EntityUid>();
                foreach (var tile in candidate)
                    maps.GetAnchoredEntities(stationGrid, tile, occupants);
                if (occupants.Count != 0)
                    continue;
                pocket = candidate;
                break;
            }
            Assert.That(pocket, Is.Not.Null, "A vacant nearby pocket is required for a genuinely adjacent grid.");
            foreach (var tile in pocket!)
            {
                if (maps.TryGetTileRef(stationGrid.Owner, stationGrid.Comp, tile, out var existing) && !existing.Tile.IsEmpty)
                    maps.SetTile(stationGrid, tile, Tile.Empty);
            }
            var center = new Vector2((float) pocket!.Average(tile => tile.X) + 0.5f,
                (float) pocket!.Average(tile => tile.Y) + 0.5f);
            var world = transform.ToMapCoordinates(new EntityCoordinates(stationGrid.Owner, center)).Position;
            var foreignGrid = maps.CreateGridEntity(origin.MapID);
            foreign = foreignGrid.Owner;
            transform.SetWorldPosition(foreign, world - new Vector2(0.5f, 0.5f));
            maps.SetTile(foreignGrid, Vector2i.Zero, maps.GetTileRef(stationGrid, origin.Coordinates).Tile);
            remote = SEntMan.SpawnAttachedTo("MobHuman", new EntityCoordinates(foreign, 0.5f, 0.5f));
            Assert.That(SComp<TransformComponent>(remote).GridUid, Is.EqualTo(foreign));
            Assert.That((transform.GetWorldPosition(remote) - transform.GetWorldPosition(guard)).Length(),
                Is.LessThan(MalfAiRuleSystem.OccupationGuardRadius));
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(OccupationStaminaDamage(local), Is.Positive);
            Assert.That(SComp<TransformComponent>(remote).GridUid, Is.EqualTo(foreign));
            var transform = SEntMan.System<SharedTransformSystem>();
            Assert.That((transform.GetWorldPosition(remote) - transform.GetWorldPosition(guard)).Length(),
                Is.LessThan(MalfAiRuleSystem.OccupationGuardRadius));
            Assert.That(OccupationStaminaDamage(remote), Is.Zero);
            Assert.That(SEntMan.System<StatusEffectsSystem>().HasStatusEffect(remote,
                MalfAiRuleSystem.OccupationSlowProto), Is.False);
            Assert.That(SEntMan.System<StatusEffectsSystem>().HasStatusEffect(local,
                MalfAiRuleSystem.OccupationSlowProto), Is.True);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(sector.Apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(guard), Is.False);
            Assert.That(SEntMan.System<StatusEffectsSystem>().HasStatusEffect(local,
                MalfAiRuleSystem.OccupationSlowProto), Is.False, "Our slow is removed, not other status effects.");
            Assert.That(SEntMan.EntityExists(remote), Is.True);
        });
    }
}
