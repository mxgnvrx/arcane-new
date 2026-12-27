#nullable enable
using System.Linq;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Server.SurveillanceCamera;
using Content.Shared.Damage.Components;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.DeviceNetwork.Events;
using Content.Shared.Mind;
using Content.Shared.Power.EntitySystems;
using Content.Shared.StationAi;
using Content.Shared.SurveillanceCamera;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.UserInterface;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    // Use real LV cable nodes, not an assignment to receiver.Provider or a synthetic power event.
    private Dictionary<int, EntityUid> BuildMajorLvLine(int end = 8)
    {
        var maps = SEntMan.System<SharedMapSystem>();
        Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
        var floor = maps.GetTileRef(grid, _center).Tile;
        for (var x = 0; x <= end; x++)
        for (var y = -1; y <= 1; y++)
            maps.SetTile(grid, new Vector2i(x, y), floor);

        var cables = new Dictionary<int, EntityUid>();
        for (var x = 0; x <= end; x++)
            cables.Add(x, SEntMan.SpawnAttachedTo("CableApcExtension", _center.Offset(new Vector2(x, 0))));
        return cables;
    }

    private EntityUid SpawnMajorLv(string prototype, int x, int y = 0) =>
        SEntMan.SpawnAttachedTo(prototype, _center.Offset(new Vector2(x, y)));

    private void AssertMajorLvReceiver(EntityUid receiver, EntityUid apc)
    {
        var power = SComp<ApcPowerReceiverComponent>(receiver);
        var source = SComp<ApcComponent>(apc);
        Assert.That(source.Net, Is.InstanceOf<ApcNet>());
        Assert.That(power.Provider, Is.Not.Null);
        Assert.That(SComp<MetaDataComponent>(power.Provider!.Owner).EntityPrototype?.ID, Is.EqualTo("CableApcExtension"));
        Assert.That(power.Provider.Net, Is.SameAs(source.Net), "The selected machine is fed via an actual LV cable network.");
        Assert.That(power.Powered, Is.True, "The ordinary network must be working before sabotage.");
    }

    [Test]
    public async Task MajorDeviceIsolatesActualLvReceiverAndRevokesOnRealCableCut()
    {
        await StartSabotage();
        EntityUid machine = default, cut = default, otherMachine = default;
        await Server.WaitAssertion(() =>
        {
            cut = BuildMajorLvLine()[4];
            machine = SpawnMajorLv("Autolathe", 7);
            otherMachine = SpawnMajorLv("ChemMaster", 6);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertMajorLvReceiver(machine, _apc);
            AssertMajorLvReceiver(otherMachine, _apc);
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            Assert.That(DeceptionState().Devices.Select(x => x.Id),
                Is.EquivalentTo(new[] { SEntMan.GetNetEntity(machine), SEntMan.GetNetEntity(otherMachine) }));

            UseMajorDevice(machine);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.DeviceIsolationCost));
            Assert.That(_rule.MajorIsolations[machine].Receiver, Is.SameAs(SComp<ApcPowerReceiverComponent>(machine)));
            Assert.That(_rule.MajorIsolations[machine].SourceApcs, Is.EqualTo(new[] { _apc }));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(otherMachine).ExternalCircuitIsolated, Is.False);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(otherMachine).Powered, Is.True);
            SEntMan.DeleteEntity(cut);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var receiver = SComp<ApcPowerReceiverComponent>(machine);
            Assert.That(receiver.Provider?.Net, Is.Not.SameAs(SComp<ApcComponent>(_apc).Net));
            Assert.That(receiver.ExternalCircuitIsolated, Is.False);
            Assert.That(_rule.MajorIsolations, Is.Empty, "A removed cable revokes the old circuit's lease; no automatic re-root.");
            Assert.That(receiver.Powered, Is.False, "Revocation does not repair the physically severed LV circuit.");
        });
    }

    [Test]
    public async Task MajorSharedLvSuppliesRequireAllCapturesAndRejectStalePreview()
    {
        await StartSabotage();
        EntityUid second = default, lathe = default, chem = default;
        await Server.WaitAssertion(() =>
        {
            BuildMajorLvLine();
            lathe = SpawnMajorLv("Autolathe", 7);
            chem = SpawnMajorLv("ChemMaster", 6);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertMajorLvReceiver(lathe, _apc);
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            Assert.That(DeceptionState().Devices.Any(x => x.Id == SEntMan.GetNetEntity(lathe)));
            // A second supply can be installed after preview. Both APCs now feed the same circuit,
            // so the old selection cannot authorize the other station infrastructure.
            second = SpawnMajorLv("APCBasic", 4);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var service = SEntMan.System<MalfAiRuleSystem>();
            AssertMajorLvReceiver(lathe, _apc);
            Assert.That(SComp<ApcComponent>(second).Net, Is.SameAs(SComp<ApcComponent>(_apc).Net));
            Assert.That(((ApcNet) SComp<ApcComponent>(_apc).Net!).Apcs, Has.Count.EqualTo(2));
            Assert.That(service.TryMajorDomain(_rule, _apc, out _, out _), Is.False);
            UseMajorDevice(lathe);
            UseDeception(MalfAiModule.SectorSilence);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            Assert.That(_rule.MajorIsolations, Is.Empty);
            Assert.That(_rule.MajorSilencer, Is.Null);
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            Assert.That(DeceptionState().Devices, Is.Empty);

            Capture(second);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var service = SEntMan.System<MalfAiRuleSystem>();
            Assert.That(_rule.Links.Keys, Does.Contain(second));
            Assert.That(service.TryMajorDomain(_rule, _apc, out _, out var sources), Is.True);
            Assert.That(sources, Is.EquivalentTo(new[] { _apc, second }));
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            Assert.That(DeceptionState().Devices.Select(x => x.Id),
                Is.EquivalentTo(new[] { SEntMan.GetNetEntity(lathe), SEntMan.GetNetEntity(chem) }));
        });
        await RunSeconds(0.6f);
        await Server.WaitAssertion(() =>
        {
            // The very same machine appears under both anchors of the fully captured network.
            // A delayed command still names the source from its prior scan, so it must be rejected.
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(SEntMan.GetNetEntity(second)));
            Assert.That(DeceptionState().Devices.Any(x => x.Id == SEntMan.GetNetEntity(lathe)));
            UseMajorDevice(lathe, _apc);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            Assert.That(_rule.MajorIsolations, Is.Empty);
            Assert.That(DeceptionState().DeviceSector, Is.EqualTo(SEntMan.GetNetEntity(second)),
                "Rejecting an old anchor leaves the current preview valid.");

            UseDeception(MalfAiModule.SectorIsolation);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.SectorIsolationCost));
            Assert.That(_rule.MajorIsolations.Keys, Is.EquivalentTo(new[] { lathe, chem }));
            foreach (var lease in _rule.MajorIsolations.Values)
                Assert.That(lease.SourceApcs, Is.EquivalentTo(new[] { _apc, second }));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(lathe).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).Powered, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(second);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.MajorIsolations, Is.Empty, "Loss of either required supply restores the shared LV circuit.");
            Assert.That(SComp<ApcPowerReceiverComponent>(lathe).Powered, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).Powered, Is.True);
            Assert.That(_rule.Links.Keys, Does.Contain(_apc));
        });
    }

    [Test]
    public async Task MajorSectorSilenceDisconnectsExistingCrewFeedAcrossLvCableWithoutStealingAiVision()
    {
        await StartSabotage();
        var crew = await Server.AddDummySession();
        EntityUid camera = default, monitor = default, viewer = default, newCamera = default;
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            BuildMajorLvLine();
            camera = SpawnMajorLv("SurveillanceCameraEngineering", 7, 1);
            monitor = SpawnMajorLv("ComputerSurveillanceCameraMonitor", 1, 1);
            viewer = SpawnMajorLv("MobHuman", 2, 1);
            SEntMan.AddComponent<GodmodeComponent>(viewer);
            var minds = SEntMan.System<SharedMindSystem>();
            minds.TransferTo(minds.GetOrCreateMind(crew.UserId).Owner, viewer);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertMajorLvReceiver(camera, _apc);
            Assert.That(SComp<StationAiVisionComponent>(camera).Enabled, Is.True);
            Assert.That(SEntMan.System<ActivatableUISystem>().InteractUI(viewer, monitor, SComp<ActivatableUIComponent>(monitor)), Is.True);

            ConnectCrewCamera();
            Assert.That(SComp<SurveillanceCameraMonitorComponent>(monitor).ActiveCamera, Is.EqualTo(camera));
            Assert.That(SComp<SurveillanceCameraComponent>(camera).ActivePvsViewers, Does.Contain(viewer));
            UseDeception(MalfAiModule.SectorSilence);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.SectorSilenceCost));
            Assert.That(SComp<SurveillanceCameraMonitorComponent>(monitor).ActiveCamera, Is.Null);
            Assert.That(SComp<SurveillanceCameraComponent>(camera).ActivePvsViewers, Does.Not.Contain(viewer));
            Assert.That(SComp<SurveillanceCameraComponent>(camera).Active, Is.True);
            Assert.That(SComp<StationAiVisionComponent>(camera).Enabled, Is.True);
            ConnectCrewCamera();
            Assert.That(SComp<SurveillanceCameraMonitorComponent>(monitor).ActiveCamera, Is.Null,
                "Crew cannot reconnect while the original authorized LV camera is jammed.");

            newCamera = SpawnMajorLv("SurveillanceCameraEngineering", 8, 1);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertMajorLvReceiver(newCamera, _apc);
            var attempt = new SurveillanceCameraConnectAttemptEvent();
            SEntMan.EventBus.RaiseLocalEvent(newCamera, ref attempt);
            Assert.That(attempt.Cancelled, Is.False, "A new camera must not automatically join an already purchased field.");
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var attempt = new SurveillanceCameraConnectAttemptEvent();
            SEntMan.EventBus.RaiseLocalEvent(camera, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);
            Assert.That(_rule.MajorSilencer, Is.Null);
        });

        void ConnectCrewCamera()
        {
            const string address = "lv-test-camera";
            SComp<SurveillanceCameraMonitorComponent>(monitor).NextCameraAddress = address;
            var payload = new SurveillanceCameraConnectPayload { Sender = camera, SenderAddress = address };
            var packet = new DeviceNetworkPacketEvent<SurveillanceCameraConnectPayload>(
                0, null, 0, address, (camera, SComp<DeviceNetworkComponent>(camera)), payload);
            SEntMan.EventBus.RaiseLocalEvent(monitor, ref packet);
        }
    }

    [Test]
    public async Task SectorIsolationChecksEveryBeaconOnExpandedLvCircuitsWithoutBreakingPrimaryCircuit()
    {
        await StartSabotage();
        EntityUid scienceSharedApc = default, cargoSharedApc = default;
        EntityUid sciencePrimaryMachine = default, scienceSharedMachine = default, cargoMachine = default;
        EntityUid cableCut = default;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var floor = maps.GetTileRef(grid, _center).Tile;
            for (var x = 0; x <= 13; x++)
            for (var y = -1; y <= 2; y++)
                maps.SetTile(grid, new Vector2i(x, y), floor);

            SpawnAtCenter("DefaultStationBeaconScience");
            SpawnMajorLv("DefaultStationBeaconCargoReception", 12, 0);

            var cargoCamera = SpawnMajorLv("SurveillanceCameraEngineering", 11, 0);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(cargoCamera, false);

            // Separate shared LV circuit spanning Science (x=5) and Cargo (x=12), disconnected from _apc at x=0.
            for (var x = 5; x <= 12; x++)
            {
                var cable = SpawnMajorLv("CableApcExtension", x, 0);
                if (x == 8)
                    cableCut = cable;
            }

            scienceSharedApc = SpawnMajorLv("APCBasic", 5, 0);
            cargoSharedApc = SpawnMajorLv("APCBasic", 12, 0);
            var batteries = SEntMan.System<SharedBatterySystem>();
            foreach (var apc in new[] { _apc, scienceSharedApc, cargoSharedApc })
            {
                batteries.SetMaxCharge(apc, 1_000_000);
                batteries.SetCharge(apc, 1_000_000);
            }

            sciencePrimaryMachine = SpawnMajorLv("Autolathe", 0, 1);
            scienceSharedMachine = SpawnMajorLv("Protolathe", 5, 1);
            cargoMachine = SpawnMajorLv("ComputerCargoOrders", 12, 1);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() => Capture(scienceSharedApc));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(cargoSharedApc));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.Keys, Is.EquivalentTo(new[] { _apc, scienceSharedApc, cargoSharedApc }));
            var primaryNet = SComp<ApcComponent>(_apc).Net;
            var sharedNet = SComp<ApcComponent>(scienceSharedApc).Net;
            Assert.That(sharedNet, Is.InstanceOf<ApcNet>());
            Assert.That(sharedNet, Is.Not.SameAs(primaryNet));
            Assert.That(SComp<ApcComponent>(cargoSharedApc).Net, Is.SameAs(sharedNet));
            Assert.That(((ApcNet) sharedNet!).Apcs.Select(a => a.Owner),
                Is.EquivalentTo(new[] { scienceSharedApc, cargoSharedApc }));

            Assert.That(SComp<ApcPowerReceiverComponent>(sciencePrimaryMachine).Provider?.Net, Is.SameAs(primaryNet));
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).Provider?.Net, Is.SameAs(sharedNet));
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).Provider?.Net, Is.SameAs(sharedNet));
            foreach (var machine in new[] { sciencePrimaryMachine, scienceSharedMachine, cargoMachine })
                Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.True);

            // Selecting the Science primary APC must not expand into a separate shared Science+Cargo circuit.
            UseDeception(MalfAiModule.SectorIsolation);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.SectorIsolationCost));
            Assert.That(_rule.MajorIsolations.Keys, Is.EquivalentTo(new[] { sciencePrimaryMachine }));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(sciencePrimaryMachine).ExternalCircuitIsolated, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(sciencePrimaryMachine).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).Powered, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).Powered, Is.True);

            // Splitting the shared circuit leaves a pure Science neighbor circuit: normal same-area expansion must work.
            SEntMan.DeleteEntity(cableCut);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcComponent>(scienceSharedApc).Net,
                Is.Not.SameAs(SComp<ApcComponent>(cargoSharedApc).Net));
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).Powered, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).Powered, Is.True);

            _rule.MajorIsolationReady = TimeSpan.Zero;
            _role.Cpu = 80;
            UseDeception(MalfAiModule.SectorIsolation);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.SectorIsolationCost));
            Assert.That(_rule.MajorIsolations.Keys,
                Is.EquivalentTo(new[] { sciencePrimaryMachine, scienceSharedMachine }));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).ExternalCircuitIsolated, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).Powered, Is.True);

            // Reconnecting the shared circuit and targeting it directly still isolates the physical primary circuit.
            SpawnMajorLv("CableApcExtension", 8, 0);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcComponent>(scienceSharedApc).Net,
                Is.SameAs(SComp<ApcComponent>(cargoSharedApc).Net));
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).Powered, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).Powered, Is.True);

            _rule.MajorIsolationReady = TimeSpan.Zero;
            _role.Cpu = 80;
            _rule.Window!.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.SectorIsolation,
                SEntMan.GetNetEntity(scienceSharedApc)));
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.SectorIsolationCost));
            Assert.That(_rule.MajorIsolations.Keys,
                Is.EquivalentTo(new[] { sciencePrimaryMachine, scienceSharedMachine, cargoMachine }));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).ExternalCircuitIsolated, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(scienceSharedMachine).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).ExternalCircuitIsolated, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(cargoMachine).Powered, Is.False);
        });
    }
}
