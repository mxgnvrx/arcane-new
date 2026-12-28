#nullable enable
using System.Linq;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Light.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Server.Station.Systems;
using Content.Shared.APC;
using Content.Shared.DeviceNetwork.Events;
using Content.Shared.Emp;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Light;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Station.Components;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;
using Content.Shared.Verbs;
using Content.Shared.Wires;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using RecoveryAction = Content.Shared.DoAfter.DoAfter;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task SmallCrewTransmissionProtectsThreeKeyCircuitsBeforeVictory()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 5);
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 120f;
            StartFinale();
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Assert.That(apcs.Count(apc => SEntMan.HasComponent<MalfAiBlackoutComponent>(apc)), Is.EqualTo(3));
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(_rule.Finalizing, Is.True));
    }

    private async Task<EntityUid> StartWithBlackout(float duration = 120f, TimeSpan? signalDelay = null)
    {
        await StartSabotage();
        EntityUid vendor = default;
        await Server.WaitAssertion(() => vendor = SpawnInSector("VendingMachineCola", 2));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = duration;
            if (signalDelay is { } delay)
                SEntMan.System<MalfAiRuleSystem>().SignalDelay = delay;
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            StartFinale();
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.True);
        });
        return vendor;
    }

    private async Task<EntityUid> WinWithBlackout(TimeSpan? signalDelay = null)
    {
        var vendor = await StartWithBlackout(0.001f, signalDelay);
        await RunTicksSync(3);
        await Server.WaitAssertion(() => AssertVictory(MalfAiRoute.Extraction));
        return vendor;
    }

    [Test]
    public async Task BlackoutBlocksExistingUiOrdersOnlyDuringPulses()
    {
        await StartSabotage();
        const VendingMachineUiKey key = VendingMachineUiKey.Key;
        const string product = "DrinkColaCan";
        EntityUid vendor = default;
        NetEntity netVendor = default;
        await Server.WaitAssertion(() =>
        {
            vendor = SpawnInSector("VendingMachineCola", 2);
            netVendor = SEntMan.GetNetEntity(vendor);
            var machine = SComp<VendingMachineComponent>(vendor);
            machine.Inventory[product].Amount = 3;
            SEntMan.Dirty(vendor, machine);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().TryOpenUi(vendor, key, _brain), Is.True);
            _rule.TransmissionDuration = 120f;
            StartFinale();
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() => Assert.That(_rule.Finalizing, Is.True));
        await CheckOrder(true, 3);
        await RunSeconds(4);
        await CheckOrder(false, 2);
        await RunSeconds(12);
        await CheckOrder(true, 2);
        await RunSeconds(4);
        await CheckOrder(false, 1);

        async Task CheckOrder(bool blocked, uint expectedStock)
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.EqualTo(blocked));
                Assert.That(SEntMan.System<SharedUserInterfaceSystem>().IsUiOpen(vendor, key, _brain), Is.True);
            });
            await Client.WaitAssertion(() => CComp<UserInterfaceComponent>(CEntMan.GetEntity(netVendor))
                .ClientOpenInterfaces[key].SendPredictedMessage(new VendingMachineEjectMessage(InventoryType.Regular, product)));
            await RunSeconds(2);
            await Server.WaitAssertion(() =>
                Assert.That(SComp<VendingMachineComponent>(vendor).Inventory[product].Amount, Is.EqualTo(expectedStock)));
        }
    }

    [Test]
    public async Task BlackoutRepairReleasesOwnedVendorsAndPreservesManualSuppression()
    {
        await StartSabotage();
        EntityUid vendor = default, manual = default;
        await Server.WaitAssertion(() =>
        {
            vendor = SpawnInSector("VendingMachineCola", 2);
            manual = SpawnInSector("VendingMachineCola", 3);
            SEntMan.System<SharedVendingMachineSystem>().SetOrderPredictionSuppressed(manual, true);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 120f;
            StartFinale();
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Assert.That(OpenVendor(manual, SpawnInSector("MobHuman", 4)), Is.False);
            StartRepairAt(_apc);
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Repairs, Is.EqualTo(1));
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(manual).SuppressOrderPrediction, Is.True);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task BlackoutAllowsPhysicalRepairOnEitherFeederAndCancelsStaleRepairOnCoreLoss(bool secondary)
    {
        var (apcs, first, second, _, _) = await StartLvOccupationNetwork();
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 120f;
            StartFinale();
        });
        await RunSeconds(2);
        EntityUid target = default;
        EntityUid user = default, tool = default;
        RecoveryAction action = null!;
        await Server.WaitAssertion(() =>
        {
            var primary = apcs.Single(uid => SEntMan.HasComponent<MalfAiBlackoutComponent>(uid));
            Assert.That(SComp<MalfAiBlackoutComponent>(primary).SourceApcs, Is.EquivalentTo(apcs));
            target = secondary ? apcs.First(uid => SEntMan.HasComponent<MalfAiBlackoutSourceComponent>(uid)) : primary;
            foreach (var machine in new[] { first, second })
                Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);

            (user, tool) = StartRepairAt(target);
            action = RunningToolAction(user, tool, target);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryDrop(user, tool), Is.True);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Cancelled, Is.True);
            (user, tool) = StartRepairAt(target);
            action = RunningToolAction(user, tool, target);
            Assert.That(SEntMan.System<SharedWiresSystem>().TogglePanel(target, SComp<WiresPanelComponent>(target), false), Is.True);
        });
        await RunSeconds((float)action.Args.Delay.TotalSeconds + 1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.True, "Closing the panel must not repair a link.");
            Assert.That(_rule.Repairs, Is.Zero);
            (user, tool) = StartRepairAt(target);
            action = RunningToolAction(user, tool, target);
            // Physical removal must cancel the attempt and any effects rather than leave a
            // standalone post-victory reset verb from the retired incident.
            Remove(_brain);
            Insert(SpawnAtCenter("Intellicard"));
            SEntMan.QueueDeleteEntity(_core);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(action.Cancelled, Is.True);
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.Outcome, Is.Not.EqualTo(MalfAiOutcome.Won));
            Assert.That(_rule.Repairs, Is.Zero);
            Assert.That(SEntMan.System<SharedVerbSystem>().GetLocalVerbs(target, user, typeof(AlternativeVerb))
                .Select(v => v.Text), Does.Not.Contain(Loc.GetString("malf-ai-repair")));
            foreach (var apc in apcs)
            {
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(apc), Is.False);
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutSourceComponent>(apc), Is.False);
                Assert.That(SComp<ApcComponent>(apc).MainBreakerEnabled, Is.True);
            }
            foreach (var machine in new[] { first, second })
                Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
        });
    }


    [TestCase(false)]
    [TestCase(true)]
    public async Task TransmissionRepairOfEitherSharedFeederReleasesTheWholeDomain(bool secondary)
    {
        var (apcs, first, second, _, _) = await StartLvOccupationNetwork();
        RecoveryAction action = null!;
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 120f;
            StartFinale();
            var primary = apcs.Single(uid => SEntMan.HasComponent<MalfAiBlackoutComponent>(uid));
            var target = secondary ? apcs.First(uid => SEntMan.HasComponent<MalfAiBlackoutSourceComponent>(uid)) : primary;
            foreach (var machine in new[] { first, second })
                Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);
            var (user, tool) = StartRepairAt(target);
            action = RunningToolAction(user, tool, target);
        });
        await RunSeconds((float)action.Args.Delay.TotalSeconds + 1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Completed, Is.True);
            Assert.That(_rule.Repairs, Is.EqualTo(1));
            Assert.That(_rule.Finalizing, Is.False);
            foreach (var apc in apcs)
            {
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(apc), Is.False);
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutSourceComponent>(apc), Is.False);
                Assert.That(SComp<ApcComponent>(apc).MainBreakerEnabled, Is.True);
            }
            foreach (var machine in new[] { first, second })
                Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
        });
    }

    [Test]
    public async Task TransmissionDoesNotAcquireSharedLvMachinesWhenAFeederWasNotCommitted()
    {
        var (apcs, first, second, _, _) = await StartLvOccupationNetwork();
        await Server.WaitAssertion(() =>
        {
            _rule.Required = 2;
            SelectKey(apcs[2], false);
            _rule.TransmissionDuration = 120f;
            StartFinale();
            Assert.That(_rule.FinaleLinks, Is.EquivalentTo(apcs.Take(2)));
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.True);
            foreach (var apc in apcs.Take(2))
                Assert.That(SComp<MalfAiBlackoutComponent>(apc).FullDomain, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(apcs[2]), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutSourceComponent>(apcs[2]), Is.False);
            foreach (var machine in new[] { first, second })
                Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BlackoutClearsOnRepairOrPhysicalBreaker(bool repair)
    {
        var vendor = await StartWithBlackout();
        await Server.WaitAssertion(() =>
        {
            var user = SpawnInSector("MobHuman");
            Assert.That(OpenVendor(vendor, user), Is.False);
            var order = new BoundUserInterfaceMessageAttempt(user, vendor, VendingMachineUiKey.Key,
                new VendingMachineEjectMessage(InventoryType.Regular, "DrinkColaCan"));
            SEntMan.EventBus.RaiseLocalEvent(vendor, ref order);
            Assert.That(order.Cancelled, Is.True);
            if (repair)
                StartRepairAt(_apc);
            else
                SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });

        await RunSeconds(repair ? 6f : 2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Repairs, Is.EqualTo(repair ? 1 : 0));
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            if (!repair)
                SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(OpenVendor(vendor, SpawnInSector("MobHuman")), Is.True));
    }

    [Test]
    public async Task BlackoutPreservesCameraCoreAndCommunicationsForEvacuation()
    {
        await StartSabotage();
        EntityUid comms = default, router = default;
        bool Blocked(EntityUid sender)
        {
            var packet = new BeforePacketSentEvent(0, null, 0, "test", sender, SComp<TransformComponent>(sender), default);
            SEntMan.EventBus.RaiseLocalEvent(_camera, ref packet);
            return packet.Cancelled;
        }

        await Server.WaitAssertion(() =>
        {
            comms = SpawnInSector("ComputerComms", 2);
            router = SpawnAtCenter("SurveillanceCameraRouterEngineering");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(comms, false);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 120f;
            StartFinale();
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
        });
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blocked(router), Is.True);
            Assert.That(Blocked(_apc), Is.False);
            Assert.That(SComp<SurveillanceCameraComponent>(_camera).Active, Is.True);
            foreach (var uid in new[] { _core, _camera, comms })
                Assert.That(SEntMan.HasComponent<MalfAiMachineIsolationComponent>(uid), Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(comms).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(comms).Powered, Is.True);
            Assert.That(SEntMan.System<Content.Server.RoundEnd.RoundEndSystem>().IsRoundEndRequested(), Is.False);
        });
        await RunSeconds(10);
        await Server.WaitAssertion(() => Assert.That(Blocked(router), Is.False));
        await RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blocked(router), Is.True);
            Assert.That(SComp<SurveillanceCameraComponent>(_camera).Active, Is.True);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.False);
            EndRoundWithReport();
            Assert.That(Blocked(router), Is.False);
        });
    }

    // The test grid has no generator. Keep a real APC battery charged for long
    // timeline tests so normal 50 kJ depletion cannot masquerade as a Malf effect.
    private void ReserveBlackoutTestPower()
    {
        var batteries = SEntMan.System<SharedBatterySystem>();
        batteries.SetMaxCharge(_apc, 1_000_000);
        batteries.SetCharge(_apc, 1_000_000);
        Assert.That(batteries.GetCharge(_apc).Charge, Is.EqualTo(1_000_000f));
    }

    private void AssertBlackoutTestPower()
    {
        Assert.That(SComp<PowerNetworkBatteryComponent>(_apc).NetworkBattery.CurrentStorage, Is.Positive);
    }

    private void AssertBlackoutLight(EntityUid light, bool enabled)
    {
        var receiver = SComp<ApcPowerReceiverComponent>(light);
        Assert.That(receiver.ExternalCircuitIsolated, Is.EqualTo(!enabled));
        Assert.That(receiver.Powered, Is.EqualTo(enabled));
        Assert.That(SComp<PointLightComponent>(light).Enabled, Is.EqualTo(enabled));
        Assert.That(SEntMan.System<SharedAppearanceSystem>()
            .TryGetData<PoweredLightState>(light, PoweredLightVisuals.BulbState, out var state), Is.True);
        Assert.That(state, Is.EqualTo(enabled ? PoweredLightState.On : PoweredLightState.Off));
        Assert.That(SComp<PoweredLightComponent>(light).On, Is.True);
    }

    private async Task<EntityUid> StartWithBlackoutLight()
    {
        await StartSabotage();
        EntityUid light = default;
        await Server.WaitAssertion(() =>
        {
            light = SpawnAtCenter("Poweredlight");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(light, false);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 120f;
            StartFinale();
        });
        return light;
    }

    [Test]
    public async Task BlackoutDarknessSurvivesLateAndSkippedTicksWithoutAutomaticBreach()
    {
        var light = await StartWithBlackoutLight();
        TimeSpan start = default;
        await Server.WaitAssertion(() =>
        {
            ReserveBlackoutTestPower();
            var blackout = SComp<MalfAiBlackoutComponent>(_apc);
            start = blackout.DarkAfter - TimeSpan.FromSeconds(2);
            Assert.That(SComp<BlinkingPoweredLightComponent>(light).StopBlinkingTime, Is.EqualTo(blackout.DarkAfter));
            AssertBlackoutLight(light, true);
            // Skip the warning deadline. The first subsequent incident tick must make the
            // authorized fixture dark without postponing its warning or replaying old pulses.
            _rule.NextIncidentTick = start + TimeSpan.FromSeconds(20.125);
        });
        await RunSeconds(11);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, true));
        await RunSeconds(10.5f);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, false);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            Assert.That(SComp<MalfAiBlackoutComponent>(_apc).NextPulse, Is.EqualTo(start + TimeSpan.FromSeconds(40)));
            _rule.NextIncidentTick = start + TimeSpan.FromSeconds(44.125);
        });
        await RunSeconds(24);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, false);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            Assert.That(SComp<MalfAiBlackoutComponent>(_apc).NextPulse, Is.EqualTo(start + TimeSpan.FromSeconds(60)));
            _rule.NextIncidentTick = start + TimeSpan.FromSeconds(89.125);
        });
        await RunSeconds(45);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, false);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
        });
        // At the retired 90-second deadline, neither a fuse trip nor a return to normal
        // lighting is permitted. The effect belongs to the active transmission.
        await RunSeconds(13);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutTestPower();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
            Assert.That(SEntMan.System<Content.Server.RoundEnd.RoundEndSystem>().IsRoundEndRequested(), Is.False);
            AssertBlackoutLight(light, false);
        });
    }

    [Test]
    public async Task TransmissionTransfersAnAlreadyDisabledChemMasterWithoutReenergizingIt()
    {
        await StartSabotage();
        EntityUid chem = default;
        await Server.WaitAssertion(() =>
        {
            chem = SpawnInSector("ChemMaster", 2);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(chem, false);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.HandleMessage(new MalfAiDeviceListMessage(_netApc));
            UseMajorDevice(chem);
            Assert.That(_rule.MajorIsolations.ContainsKey(chem), Is.True);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).Powered, Is.False);
            _rule.TransmissionDuration = 0.001f;
            StartFinale();
            var blackout = SComp<MalfAiBlackoutComponent>(_apc);
            Assert.That(blackout.MajorMachines.ContainsKey(chem), Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).Powered, Is.False);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            var blackout = SComp<MalfAiBlackoutComponent>(_apc);
            Assert.That(_rule.MajorIsolations, Is.Empty);
            Assert.That(blackout.MajorMachines.ContainsKey(chem), Is.True);
            Assert.That(SComp<MalfAiMachineIsolationComponent>(chem).Owners, Is.EquivalentTo(new object[] { blackout }));
            Assert.That(SComp<ApcPowerReceiverComponent>(chem).Powered, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(SComp<ApcPowerReceiverComponent>(chem).ExternalCircuitIsolated, Is.False));
    }

    [Test]
    public async Task ContainingAllHotCircuitsAfterTransmissionStopsCrisisButKeepsTheMalfVictory()
    {
        var vendor = await WinWithBlackout();
        await Server.WaitAssertion(() =>
        {
            var apc = SEntMan.System<ApcSystem>();
            foreach (var uid in _rule.Links.Keys.ToArray())
                apc.ApcToggleBreaker(uid);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Contained));
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(SEntMan.System<Content.Server.RoundEnd.RoundEndSystem>().IsRoundEndRequested(), Is.False);
        });
    }

    [Test]
    public async Task CrisisDoesNotCreateFuseInterlockOrReenergizeAnEngineersBreaker()
    {
        // Delay the landing so this test isolates the retired 90-second breaker deadline.
        var vendor = await WinWithBlackout(TimeSpan.FromMinutes(3));
        await Server.WaitAssertion(ReserveBlackoutTestPower);
        await RunSeconds(91);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutTestPower();
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            Assert.That(SEntMan.System<Content.Server.RoundEnd.RoundEndSystem>().IsRoundEndRequested(), Is.False);
            var attempt = new ApcToggleMainBreakerAttemptEvent();
            SEntMan.EventBus.RaiseLocalEvent(_apc, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False,
                "Clearing an isolation must never energize a circuit behind its engineer.");
            var attempt = new ApcToggleMainBreakerAttemptEvent();
            SEntMan.EventBus.RaiseLocalEvent(_apc, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            AssertVictory(MalfAiRoute.Extraction);
        });
    }

    [Test]
    public async Task LosingLastOwnedGridReleasesSurvivingBlackoutWithoutForcingEvacuation()
    {
        var vendor = await WinWithBlackout();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
            var stations = SEntMan.System<ServerStationSystem>();
            stations.RemoveGridFromStation(_rule.Station, _center.EntityId);
            stations.AddGridToStation(_rule.Station, _center.EntityId, owned: false);
            Assert.That(SComp<StationDataComponent>(_rule.Station).OwnedGrids, Is.Empty);
            Assert.That(stations.GetOwningStation(_apc), Is.EqualTo(_rule.Station));
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(SEntMan.System<Content.Server.RoundEnd.RoundEndSystem>().IsRoundEndRequested(), Is.False);
            AssertVictory(MalfAiRoute.Extraction);
        });
    }

    [Test]
    public async Task BlackoutDarknessContinuesBetweenVendorPulsesAndEndsOnManualRepair()
    {
        var light = await StartWithBlackoutLight();
        await RunSeconds(1);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, true));
        await RunSeconds(2);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, false));
        await RunSeconds(10);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, false));
        await RunSeconds(12);
        RecoveryAction action = null!;
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, false);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            var (user, tool) = StartRepairAt(_apc);
            action = RunningToolAction(user, tool, _apc);
        });
        await RunSeconds((float)action.Args.Delay.TotalSeconds + 1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Completed, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            AssertBlackoutLight(light, true);
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
        });
    }

    [Test]
    public async Task BlackoutReleasesLightsThatBecomeEmergencyFixturesDuringDarkness()
    {
        var light = await StartWithBlackoutLight();
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            AssertBlackoutLight(light, false);
            SEntMan.AddComponent<EmergencyLightComponent>(light);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            AssertBlackoutLight(light, true);
        });
    }

    [Test]
    public async Task BlackoutEndsOnEmpEvenIfPowerImmediatelyReturns()
    {
        var vendor = await StartWithBlackout();
        await Server.WaitAssertion(() =>
        {
            var pulse = new EmpPulseEvent(0, false, false, TimeSpan.Zero, SpawnAtCenter("MobHuman"));
            SEntMan.EventBus.RaiseLocalEvent(_apc, ref pulse);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(_rule.NextIncidentTick, Is.Null));
    }

    [Test]
    public async Task BlackoutPreservesSwitchesAndForeignBlinkAndStopsAtRoundEnd()
    {
        await StartSabotage();
        EntityUid vendor = default, light = default, medical = default, other = default, late = default;
        await Server.WaitAssertion(() =>
        {
            vendor = SpawnInSector("VendingMachineCola", 2);
            light = SpawnAtCenter("Poweredlight");
            other = SpawnInSector("Poweredlight", 1);
            medical = SpawnInSector("VendingMachineMedical", 3);
            foreach (var uid in new[] { light, other, medical })
                SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
            SEntMan.AddComponent<BlinkingPoweredLightComponent>(other);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 120f;
            StartFinale();
            // The authorized fixture set is pinned at transmission start. A new light does
            // not expand that snapshot or acquire a lease without its own authorization.
            late = SpawnInSector("Poweredlight", 3);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(late, false);
        });
        await RunSeconds(14);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(other), Is.True);
            AssertBlackoutLight(light, false);
            AssertBlackoutLight(late, true);
        });
        await RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(medical).SuppressOrderPrediction, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            AssertBlackoutLight(light, false);
            SEntMan.System<SharedPoweredLightSystem>().SetState(light, false);
            EndRoundWithReport();
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(light).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<PoweredLightComponent>(light).On, Is.False);
            Assert.That(SComp<PointLightComponent>(light).Enabled, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(other), Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task TransmissionDarkensOnlyAuthorizedLvFixtures(bool allCommitted)
    {
        var (apcs, _, _, _, _) = await StartLvOccupationNetwork();
        EntityUid light = default, emergency = default;
        await Server.WaitAssertion(() =>
        {
            light = SpawnMajorLv("Poweredlight", 7);
            emergency = SpawnMajorLv("Poweredlight", 6);
            SEntMan.AddComponent<EmergencyLightComponent>(emergency);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            AssertMajorLvReceiver(light, apcs[0]);
            AssertMajorLvReceiver(emergency, apcs[0]);
            if (!allCommitted)
            {
                _rule.Required = 2;
                SelectKey(apcs[2], false);
            }
            _rule.TransmissionDuration = 120f;
            StartFinale();
        });
        await RunSeconds(3.5f);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, !allCommitted);
            AssertBlackoutLight(emergency, true);
            foreach (var apc in apcs)
                Assert.That(SComp<ApcComponent>(apc).MainBreakerEnabled, Is.True);
        });
        await RunSeconds(20);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, !allCommitted);
            AssertBlackoutLight(emergency, true);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(apcs[0]);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(light).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(emergency).ExternalCircuitIsolated, Is.False);
        });
    }

    [Test]
    public async Task BlackoutClearsDetachedSplitGridApcAndSplitOffLights()
    {
        await StartSabotage();
        EntityUid gridUid = default, wingApc = default, light = default;
        await Server.WaitAssertion(() =>
        {
            gridUid = _center.EntityId;
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (gridUid, SComp<MapGridComponent>(gridUid));
            var floor = maps.GetTileRef(grid, _center).Tile;

            // Keep a larger anchor block around the main grid so both split-off islands move to new grids.
            for (var x = -1; x <= 1; x++)
            for (var y = -2; y <= 0; y++)
                maps.SetTile(grid, new Vector2i(x, y), floor);

            maps.SetTile(grid, new Vector2i(0, 1), floor);
            maps.SetTile(grid, new Vector2i(0, 2), floor);
            maps.SetTile(grid, new Vector2i(4, 0), floor);
            maps.SetTile(grid, new Vector2i(5, 0), floor);
            maps.SetTile(grid, new Vector2i(6, 0), floor);

            light = SEntMan.SpawnAttachedTo("Poweredlight", _center.Offset(new Vector2(0, 2)));
            wingApc = SpawnInSector("APCBasic", 5);
            var wingCamera = SpawnInSector("SurveillanceCameraEngineering", 5);
            var power = SEntMan.System<SharedPowerReceiverSystem>();
            power.SetNeedsPower(light, false);
            power.SetNeedsPower(wingCamera, false);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Capture(wingApc));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleLinks, Is.EquivalentTo(new[] { _apc, wingApc }));
            _rule.TransmissionDuration = 120f;
            StartFinale();
        });
        await RunSeconds(3f);

        ApcNet wingNet = null!;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(wingApc), Is.True);
            AssertBlackoutLight(light, false);
            wingNet = (ApcNet) SComp<ApcComponent>(wingApc).Net!;

            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (gridUid, SComp<MapGridComponent>(gridUid));
            maps.SetTile(grid, new Vector2i(0, 1), Tile.Empty);
            maps.SetTile(grid, new Vector2i(4, 0), Tile.Empty);
        });
        await RunSeconds(1.5f);
        EntityUid wingGrid = default;
        ApcNet mainNet = null!;
        await Server.WaitAssertion(() =>
        {
            var stations = SEntMan.System<ServerStationSystem>();
            var resolvedWingGrid = SComp<TransformComponent>(wingApc).GridUid;
            Assert.That(resolvedWingGrid, Is.Not.Null.And.Not.EqualTo(gridUid));
            wingGrid = resolvedWingGrid!.Value;
            Assert.That(stations.GetOwningStation(wingApc), Is.EqualTo(_rule.Station));
            Assert.That(wingNet.Removed, Is.True);
            var currentWingNet = SComp<ApcComponent>(wingApc).Net as ApcNet;
            Assert.That(currentWingNet, Is.Not.Null.And.Not.SameAs(wingNet));
            Assert.That(currentWingNet!.Removed, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(wingApc), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);

            Assert.That(SComp<TransformComponent>(light).GridUid, Is.Not.Null.And.Not.EqualTo(gridUid));
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            AssertBlackoutLight(light, true);

            // Independently verify the GridUid guard when the ApcNet stays intact and the pinned grid
            // still belongs to the same station.
            var mainBlackout = SComp<MalfAiBlackoutComponent>(_apc);
            mainNet = (ApcNet) SComp<ApcComponent>(_apc).Net!;
            Assert.That(mainNet.Removed, Is.False);
            Assert.That(mainBlackout.Domain, Is.SameAs(mainNet));
            mainBlackout.Grid = wingGrid;
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(mainNet.Removed, Is.False);
            Assert.That(SComp<ApcComponent>(_apc).Net, Is.SameAs(mainNet));
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
        });
    }

    [Test]
    public async Task BlackoutAbortsWithoutVictoryWhenStationGridDisappears()
    {
        await StartWithBlackout();
        var shuttle = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            // Keep a non-owned cargo shuttle/auxiliary grid attached when the main grid disappears.
            SEntMan.System<ServerStationSystem>().AddGridToStation(_rule.Station, shuttle.Grid);
            SEntMan.QueueDeleteEntity(_center.EntityId);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            var stations = SEntMan.System<ServerStationSystem>();
            Assert.That(SEntMan.Deleted(_center.EntityId), Is.True);
            Assert.That(SEntMan.Deleted(shuttle.Grid), Is.False);
            Assert.That(stations.GetOwningStation(shuttle.Grid), Is.EqualTo(_rule.Station));
            Assert.That(SEntMan.Deleted(_rule.Station), Is.False);
            Assert.That(SComp<StationDataComponent>(_rule.Station).OwnedGrids, Is.Empty);
            Assert.That(_rule.Outcome, Is.Not.EqualTo(MalfAiOutcome.Won));
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(SEntMan.System<Content.Server.RoundEnd.RoundEndSystem>().IsRoundEndRequested(), Is.False);

            // A station recovering later must not resurrect the interrupted transmission.
            stations.RemoveGridFromStation(_rule.Station, shuttle.Grid);
            stations.AddGridToStation(_rule.Station, shuttle.Grid, owned: true);
            Assert.That(SComp<StationDataComponent>(_rule.Station).OwnedGrids, Does.Contain(shuttle.Grid.Owner));
            EndRoundWithReport();
            Assert.That(_rule.Outcome, Is.Not.EqualTo(MalfAiOutcome.Won));
        });
    }
}
