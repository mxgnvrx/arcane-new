// Arcane-Start
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Medical;
using Content.Server.Medical.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Tag;
using Content.Shared.UserInterface;
using Content.Trauma.Shared.Genetics.Console;
using Content.Trauma.Shared.Genetics.Mutations;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Content.Server.Cloning.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Trauma.Client.Genetics.UI;
using Content.Trauma.Shared.Genetics;
using NUnit.Framework.Interfaces;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace Content.IntegrationTests.Tests._Trauma;

public sealed class GeneticsConsoleTest : GameTest
{
    private static readonly EntProtoId Console = "ComputerGeneticsConsole";
    private static readonly EntProtoId Scanner = "MedicalScanner";
    private static readonly EntProtoId Monkey = "MobMonkey";
    private static readonly EntProtoId<MutationComponent> Monkified = "MutationMonkified";
    private static readonly ProtoId<TagPrototype> InstantDoAfters = "InstantDoAfters";

    [TestPrototypes]
    private const string ConsoleWithInstantEnzymeCooldown = """
- type: entity
  id: TestGeneticsConsoleImmediateEnzymeCooldown
  parent: ComputerGeneticsConsole
  components:
  - type: GeneticsConsoleEnzymes
    applyDelay: 0
""";

    public override async Task DoTeardown()
    {
        var result = TestContext.CurrentContext.Result;
        if (result.Outcome.Status == TestStatus.Failed)
            TestContext.Out.WriteLine($"{result.Message}{Environment.NewLine}{result.StackTrace}");

        await base.DoTeardown();
    }

    [Test]
    public async Task AmberGeneticsConsolesReceivePatientsFromMappedScanners()
    {
        await Server.WaitAssertion(() =>
        {
            var loader = Server.System<MapLoaderSystem>();
            var maps = Server.System<SharedMapSystem>();
            var scanner = Server.System<MedicalScannerSystem>();
            var genetics = Server.System<GeneticsConsoleSystem>();
            var xform = Server.System<SharedTransformSystem>();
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
                    Assert.That(SEntMan.GetComponent<MedicalScannerComponent>(scannerUid).ConnectedConsole, Is.EqualTo(console));

                    // Pre-insertion unanchor/re-anchor must notify the console because the mapped link is restored at startup.
                    Assert.That(xform.Unanchor(scannerUid), Is.False);
                    Assert.That(component.Scanner, Is.Null);
                    Assert.That(xform.AnchorEntity(scannerUid), Is.True);
                    Assert.That(component.Scanner, Is.EqualTo(scannerUid));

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

    [Test]
    public async Task ClientWindowUpdatesEnzymeButtonAndStatusAfterPatientAndScannerChange()
    {
        var map = await Pair.CreateTestMap();
        var previous = ServerSession!.AttachedEntity;
        EntityUid actor = default, console = default, scanner = default;
        try
        {
            await Server.WaitAssertion(() =>
            {
                actor = SSpawnAtPosition(Monkey, map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(ServerSession, actor, out _, true);
                console = SSpawnAtPosition("TestGeneticsConsoleImmediateEnzymeCooldown", map.GridCoords);
                scanner = SSpawnAtPosition(Scanner, map.GridCoords);
                var patient = SSpawnAtPosition(Monkey, map.GridCoords);

                InsertEnzymeDisk(console, map.GridCoords);
                Assert.That(Server.System<SharedDeviceLinkSystem>()
                    .ToggleLink(null, console, scanner, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
                Server.System<ScannedGenomeSystem>().ScanGenome(patient);
                Server.System<MedicalScannerSystem>().InsertBody(scanner, patient, null);
            });
            await Pair.RunTicksSync(30);
            await Server.WaitAssertion(() => Assert.That(Server.System<SharedUserInterfaceSystem>()
                .TryOpenUi(console, GeneticsConsoleUiKey.Key, actor), Is.True));
            await Pair.RunTicksSync(30);
            await Client.WaitAssertion(() => Assert.That(ApplyButton().Disabled, Is.False));

            await Server.WaitPost(() => Server.System<MedicalScannerSystem>().EjectBody(scanner, null));
            await Pair.RunTicksSync(10);
            await Client.WaitAssertion(() => Assert.That(ApplyButton().Disabled, Is.True));

            await Server.WaitPost(() => Server.System<MedicalScannerSystem>()
                .InsertBody(scanner, SSpawnAtPosition(Monkey, map.GridCoords), null));
            await Pair.RunTicksSync(10);
            await Client.WaitAssertion(() => Assert.That(ApplyButton().Disabled, Is.True));

            await Server.WaitPost(() => Server.System<SharedTransformSystem>().Unanchor(scanner));
            await Pair.RunTicksSync(10);
            await Client.WaitAssertion(() =>
            {
                var status = Window().FindControl<Label>("MobStatus");
                Assert.That(status.Text, Is.EqualTo(Loc.GetString("genetics-console-no-scanner")));
                Window().Close();
            });
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, previous));
        }

        GeneticsConsoleWindow Window() => Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children
            .OfType<GeneticsConsoleWindow>().Single(window => window.IsOpen);

        Button ApplyButton() => Window().FindControl<GeneticEnzymes>("Enzymes").FindControl<Button>("ApplyButton");
    }

    [Test]
    public async Task SequenceSelectionFollowsTheMutationAndCanBeToggledOff()
    {
        var first = new SequenceState("A", "A", 10, MutationRarity.Common, null);
        var second = new SequenceState("C", "C", 20, MutationRarity.Common, null);
        var third = new SequenceState("G", "G", 30, MutationRarity.Common, null);
        SequenceButtons sequences = null!;
        Button selected = null!;

        await Client.WaitAssertion(() =>
        {
            sequences = new SequenceButtons();
            sequences.SetStates([first, second]);
            sequences.UpdateSequences();
            selected = ButtonAt(1);
        });
        await Click(selected);
        await Client.WaitAssertion(() =>
        {
            Assert.That(sequences.Index, Is.EqualTo(1U));
            sequences.SetStates([second, first]);
            sequences.UpdateSequences();
            Assert.That(sequences.Index, Is.EqualTo(0U));
            selected = ButtonAt(0);
            Assert.That(selected.Pressed, Is.True);
        });

        await Click(selected);
        await Client.WaitAssertion(() =>
        {
            Assert.That(sequences.Index, Is.Null);
            Assert.That(selected.Pressed, Is.False);
        });

        await Click(selected);
        await Client.WaitAssertion(() =>
        {
            Assert.That(sequences.Index, Is.EqualTo(0U));
            sequences.SetStates([third, first]);
            sequences.UpdateSequences();
            Assert.That(sequences.Index, Is.Null);
            Assert.That(ButtonAt(0).Pressed, Is.False);
        });

        Button ButtonAt(int index)
        {
            var button = sequences.FindControl<GridContainer>("Buttons").Children.OfType<Button>().ElementAt(index);
            button.Mode = BaseButton.ActionMode.Press;
            return button;
        }

        async Task Click(Button button)
        {
            await Client.DoGuiEvent(button, new GUIBoundKeyEventArgs(
                EngineKeyFunctions.UIClick, BoundKeyState.Down, default, default, default, default));
            await Client.DoGuiEvent(button, new GUIBoundKeyEventArgs(
                EngineKeyFunctions.UIClick, BoundKeyState.Up, default, default, default, default));
        }
    }

    [Test]
    public async Task ScannerDisconnectUnanchorAndRelinkSyncOccupant()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var link = Server.System<SharedDeviceLinkSystem>();
            var scanner = Server.System<MedicalScannerSystem>();
            var genetics = Server.System<GeneticsConsoleSystem>();
            var genome = Server.System<ScannedGenomeSystem>();
            var mutations = Server.System<MutationSystem>();
            var ui = Server.System<SharedUserInterfaceSystem>();
            var xform = Server.System<SharedTransformSystem>();

            var consoleA = SSpawnAtPosition(Console, map.GridCoords);
            var consoleB = SSpawnAtPosition(Console, map.GridCoords);
            var scannerUid = SSpawnAtPosition(Scanner, map.GridCoords);
            var emptyScanner = SSpawnAtPosition(Scanner, map.GridCoords);
            var patient = SSpawnAtPosition(Monkey, map.GridCoords);
            genome.ScanGenome(patient);
            var number = mutations.GetRoundData(Monkified)!.Number;

            // Linking an already-occupied scanner syncs its occupant and sequences immediately.
            scanner.InsertBody(scannerUid, patient, null);
            Assert.That(link.ToggleLink(null, consoleA, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(genetics.GetScannedMob(consoleA), Is.EqualTo(patient));
            Assert.That(ui.TryGetUiState<GeneticsConsoleState>(consoleA, GeneticsConsoleUiKey.Key, out var state), Is.True);
            Assert.That(state!.Sequences.Select(s => s.Number), Does.Contain(number));

            // Unanchoring clears Scanner, ScannedMob, and UI sequences; re-anchoring restores them.
            Assert.That(xform.Unanchor(scannerUid), Is.False);
            Assert.That(SEntMan.GetComponent<GeneticsScannerComponent>(consoleA).Scanner, Is.Null);
            Assert.That(genetics.GetScannedMob(consoleA), Is.Null);
            Assert.That(ui.TryGetUiState<GeneticsConsoleState>(consoleA, GeneticsConsoleUiKey.Key, out var unanchoredState), Is.True);
            Assert.That(unanchoredState!.Sequences, Is.Empty);

            Assert.That(xform.AnchorEntity(scannerUid), Is.True);
            Assert.That(SEntMan.GetComponent<GeneticsScannerComponent>(consoleA).Scanner, Is.EqualTo(scannerUid));
            Assert.That(genetics.GetScannedMob(consoleA), Is.EqualTo(patient));
            Assert.That(ui.TryGetUiState<GeneticsConsoleState>(consoleA, GeneticsConsoleUiKey.Key, out var reanchoredState), Is.True);
            Assert.That(reanchoredState!.Sequences.Select(s => s.Number), Does.Contain(number));

            // Relinking the scanner to consoleB disconnects consoleA and syncs consoleB;
            // later unlinking consoleA's stale device link must not disconnect consoleB.
            Assert.That(link.ToggleLink(null, consoleB, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(SEntMan.GetComponent<GeneticsScannerComponent>(consoleA).Scanner, Is.Null);
            Assert.That(genetics.GetScannedMob(consoleA), Is.Null);
            Assert.That(SEntMan.GetComponent<GeneticsScannerComponent>(consoleB).Scanner, Is.EqualTo(scannerUid));
            Assert.That(genetics.GetScannedMob(consoleB), Is.EqualTo(patient));

            Assert.That(link.ToggleLink(null, consoleA, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(SEntMan.GetComponent<GeneticsScannerComponent>(consoleB).Scanner, Is.EqualTo(scannerUid));
            Assert.That(genetics.GetScannedMob(consoleB), Is.EqualTo(patient));

            // Unlinking an occupied scanner clears ScannedMob so linking an empty scanner does not leak the old occupant.
            Assert.That(link.ToggleLink(null, consoleB, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(genetics.GetScannedMob(consoleB), Is.Null);
            scanner.EjectBody(scannerUid, null);
            Assert.That(link.ToggleLink(null, consoleB, emptyScanner, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(genetics.GetScannedMob(consoleB), Is.Null);
        });
    }

    [Test]
    public async Task ReassigningOccupiedScannerBetweenGeneticsAndCloningClearsPreviousConsole()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var link = Server.System<SharedDeviceLinkSystem>();
            var scanner = Server.System<MedicalScannerSystem>();
            var genetics = Server.System<GeneticsConsoleSystem>();
            var console = SSpawnAtPosition(Console, map.GridCoords);
            var cloningConsole = SSpawnAtPosition("ComputerCloningConsole", map.GridCoords);
            var scannerUid = SSpawnAtPosition(Scanner, map.GridCoords);
            var patient = SSpawnAtPosition(Monkey, map.GridCoords);
            var cloning = SEntMan.GetComponent<CloningConsoleComponent>(cloningConsole);

            Assert.That(link.ToggleLink(null, console, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            scanner.InsertBody(scannerUid, patient, null);
            Assert.That(genetics.GetScannedMob(console), Is.EqualTo(patient));

            Assert.That(link.ToggleLink(null, cloningConsole, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(genetics.GetScannedMob(console), Is.Null);
            Assert.That(cloning.GeneticScanner, Is.EqualTo(scannerUid));

            Assert.That(link.ToggleLink(null, console, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(link.ToggleLink(null, console, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            Assert.That(genetics.GetScannedMob(console), Is.EqualTo(patient));
            Assert.That(cloning.GeneticScanner, Is.Null);
        });
    }

    [Test]
    public async Task InstantScanAndEnzymeApplicationClearBusy()
    {
        var map = await Pair.CreateTestMap();
        var console = EntityUid.Invalid;
        var scannerUid = EntityUid.Invalid;
        var user = EntityUid.Invalid;
        var patient = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var link = Server.System<SharedDeviceLinkSystem>();
            var scanner = Server.System<MedicalScannerSystem>();
            var power = Server.System<SharedPowerReceiverSystem>();

            console = SSpawnAtPosition("TestGeneticsConsoleImmediateEnzymeCooldown", map.GridCoords);
            scannerUid = SSpawnAtPosition(Scanner, map.GridCoords);
            user = SSpawnAtPosition(Monkey, map.GridCoords);
            patient = SSpawnAtPosition(Monkey, map.GridCoords);

            power.SetNeedsPower(console, false);
            Assert.That(Server.System<TagSystem>().AddTag(user, InstantDoAfters), Is.True);
            InsertEnzymeDisk(console, map.GridCoords);
            Assert.That(link.ToggleLink(null, console, scannerUid, "MedicalScannerSender", "MedicalScannerReceiver"), Is.True);
            scanner.InsertBody(scannerUid, patient, null);
        });
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            var power = Server.System<SharedPowerReceiverSystem>();
            var genome = Server.System<ScannedGenomeSystem>();
            var mutations = Server.System<MutationSystem>();
            var ui = Server.System<SharedUserInterfaceSystem>();
            var scannerComp = SEntMan.GetComponent<GeneticsScannerComponent>(console);

            Assert.That(power.IsPowered(console), Is.True);

            SEntMan.EventBus.RaiseLocalEvent(console, new GeneticsConsoleScanMessage
            {
                Actor = user,
                UiKey = GeneticsConsoleUiKey.Key
            });

            Assert.That(genome.IsScanned(patient), Is.True);
            Assert.That(scannerComp.Busy, Is.False);
            Assert.That(ui.TryGetUiState<GeneticsConsoleState>(console, GeneticsConsoleUiKey.Key, out var state), Is.True);
            var number = mutations.GetRoundData(Monkified)!.Number;
            Assert.That(state!.Sequences.Select(s => s.Number), Does.Contain(number));

            SEntMan.EventBus.RaiseLocalEvent(console, new GeneticsConsoleApplyEnzymesMessage
            {
                Actor = user,
                UiKey = GeneticsConsoleUiKey.Key
            });

            Assert.That(scannerComp.Busy, Is.False);
            // Lab monkeys retain their specimen suffix when their name changes.
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(patient).EntityName, Does.StartWith("Donor"));
        });
    }

    private void InsertEnzymeDisk(EntityUid console, EntityCoordinates coordinates)
    {
        var disk = SSpawnAtPosition("GeneticsDisk", coordinates);
        var slots = Server.System<ItemSlotsSystem>();
        Assert.That(slots.TryGetSlot(console, "genetics_disk", out var slot), Is.True);
        Assert.That(slots.TryInsert(console, slot!, disk, null), Is.True);
        Server.System<GeneticsDiskSystem>().SetEnzymes(
            (disk, SEntMan.GetComponent<GeneticsDiskComponent>(disk)),
            new UniqueEnzymes("Donor", null, null, null, null, null));
    }
}
// Arcane-End
