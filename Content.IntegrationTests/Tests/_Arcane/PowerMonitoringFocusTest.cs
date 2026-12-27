using Content.Shared.Power;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Arcane;

[TestFixture]
public sealed class PowerMonitoringFocusTest : GameTest
{
    [Test]
    public async Task FocusStaysOnTheConsoleGrid()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var otherGrid = maps.CreateGridEntity(map.MapId);
            Server.System<SharedTransformSystem>().SetWorldPosition(
                (otherGrid.Owner, SComp<TransformComponent>(otherGrid.Owner)), new Vector2(4, 0));
            maps.SetTile(otherGrid.Owner, otherGrid.Comp, Vector2i.Zero, map.Tile.Tile);

            var console = SSpawnAtPosition("ComputerPowerMonitoring", map.GridCoords);
            var local = SSpawnAtPosition("GeneratorBasic", map.GridCoords);
            var remote = SSpawnAtPosition("GeneratorBasic", new EntityCoordinates(otherGrid.Owner, 0, 0));
            var component = SComp<PowerMonitoringConsoleComponent>(console);
            Assert.That(SComp<TransformComponent>(local).Anchored, Is.True);
            Assert.That(SComp<TransformComponent>(remote).Anchored, Is.True);
            Assert.That(SComp<TransformComponent>(local).GridUid, Is.EqualTo(map.Grid.Owner));
            Assert.That(SComp<TransformComponent>(remote).GridUid, Is.EqualTo(otherGrid.Owner));

            SEntMan.EventBus.RaiseLocalEvent(console, new PowerMonitoringConsoleMessage(SEntMan.GetNetEntity(local), PowerMonitoringConsoleGroup.Generator));
            Assert.That(component.Focus, Is.EqualTo(local));

            // Switching tabs can retain the selected device from another group.
            SEntMan.EventBus.RaiseLocalEvent(console, new PowerMonitoringConsoleMessage(SEntMan.GetNetEntity(local), PowerMonitoringConsoleGroup.Consumer));
            Assert.That(component.Focus, Is.EqualTo(local));
            Assert.That(component.FocusGroup, Is.EqualTo(PowerMonitoringConsoleGroup.Consumer));

            SEntMan.EventBus.RaiseLocalEvent(console, new PowerMonitoringConsoleMessage(SEntMan.GetNetEntity(remote), PowerMonitoringConsoleGroup.Generator));
            Assert.That(component.Focus, Is.Null);
        });
    }
}
