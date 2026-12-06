// Arcane-Start
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Medical;
using Content.Shared.DeviceLinking;
using Content.Shared.UserInterface;
using Content.Trauma.Shared.Genetics.Console;
using Content.Trauma.Shared.Genetics.Mutations;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._Trauma;

public sealed class GeneticsConsoleTest : GameTest
{
    private static readonly EntProtoId Console = "ComputerGeneticsConsole";
    private static readonly EntProtoId Scanner = "MedicalScanner";
    private static readonly EntProtoId Monkey = "MobMonkey";
    private static readonly EntProtoId<MutationComponent> Monkified = "MutationMonkified";

    [Test]
    public async Task AmberGeneticsConsolesReceivePatientsFromMappedScanners()
    {
        await Server.WaitAssertion(() =>
        {
            var loader = Server.System<MapLoaderSystem>();
            var maps = Server.System<SharedMapSystem>();
            var scanner = Server.System<MedicalScannerSystem>();
            var genetics = Server.System<GeneticsConsoleSystem>();
            var options = DeserializationOptions.Default with { InitializeMaps = true };
            Assert.That(loader.TryLoadMap(new ResPath("/Maps/_Trauma/amber.yml"), out var loaded, out _, options), Is.True);
            var mapId = loaded!.Value.Comp.MapId;
            try
            {
                var count = 0;
                var consoles = SEntMan.EntityQueryEnumerator<GeneticsConsoleComponent, GeneticsScannerComponent, TransformComponent>();
                while (consoles.MoveNext(out var console, out _, out var component, out var transform))
                {
                    if (transform.MapID != mapId || component.Scanner is not { } scannerUid)
                        continue;

                    count++;
                    var patient = SSpawnAtPosition(Monkey, transform.Coordinates);
                    scanner.InsertBody(scannerUid, patient, null);
                    Assert.That(genetics.GetScannedMob(console), Is.EqualTo(patient));
                    scanner.EjectBody(scannerUid, null);
                    Assert.That(genetics.GetScannedMob(console), Is.Null);
                }

                Assert.That(count, Is.EqualTo(2));
            }
            finally
            {
                maps.DeleteMap(mapId);
            }
        });
    }

    [Test]
    public async Task EmptyScannerDoesNotClearAnotherConsolesGenome()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var link = Server.System<SharedDeviceLinkSystem>();
            var scanner = Server.System<MedicalScannerSystem>();
            var genome = Server.System<ScannedGenomeSystem>();
            var mutations = Server.System<MutationSystem>();
            var ui = Server.System<SharedUserInterfaceSystem>();
            var occupiedConsole = SSpawnAtPosition(Console, map.GridCoords);
            var occupiedScanner = SSpawnAtPosition(Scanner, map.GridCoords);
            var otherConsole = SSpawnAtPosition(Console, map.GridCoords);
            var otherScanner = SSpawnAtPosition(Scanner, map.GridCoords);
            var monkey = SSpawnAtPosition(Monkey, map.GridCoords);
            var otherMonkey = SSpawnAtPosition(Monkey, map.GridCoords);

            Assert.That(link.ToggleLink(null, occupiedConsole, occupiedScanner, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(link.ToggleLink(null, otherConsole, otherScanner, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            genome.ScanGenome(monkey);
            scanner.InsertBody(occupiedScanner, monkey, null);
            Assert.That(ui.TryGetUiState<GeneticsConsoleState>(occupiedConsole, GeneticsConsoleUiKey.Key, out var occupiedState), Is.True);
            Assert.That(mutations.GetRoundData(Monkified), Is.Not.Null);
            var number = mutations.GetRoundData(Monkified)!.Number;
            Assert.That(occupiedState!.Sequences.Select(sequence => sequence.Number), Does.Contain(number));

            scanner.InsertBody(otherScanner, otherMonkey, null);
            scanner.EjectBody(otherScanner, null);

            Assert.That(ui.TryGetUiState<GeneticsConsoleState>(otherConsole, GeneticsConsoleUiKey.Key, out var emptyState), Is.True);
            Assert.That(emptyState!.Sequences, Is.Empty);
            Assert.That(occupiedState.Sequences.Select(sequence => sequence.Number), Does.Contain(number));
        });
    }

    [Test]
    public async Task ClientOpeningConsolePreservesServerGenome()
    {
        var map = await Pair.CreateTestMap();
        var previous = ServerSession!.AttachedEntity;
        var console = NetEntity.Invalid;
        var observer = NetEntity.Invalid;
        var number = 0;
        try
        {
            await Server.WaitAssertion(() =>
            {
                var player = SSpawnAtPosition(Monkey, map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(ServerSession, player, out _, true);
                observer = SEntMan.GetNetEntity(player);
                var machine = SSpawnAtPosition(Console, map.GridCoords);
                console = SEntMan.GetNetEntity(machine);
                var scanner = SSpawnAtPosition(Scanner, map.GridCoords);
                var patient = SSpawnAtPosition(Monkey, map.GridCoords);
                Assert.That(Server.System<SharedDeviceLinkSystem>().ToggleLink(null, machine, scanner, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
                Server.System<ScannedGenomeSystem>().ScanGenome(patient);
                Server.System<MedicalScannerSystem>().InsertBody(scanner, patient, null);
                number = Server.System<MutationSystem>().GetRoundData(Monkified)!.Number;
            });
            await Pair.RunTicksSync(30);

            await Client.WaitAssertion(() =>
            {
                var uid = CEntMan.GetEntity(console);
                var ui = Client.System<SharedUserInterfaceSystem>();
                Assert.That(ui.TryGetUiState<GeneticsConsoleState>(uid, GeneticsConsoleUiKey.Key, out var received), Is.True);
                Assert.That(received!.Sequences.Select(sequence => sequence.Number), Does.Contain(number));

                var opened = new AfterActivatableUIOpenEvent(CEntMan.GetEntity(observer));
                CEntMan.EventBus.RaiseLocalEvent(uid, opened);

                Assert.That(ui.TryGetUiState<GeneticsConsoleState>(uid, GeneticsConsoleUiKey.Key, out var afterOpen), Is.True);
                Assert.That(afterOpen!.Sequences.Select(sequence => sequence.Number), Does.Contain(number));
            });
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, previous));
        }
    }
}
// Arcane-End
