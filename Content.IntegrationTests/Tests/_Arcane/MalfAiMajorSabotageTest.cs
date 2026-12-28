#nullable enable
using System.Linq;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Lathe;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Research.Systems;
using Content.Server.SurveillanceCamera;
using Content.Shared.Lathe;
using Content.Shared.Materials;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Research.Prototypes;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.StationAi;
using Content.Shared.SurveillanceCamera.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private void UseMajorDevice(EntityUid target, EntityUid? source = null, Guid? previewId = null)
    {
        var window = _rule.Window!;
        window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.DeviceIsolation,
            SEntMan.GetNetEntity(target), SEntMan.GetNetEntity(source ?? _apc),
            devicePreviewId: previewId ?? window.DevicePreviewId));
    }

    [Test]
    public async Task DeviceIsolationRejectsOldScanAfterSameApcGainsAnotherSupply()
    {
        await StartSabotage();
        EntityUid machine = default, second = default;
        Guid shown = default;
        await Server.WaitAssertion(() =>
        {
            BuildMajorLvLine();
            machine = SpawnMajorLv("Autolathe", 7);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            var scan = DeceptionState();
            shown = scan.DevicePreviewId;
            Assert.That(shown, Is.Not.EqualTo(Guid.Empty));
            Assert.That(scan.DeviceSources, Is.EqualTo(new[] { _netApc }));
            Assert.That(scan.Devices.Select(x => x.Id), Does.Contain(SEntMan.GetNetEntity(machine)));
            second = SpawnMajorLv("APCBasic", 4);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var window = _rule.Window!;
            var balance = (_role.Cpu, _rule.CpuSpent, _rule.MajorIsolationReady);
            window.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            var current = window.DevicePreviewId;
            Assert.That(current, Is.Not.EqualTo(Guid.Empty).And.Not.EqualTo(shown));

            // The new scan has not reached the client. Both clicks name the same machine and APC.
            UseMajorDevice(machine, previewId: shown);
            UseMajorDevice(machine, previewId: Guid.Empty);
            Assert.That((_role.Cpu, _rule.CpuSpent, _rule.MajorIsolationReady), Is.EqualTo(balance));
            Assert.That(_rule.MajorIsolations, Is.Empty);
            var scan = DeceptionState();
            Assert.That(scan.DevicePreviewId, Is.EqualTo(current));
            Assert.That(scan.DeviceSector, Is.EqualTo(_netApc));
            Assert.That(scan.DeviceSources, Is.EquivalentTo(new[] { _netApc, SEntMan.GetNetEntity(second) }));
            Assert.That(scan.Devices.Select(x => x.Id), Does.Contain(SEntMan.GetNetEntity(machine)));

            UseMajorDevice(machine, previewId: scan.DevicePreviewId);
            Assert.That(_rule.MajorIsolations[machine].SourceApcs, Is.EquivalentTo(new[] { _apc, second }));
            const int cost = MalfAiRuleComponent.DeviceIsolationCost;
            Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo((balance.Cpu - cost, balance.CpuSpent + cost)));
            Assert.That(_rule.MajorIsolationReady, Is.GreaterThan(balance.MajorIsolationReady));
        });
    }

    [Test]
    public async Task OnlyCurrentDeviceScanIsInvalidatedWhenMachineIsSwitchedOff()
    {
        await StartSabotage();
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        EntityUid machine = default;
        Guid previous = default;
        await Server.WaitAssertion(() =>
        {
            machine = SpawnInSector("Autolathe");
            power.SetNeedsPower(machine, false);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            previous = DeceptionState().DevicePreviewId;
            Assert.That(previous, Is.Not.EqualTo(Guid.Empty));
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var window = _rule.Window!;
            window.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            var scan = DeceptionState();
            Assert.That(scan.DevicePreviewId, Is.Not.EqualTo(Guid.Empty).And.Not.EqualTo(previous));
            Assert.That(scan.Devices.Select(x => x.Id), Does.Contain(SEntMan.GetNetEntity(machine)));
            var balance = (_role.Cpu, _rule.CpuSpent, _rule.MajorIsolationReady);

            power.SetPowerDisabled(machine, true);
            UseMajorDevice(machine, previewId: previous);
            Assert.That(DeceptionState().DevicePreviewId, Is.EqualTo(scan.DevicePreviewId));

            UseMajorDevice(machine, previewId: scan.DevicePreviewId);
            Assert.That(window.PendingStateUpdate, Is.True);
            var state = DeceptionState();
            Assert.That(state.DevicePreviewId, Is.EqualTo(Guid.Empty));
            Assert.That(state.DeviceSector, Is.Null);
            Assert.That(state.DeviceSources, Is.Empty);
            Assert.That(state.Devices, Is.Empty);
            Assert.That((_role.Cpu, _rule.CpuSpent, _rule.MajorIsolationReady), Is.EqualTo(balance));
            Assert.That(_rule.MajorIsolations, Is.Empty);
        });
    }

    [Test]
    public async Task MajorIsolationAffectsTheChosenMachineAndHonorsItsLocalSwitchAfterRecovery()
    {
        await StartSabotage();
        EntityUid lathe = default, chem = default;
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        await Server.WaitAssertion(() =>
        {
            lathe = SpawnInSector("Autolathe", 1);
            chem = SpawnInSector("ChemMaster", 2);
            power.SetNeedsPower(lathe, false);
            power.SetNeedsPower(chem, false);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var service = SEntMan.System<MalfAiRuleSystem>();
            Assert.That(service.MajorDeviceTargets(_rule, _apc).Select(entry => entry.Id),
                Is.EquivalentTo(new[] { SEntMan.GetNetEntity(lathe), SEntMan.GetNetEntity(chem) }));
            UseMajorDevice(chem);
            Assert.That(_role.Cpu, Is.EqualTo(80), "A target must be selected from a scan of its linked sector.");
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            UseMajorDevice(_core);
            UseMajorDevice(_camera);
            Assert.That(_role.Cpu, Is.EqualTo(80), "Cannot isolate the AI's core or its own cameras.");
            UseMajorDevice(chem);
            UseMajorDevice(lathe);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.DeviceIsolationCost));
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).ExternalCircuitIsolated, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(lathe).ExternalCircuitIsolated, Is.False);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(lathe).Powered, Is.True);
            power.SetPowerDisabled(chem, true);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.MajorIsolations, Is.Empty);
            Assert.That(SEntMan.HasComponent<MalfAiMachineIsolationComponent>(chem), Is.False);
            var device = SComp<ApcPowerReceiverComponent>(chem);
            Assert.That(device.ExternalCircuitIsolated, Is.False);
            Assert.That(device.PowerDisabled, Is.True, "Ending a hostile command must not undo a physical switch.");
            Assert.That(device.Powered, Is.False);
        });
    }

    [Test]
    public async Task MajorDevicePreviewFallsStaleWhenACrewMemberMovesTheMachine()
    {
        var other = await StartDeception(medical: false);
        var transform = SEntMan.System<SharedTransformSystem>();
        EntityUid machine = default;
        await Server.WaitAssertion(() =>
        {
            Capture(other);
            machine = SpawnAtCenter("ChemMaster");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(machine, false);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Provider?.Owner, Is.EqualTo(_apc));
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            Assert.That(DeceptionState().Devices.Any(entry => entry.Id == SEntMan.GetNetEntity(machine)), Is.True);
            var position = SComp<TransformComponent>(machine);
            transform.Unanchor(machine, position);
            transform.SetCoordinates(machine, _center.Offset(new Vector2(2, 0)));
            Assert.That(transform.AnchorEntity(machine, position), Is.True);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Provider?.Owner, Is.EqualTo(other));
            UseMajorDevice(machine);
            Assert.That(_rule.MajorIsolations, Is.Empty, "A machine moved after inspection is not the selected circuit's target.");
            Assert.That(_role.Cpu, Is.EqualTo(80));
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(SEntMan.GetNetEntity(other)));
            UseMajorDevice(machine, other);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.DeviceIsolationCost));
        });
    }

    [Test]
    public async Task SectorIsolationRequiresTwoLinksAndInterruptsEveryWorkstationNotCameras()
    {
        var other = await StartDeception(medical: false);
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        EntityUid lathe = default, chem = default;
        await Server.WaitAssertion(() =>
        {
            lathe = SpawnAtCenter("Autolathe");
            chem = SpawnInSector("ChemMaster", 2);
            power.SetNeedsPower(lathe, false);
            power.SetNeedsPower(chem, false);
            UseDeception(MalfAiModule.SectorIsolation);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            Capture(other);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(2));
            // Exercise the real print queue, not merely the UI or a synthetic PowerChangedEvent.
            var stock = SEntMan.System<SharedMaterialStorageSystem>();
            Assert.That(stock.TryChangeMaterialAmount(lathe, "Steel", 5000), Is.True);
            Assert.That(stock.TryChangeMaterialAmount(lathe, "Plastic", 2500), Is.True);
            // The test map has no research server. In Arcane, even basic tool packs require
            // synchronizing the starting Construction technology before normal lathe operations.
            SEntMan.System<ResearchSystem>().AddTechnology(lathe, "Construction");
            var fab = SEntMan.System<LatheSystem>();
            Assert.That(fab.GetAvailableRecipes(lathe, SComp<LatheComponent>(lathe)).Any(recipe => recipe.Id == "Screwdriver"), Is.True);
            Assert.That(fab.TryAddToQueue(lathe, SProtoMan.Index<LatheRecipePrototype>("Screwdriver"), 8), Is.True);
            Assert.That(fab.TryStartProducing(lathe), Is.True);
            Assert.That(SComp<LatheComponent>(lathe).CurrentRecipe, Is.Not.Null);
            UseDeception(MalfAiModule.SectorIsolation);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.SectorIsolationCost));
            Assert.That(_rule.MajorIsolations.Keys, Is.EquivalentTo(new[] { lathe, chem }));
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(lathe).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(_camera).Powered, Is.True);
            Assert.That(SComp<LatheComponent>(lathe).CurrentRecipe, Is.Null);
            Assert.That(SEntMan.System<LatheSystem>().TryStartProducing(lathe), Is.False);
            Assert.That(SComp<LatheComponent>(lathe).Queue, Is.Not.Empty);
        });
        await RunSeconds(MalfAiRuleComponent.SectorIsolationSeconds + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(lathe).Powered, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).Powered, Is.True);
            Assert.That(SComp<LatheComponent>(lathe).CurrentRecipe, Is.Not.Null, "The paid queue restarts on restoration.");
            var before = _role.Cpu;
            var source = SComp<ApcPowerReceiverComponent>(chem).Provider!.Owner;
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(SEntMan.GetNetEntity(source)));
            UseMajorDevice(chem, source);
            UseDeception(MalfAiModule.SectorIsolation);
            Assert.That(_role.Cpu, Is.EqualTo(before), "There is a real recovery window shared by both isolation commands.");
            Assert.That(_rule.MajorIsolations, Is.Empty);
        });
    }

    [Test]
    public async Task SectorSilenceBlocksBothRadioDirectionsAndCrewCamerasButNotAiVision()
    {
        await StartSabotage();
        var remote = await Pair.CreateTestMap();
        EntityUid outside = default, inside = default, intercom = default, crewBorg = default, floatingRadio = default, foreignGridRadio = default;
        await Server.WaitAssertion(() =>
        {
            outside = SEntMan.SpawnEntity("RadioHandheld", remote.GridCoords);
            inside = SEntMan.SpawnEntity("RadioHandheld", _center);
            intercom = SpawnInSector("IntercomCommon");
            // The fixture borg spawns inside the same tile as the core and APC; it may already
            // have been pushed into space. Place a separate ordinary crew borg on a free tile.
            crewBorg = SpawnInSector("BorgChassisGeneric", 2);
            var origin = SComp<TransformComponent>(_apc);
            var xform = SEntMan.System<SharedTransformSystem>();
            var map = SEntMan.System<SharedMapSystem>();
            floatingRadio = SEntMan.SpawnEntity("RadioHandheld", new EntityCoordinates(origin.MapUid!.Value, xform.GetWorldPosition(_apc) + new Vector2(0, 3)));
            Entity<MapGridComponent> foreignGrid = map.CreateGridEntity(origin.MapID);
            xform.SetWorldPosition(foreignGrid.Owner, xform.GetWorldPosition(_apc) + new Vector2(0, -3));
            map.SetTile(foreignGrid, foreignGrid, Vector2i.Zero, new Tile(1));
            foreignGridRadio = SEntMan.SpawnEntity("RadioHandheld", new EntityCoordinates(foreignGrid.Owner, 0.5f, 0.5f));
            Assert.That(SComp<TransformComponent>(crewBorg).GridUid, Is.EqualTo(origin.GridUid));
            Assert.That(SComp<TransformComponent>(floatingRadio).GridUid, Is.Null);
            Assert.That(SComp<TransformComponent>(foreignGridRadio).GridUid, Is.EqualTo(foreignGrid.Owner));
            foreach (var endpoint in new[] { crewBorg, floatingRadio, foreignGridRadio })
                Assert.That(xform.InRange(origin.Coordinates, SComp<TransformComponent>(endpoint).Coordinates, MalfAiRuleComponent.SectorSilenceRadius), Is.True);
            Assert.That(SEntMan.HasComponent<IntrinsicRadioTransmitterComponent>(_brain), Is.True);
            Assert.That(SComp<ActiveRadioComponent>(_brain).Channels.Contains("Binary"), Is.True);
            CheckField(false);
            UseDeception(MalfAiModule.SectorSilence);
            Assert.That(_role.Cpu, Is.EqualTo(80 - MalfAiRuleComponent.SectorSilenceCost));
            CheckField(true);
            Assert.That(SComp<SurveillanceCameraComponent>(_camera).Active, Is.True);
            Assert.That(SComp<StationAiVisionComponent>(_camera).Enabled, Is.True);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            CheckField(false);
            Assert.That(_rule.MajorSilencer, Is.Null);
        });

        void CheckField(bool active)
        {
            var channel = SProtoMan.Index<RadioChannelPrototype>("Common");
            var fromSector = new RadioSendAttemptEvent(channel, inside);
            var binary = SProtoMan.Index<RadioChannelPrototype>("Binary");
            var aiSends = new RadioSendAttemptEvent(binary, _brain);
            var aiReceives = new RadioReceiveAttemptEvent(binary, outside, _brain);
            var blockedBorg = new RadioReceiveAttemptEvent(binary, _brain, crewBorg);
            var floating = new RadioSendAttemptEvent(channel, floatingRadio);
            var foreign = new RadioSendAttemptEvent(channel, foreignGridRadio);
            var intoSector = new RadioReceiveAttemptEvent(channel, outside, intercom);
            var fromOutside = new RadioSendAttemptEvent(channel, outside);
            var toOutside = new RadioReceiveAttemptEvent(channel, outside, outside);
            var feed = new SurveillanceCameraConnectAttemptEvent();
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref fromSector);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref intoSector);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref aiSends);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref aiReceives);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref blockedBorg);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref floating);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref foreign);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref fromOutside);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref toOutside);
            SEntMan.EventBus.RaiseLocalEvent(_camera, ref feed);
            Assert.That(fromSector.Cancelled, Is.EqualTo(active));
            Assert.That(intoSector.Cancelled, Is.EqualTo(active));
            Assert.That(fromOutside.Cancelled || toOutside.Cancelled, Is.False);
            Assert.That(feed.Cancelled, Is.EqualTo(active));
            Assert.That(aiSends.Cancelled || aiReceives.Cancelled, Is.False);
            Assert.That(blockedBorg.Cancelled, Is.EqualTo(active), "Binary must not exempt a crew borg in the zone.");
            Assert.That(floating.Cancelled, Is.EqualTo(active), "Floating next to the station is still inside the local radius.");
            Assert.That(foreign.Cancelled, Is.False, "A passing grid must never inherit the station circuit's sabotage.");
        }
    }

    [Test]
    public async Task ExternalPowerInterlockReleasesOnlyItsOwnLease()
    {
        await StartSabotage();
        await Server.WaitAssertion(() =>
        {
            var receiver = SComp<ApcPowerReceiverComponent>(_camera);
            var first = new object();
            var second = new object();
            receiver.AddCircuitInhibitor(first);
            receiver.AddCircuitInhibitor(second);
            receiver.RemoveCircuitInhibitor(first);
            Assert.That(receiver.ExternalCircuitIsolated, Is.True);
            receiver.RemoveCircuitInhibitor(second);
            Assert.That(receiver.ExternalCircuitIsolated, Is.False);
        });
    }
}
