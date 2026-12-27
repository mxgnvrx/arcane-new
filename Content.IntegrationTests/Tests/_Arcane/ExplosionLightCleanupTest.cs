using Content.Client.Explosion;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Explosion.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class ExplosionLightCleanupTest : GameTest
{
    [Test]
    public async Task RemovingExplosionVisualsAlwaysDisposesItsLight()
    {
        var map = await Pair.CreateTestMap();
        await Client.WaitAssertion(() =>
        {
            var owner = CEntMan.SpawnAttachedTo(null, map.CGridCoords);
            CEntMan.EnsureComponent<ExplosionVisualsComponent>(owner);
            var textures = CEntMan.EnsureComponent<ExplosionVisualsTexturesComponent>(owner);
            var light = CEntMan.SpawnAttachedTo("ExplosionLight", map.CGridCoords);
            textures.LightEntity = light;

            CEntMan.RemoveComponent<ExplosionVisualsComponent>(owner);
            Assert.That(CEntMan.HasComponent<ExplosionVisualsTexturesComponent>(owner), Is.False);
            Assert.That(CEntMan.Deleted(light) || CEntMan.IsQueuedForDeletion(light), Is.True);

            textures = CEntMan.EnsureComponent<ExplosionVisualsTexturesComponent>(owner);
            light = CEntMan.SpawnAttachedTo("ExplosionLight", map.CGridCoords);
            textures.LightEntity = light;
            CEntMan.DeleteEntity(owner);
            Assert.That(CEntMan.Deleted(light) || CEntMan.IsQueuedForDeletion(light), Is.True);
        });
    }
}
