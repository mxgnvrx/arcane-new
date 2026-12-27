using Content.Shared.Destructible;
using Content.Shared.Disposal.Components;
using Content.Shared.Disposal.Unit;
using Robust.Shared.Containers;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class DisposalDestructionTest : GameTest
{
    [Test]
    public async Task DestructionEjectsContainedEntities()
    {
        var map = await Pair.CreateTestMap();
        EntityUid unit = default, occupant = default, item = default;

        await Server.WaitAssertion(() =>
        {
            unit = SSpawnAtPosition("DisposalUnit", map.GridCoords);
            occupant = SSpawnAtPosition("MobHuman", map.GridCoords);
            item = SSpawnAtPosition("Wrench", map.GridCoords);

            var disposal = SEntMan.System<SharedDisposalUnitSystem>();
            var component = SEntMan.GetComponent<DisposalUnitComponent>(unit);
            Assert.That(disposal.TryInsert((unit, component), occupant, null), Is.True);
            Assert.That(disposal.TryInsert((unit, component), item, null), Is.True);
            Assert.That(component.Container.ContainedEntities, Has.Count.EqualTo(2));

            // Pure destruction is also used by the automatic overkill threshold.
            var destructible = SEntMan.System<SharedDestructibleSystem>();
            Assert.That(destructible.DestroyEntity(unit), Is.True);
            Assert.That(component.Container.ContainedEntities, Is.Empty);
        });

        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            var containers = SEntMan.System<SharedContainerSystem>();
            Assert.That(SEntMan.Deleted(unit), Is.True);
            Assert.That(SEntMan.Deleted(occupant), Is.False);
            Assert.That(SEntMan.Deleted(item), Is.False);
            Assert.That(containers.IsEntityInContainer(occupant), Is.False);
            Assert.That(containers.IsEntityInContainer(item), Is.False);
        });
    }
}
