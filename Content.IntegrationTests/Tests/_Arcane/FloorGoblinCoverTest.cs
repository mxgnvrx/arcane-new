using System.Linq;
using System.Numerics;
using Content.Goobstation.Shared.FloorGoblin;
using Content.IntegrationTests.Fixtures;
using Content.Shared.ActionBlocker;
using Content.Shared.Physics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class FloorGoblinCoverTest : GameTest
{
    [Test]
    public async Task CoverRestoresOnlyRemovedHitLayers()
    {
        var map = await Pair.CreateTestMap();
        var definitions = Server.ResolveDependency<ITileDefinitionManager>();
        var covered = new Tile(definitions["FloorSteel"].TileId);
        var exposed = new Tile(definitions["Plating"].TileId);
        const int hitLayers = (int) (CollisionGroup.Opaque | CollisionGroup.BulletImpassable);
        const int firstExtra = (int) CollisionGroup.DoorPassable;
        const int secondExtra = (int) CollisionGroup.InteractImpassable;
        const string hitFixtureId = "fix1";

        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var physics = Server.System<SharedPhysicsSystem>();
            var position = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var goblin = SSpawnAtPosition("MobFloorGoblin", position);
            var attacker = SSpawnAtPosition("MobHuman", position);
            var blocker = Server.System<ActionBlockerSystem>();
            var fixtures = SEntMan.GetComponent<FixturesComponent>(goblin);
            var fixture = fixtures.Fixtures[hitFixtureId];
            var otherLayers = fixtures.Fixtures
                .Where(pair => pair.Key != hitFixtureId)
                .ToDictionary(pair => pair.Key, pair => pair.Value.CollisionLayer);

            void AssertOtherLayers(FixturesComponent component, bool hidden)
            {
                foreach (var (id, layer) in otherLayers)
                    Assert.That(component.Fixtures[id].CollisionLayer, Is.EqualTo(hidden ? layer & ~hitLayers : layer), id);
            }

            var original = fixture.CollisionLayer;
            Assert.That(original & hitLayers, Is.EqualTo(hitLayers));
            physics.SetCollisionLayer(goblin, hitFixtureId, fixture, original | firstExtra, fixtures);

            maps.SetTile(map.Grid, Vector2i.Zero, covered);
            Assert.That(fixture.CollisionLayer, Is.EqualTo((original | firstExtra) & ~hitLayers));
            AssertOtherLayers(fixtures, hidden: true);

            // An independent layer change while hidden must survive restoration.
            physics.SetCollisionLayer(goblin, hitFixtureId, fixture, (fixture.CollisionLayer & ~firstExtra) | secondExtra, fixtures);
            maps.SetTile(map.Grid, Vector2i.Zero, exposed);
            Assert.That(blocker.CanAttack(attacker, goblin), Is.True);
            Assert.That(fixture.CollisionLayer, Is.EqualTo(original | secondExtra));
            AssertOtherLayers(fixtures, hidden: false);

            // Removing the crawling component must not restore a bit already absent on entry.
            var withoutOpaque = (original | secondExtra) & ~(int) CollisionGroup.Opaque;
            physics.SetCollisionLayer(goblin, hitFixtureId, fixture, withoutOpaque, fixtures);
            maps.SetTile(map.Grid, Vector2i.Zero, covered);
            Assert.That(blocker.CanAttack(attacker, goblin), Is.False);
            Assert.That(fixture.CollisionLayer & hitLayers, Is.Zero);
            AssertOtherLayers(fixtures, hidden: true);
            SEntMan.RemoveComponent<CrawlUnderFloorComponent>(goblin);
            Assert.That(fixture.CollisionLayer, Is.EqualTo(withoutOpaque));
            AssertOtherLayers(fixtures, hidden: false);

            // Space is not floor cover, even if the last tile was covered.
            var fleeing = SSpawnAtPosition("MobFloorGoblin", position);
            Assert.That(SEntMan.GetComponent<CrawlUnderFloorComponent>(fleeing).Enabled, Is.True);
            Assert.That(blocker.CanAttack(attacker, fleeing), Is.False);
            var fleeingFixtures = SEntMan.GetComponent<FixturesComponent>(fleeing);
            var fleeingFixture = fleeingFixtures.Fixtures[hitFixtureId];
            Assert.That(fleeingFixture.CollisionLayer & hitLayers, Is.Zero);
            AssertOtherLayers(fleeingFixtures, hidden: true);
            physics.SetCollisionLayer(fleeing, hitFixtureId, fleeingFixture, fleeingFixture.CollisionLayer | firstExtra, fleeingFixtures);
            Server.System<SharedTransformSystem>().SetCoordinates(fleeing, new EntityCoordinates(map.MapUid, new Vector2(5.5f, 5.5f)));
            Assert.That(SEntMan.GetComponent<CrawlUnderFloorComponent>(fleeing).Enabled, Is.False);
            Assert.That(fleeingFixture.CollisionLayer, Is.EqualTo(original | firstExtra));
            AssertOtherLayers(fleeingFixtures, hidden: false);
        });
    }
}
