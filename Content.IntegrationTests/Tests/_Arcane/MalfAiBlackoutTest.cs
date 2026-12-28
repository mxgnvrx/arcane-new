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
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Light;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Station.Components;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.Tools;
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
    public async Task SmallCrewTakeoverSpreadsToThreeKeyCircuits()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 5);
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 1f;
            StartFinale();
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            var affected = 0;
            foreach (var apc in apcs)
            {
                if (SEntMan.HasComponent<MalfAiBlackoutComponent>(apc))
                    affected++;
            }
            Assert.That(affected, Is.EqualTo(3));
        });
    }

    private async Task<EntityUid> WinWithBlackout()
    {
        await StartSabotage();
        EntityUid vendor = default;
        await Server.WaitAssertion(() => vendor = SpawnInSector("VendingMachineCola", 2));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 0.001f;
            StartFinale();
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.True);
        });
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
            _rule.HoldDuration = 2;
            StartFinale();
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() => AssertVictory(MalfAiRoute.Takeover));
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
            _rule.HoldDuration = 0.001f;
            StartFinale();
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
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
    public async Task BlackoutAllowsLocalResetOnEitherFeederAfterCoreLoss(bool secondary)
    {
        var (apcs, first, second, _, _) = await StartLvOccupationNetwork();
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 1;
            StartFinale();
        });
        await RunSeconds(2);
        EntityUid target = default;
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
            var primary = apcs.Single(uid => SEntMan.HasComponent<MalfAiBlackoutComponent>(uid));
            Assert.That(SComp<MalfAiBlackoutComponent>(primary).SourceApcs, Is.EquivalentTo(apcs));
            target = secondary ? apcs.First(uid => SEntMan.HasComponent<MalfAiBlackoutSourceComponent>(uid)) : primary;
        });

        await CheckLocalResetAfterCoreLoss(target);
        await Server.WaitAssertion(() =>
        {
            foreach (var apc in apcs)
            {
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(apc), Is.False);
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutSourceComponent>(apc), Is.False);
            }
            foreach (var machine in new[] { first, second })
                Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
        });
    }

    private async Task CheckLocalResetAfterCoreLoss(EntityUid target)
    {
        var verbs = SEntMan.System<SharedVerbSystem>();
        var wires = SEntMan.System<SharedWiresSystem>();
        const string resetKey = "malf-ai-crisis-reset";
        EntityUid user = default, tool = default;
        RecoveryAction action = null!;
        await Server.WaitAssertion(() =>
        {
            (user, tool) = StartRepairAt(target);
            action = RunningToolAction(user, tool, target);
            Assert.That(ResetVerb(), Is.Null, "A linked APC already offers the normal repair.");
            Remove(_brain);
            Insert(SpawnAtCenter("Intellicard"));
            SEntMan.QueueDeleteEntity(_core);
        });

        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(action.Cancelled, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(target), Is.False);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
            AssertBreakerDenied();
            var text = SEntMan.System<ExamineSystemShared>().GetExamineText(target, user).ToString();
            Assert.That(text, Does.Contain(Loc.GetString(resetKey)).And.Not.Contain(Loc.GetString("malf-ai-examine-details")));
            Assert.That(verbs.GetLocalVerbs(target, user, typeof(AlternativeVerb)).Select(v => v.Text),
                Does.Not.Contain(Loc.GetString("malf-ai-repair")));
            var reset = ResetVerb();
            Assert.That(reset, Is.Not.Null);
            verbs.ExecuteVerb(reset!, user, target);
            action = RunningToolAction(user, tool, target);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertRunning(action);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryDrop(user, tool), Is.True);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Cancelled, Is.True);
            (user, tool) = StartRepairAt(target, verbKey: resetKey);
            action = RunningToolAction(user, tool, target);
            Assert.That(wires.TogglePanel(target, SComp<WiresPanelComponent>(target), false), Is.True);
            Assert.That(ResetVerb(), Is.Null);
        });
        await RunSeconds((float) action.Args.Delay.TotalSeconds + 1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
            (user, tool) = StartRepairAt(target, verbKey: resetKey);
            action = RunningToolAction(user, tool, target);
            var expected = new GetToolUseDelayEvent(tool, TimeSpan.FromSeconds(4));
            SEntMan.EventBus.RaiseLocalEvent(user, ref expected);
            Assert.That(action.Args.Delay, Is.EqualTo(expected.Delay));
        });
        await RunSeconds((float) action.Args.Delay.TotalSeconds + 1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Completed, Is.True);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Contained));
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
            Assert.That(_rule.Repairs, Is.Zero);
            Assert.That(_rule.Samples, Is.Empty);
            Assert.That(_rule.ProtectedUntil.ContainsKey(target), Is.False);
            Assert.That(ResetVerb(), Is.Null);
            AssertBreakerDenied();
        });

        Verb? ResetVerb() => verbs.GetLocalVerbs(target, user, typeof(AlternativeVerb))
            .SingleOrDefault(v => v.Text == Loc.GetString(resetKey));

        void AssertBreakerDenied()
        {
            SEntMan.EventBus.RaiseLocalEvent(target, new ApcToggleMainBreakerMessage { Actor = user });
            Assert.That(SComp<ApcComponent>(target).MainBreakerEnabled, Is.True);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BlackoutClearsOnRepairOrBreakerWithoutLink(bool repair)
    {
        var vendor = await WinWithBlackout();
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
                SEntMan.System<SharedStationAiSystem>().SetWhitelistEnabled((_apc, SComp<StationAiWhitelistComponent>(_apc)), false);
        });
        if (!repair)
        {
            await RunSeconds(1.5f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
                SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            });
        }

        await RunSeconds(repair ? 6f : 2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Repairs, Is.EqualTo(repair ? 1 : 0));
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            if (!repair)
                SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(OpenVendor(vendor, SpawnInSector("MobHuman")), Is.True);
            AssertVictory(MalfAiRoute.Takeover);
        });
    }

    [Test]
    public async Task BlackoutInterruptsOnlyRouterRequestsToStationaryCamerasDuringPulse()
    {
        await WinWithBlackout();
        EntityUid router = default;
        bool Blocked(EntityUid sender)
        {
            var packet = new BeforePacketSentEvent(0, null, 0, "test", sender, SComp<TransformComponent>(sender), default);
            SEntMan.EventBus.RaiseLocalEvent(_camera, ref packet);
            return packet.Cancelled;
        }

        await Server.WaitAssertion(() =>
        {
            router = SpawnAtCenter("SurveillanceCameraRouterEngineering");
            Assert.That(Blocked(router), Is.True);
            Assert.That(Blocked(_apc), Is.False);
            Assert.That(SComp<SurveillanceCameraComponent>(_camera).Active, Is.True);
        });
        await RunSeconds(10);
        await Server.WaitAssertion(() => Assert.That(Blocked(router), Is.False));
        await RunSeconds(13);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blocked(router), Is.True);
            EndRoundWithReport();
            Assert.That(Blocked(router), Is.False);
        });
    }

    private void AssertBlackoutLight(EntityUid light, bool enabled)
    {
        Assert.That(SComp<PointLightComponent>(light).Enabled, Is.EqualTo(enabled));
        Assert.That(SEntMan.System<SharedAppearanceSystem>()
            .TryGetData<PoweredLightState>(light, PoweredLightVisuals.BulbState, out var state), Is.True);
        Assert.That(state, Is.EqualTo(enabled ? PoweredLightState.On : PoweredLightState.Off));
        Assert.That(SComp<PoweredLightComponent>(light).On, Is.True);
    }

    private async Task<EntityUid> WinWithBlackoutLight()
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
            _rule.HoldDuration = 0.001f;
            StartFinale();
        });
        return light;
    }

    [Test]
    public async Task BlackoutKeepsVictoryDeadlinesAfterLateAndSkippedTicks()
    {
        var light = await WinWithBlackoutLight();
        await RunSeconds(9);
        TimeSpan victory = default;
        await Server.WaitAssertion(() =>
        {
            victory = SComp<MalfAiBlackoutComponent>(_apc).Until - MalfAiRuleSystem.CrisisContainmentWindow;
            // Force a fractional delay even on tick rates that divide a second exactly.
            _rule.NextIncidentTick = victory + TimeSpan.FromSeconds(20.125);
        });
        await RunSeconds(11.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<BlinkingPoweredLightComponent>(light).StopBlinkingTime,
                Is.EqualTo(victory + TimeSpan.FromSeconds(28)));
            AssertBlackoutLight(light, true);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, false));
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, true);
            _rule.NextIncidentTick = victory + TimeSpan.FromSeconds(44.125);
        });
        await RunSeconds(16);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, false);
            Assert.That(SComp<BlinkingPoweredLightComponent>(light).StopBlinkingTime,
                Is.EqualTo(victory + TimeSpan.FromSeconds(48)));
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, true);
            _rule.NextIncidentTick = victory + TimeSpan.FromSeconds(89.125);
        });
        await RunSeconds(41);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, true);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
        });
        // At 90 s the actual feeder trips; there can be no 100 s cosmetic pulse.
        await RunSeconds(13);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Breached));
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiTrippedFuseComponent>(_apc), Is.True);
        });
    }

    [Test]
    public async Task WinningTakeoverTransfersAnAlreadyDisabledChemMasterWithoutReenergizingIt()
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
            _rule.HoldDuration = 0.001f;
            StartFinale();
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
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
    public async Task ContainingAllHotCircuitsPreventsCascadeButKeepsTheMalfVictory()
    {
        await WinWithBlackout();
        await Server.WaitAssertion(() =>
        {
            var apc = SEntMan.System<ApcSystem>();
            foreach (var uid in _rule.Links.Keys.ToArray())
                apc.ApcToggleBreaker(uid);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Contained));
            Assert.That(_rule.FailedCircuits, Is.Zero);
            Assert.That(_rule.Fuses, Is.Empty);
        });
    }

    [Test]
    public async Task PhysicalFuseNeedsOpenPanelAndToolOrTimeoutNotASingleBreakerClick()
    {
        await WinWithBlackout();
        TimeSpan repairDelay = default;
        await Server.WaitAssertion(() => _rule.CrisisDeadline = SGameTiming.CurTime);
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Breached));
            Assert.That(_rule.FailedCircuits, Is.Positive);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiTrippedFuseComponent>(_apc), Is.True);
            var attempt = new ApcToggleMainBreakerAttemptEvent();
            SEntMan.EventBus.RaiseLocalEvent(_apc, ref attempt);
            Assert.That(attempt.Cancelled, Is.True);
            var (engineer, tool) = StartRepairAt(_apc, verbKey: "malf-ai-crisis-fuse-reset");
            var action = RunningToolAction(engineer, tool, _apc);
            repairDelay = action.Args.Delay;
            var expected = new GetToolUseDelayEvent(tool, TimeSpan.FromSeconds(5));
            SEntMan.EventBus.RaiseLocalEvent(engineer, ref expected);
            Assert.That(repairDelay, Is.EqualTo(expected.Delay));
        });
        // The ordinary human in this fixture has no engineering skill bonus. The tool delay
        // is skill-adjusted, and a hard-coded six seconds could stop one tick before completion.
        await RunSeconds((float) repairDelay.TotalSeconds - 0.25f);
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<MalfAiTrippedFuseComponent>(_apc), Is.True));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiTrippedFuseComponent>(_apc), Is.False);
            var attempt = new ApcToggleMainBreakerAttemptEvent();
            SEntMan.EventBus.RaiseLocalEvent(_apc, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False,
                "Clearing an interlock must never energize a circuit behind its engineer.");
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            AssertVictory(MalfAiRoute.Takeover);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Breached));
        });
    }

    [Test]
    public async Task LosingLastOwnedGridReleasesSurvivingFuseWithoutRestoringPower()
    {
        await WinWithBlackout();
        await Server.WaitPost(() => _rule.CrisisDeadline = SGameTiming.CurTime);
        await RunSeconds(1.5f);
        RecoveryAction reset = null!;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Breached));
            const string resetKey = "malf-ai-crisis-fuse-reset";
            var (user, tool) = StartRepairAt(_apc, verbKey: resetKey);
            reset = RunningToolAction(user, tool, _apc);
            var fuse = SComp<MalfAiTrippedFuseComponent>(_apc);
            var seconds = (int) Math.Ceiling((fuse.Expires - SGameTiming.CurTime).TotalSeconds);
            var warning = Loc.GetString("malf-ai-crisis-fuse-examine", ("seconds", seconds));
            var examine = SEntMan.System<ExamineSystemShared>();
            Assert.That(examine.GetExamineText(_apc, user).ToString(), Does.Contain(warning));

            // Keep the breached APC on a member grid after the last owned grid is gone.
            var stations = SEntMan.System<ServerStationSystem>();
            stations.RemoveGridFromStation(_rule.Station, _center.EntityId);
            stations.AddGridToStation(_rule.Station, _center.EntityId, owned: false);
            Assert.That(SComp<StationDataComponent>(_rule.Station).OwnedGrids, Is.Empty);
            Assert.That(stations.GetOwningStation(_apc), Is.EqualTo(_rule.Station));
            var attempt = new ApcToggleMainBreakerAttemptEvent();
            SEntMan.EventBus.RaiseLocalEvent(_apc, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);
            Assert.That(examine.GetExamineText(_apc, user).ToString(), Does.Not.Contain(warning));
            Assert.That(SEntMan.System<SharedVerbSystem>().GetLocalVerbs(_apc, user, typeof(AlternativeVerb))
                .Select(v => v.Text), Does.Not.Contain(Loc.GetString(resetKey)));
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(reset.Cancelled, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiTrippedFuseComponent>(_apc), Is.False);
            Assert.That(_rule.Fuses, Is.Empty);
            Assert.That(_rule.FuseExpiry, Is.Null);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Breached));
        });
    }

    [Test]
    public async Task BlackoutDarknessEndsBetweenPulsesAndOnLocalReset()
    {
        var light = await WinWithBlackoutLight();
        await RunSeconds(1);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, true));
        await RunSeconds(2);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, false));
        await RunSeconds(4);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, false));
        await RunSeconds(2);
        await Server.WaitAssertion(() => AssertBlackoutLight(light, true));
        await RunSeconds(15);
        await Server.WaitAssertion(() =>
        {
            AssertBlackoutLight(light, false);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            AssertBlackoutLight(light, true);
            AssertVictory(MalfAiRoute.Takeover);
        });
    }

    [Test]
    public async Task BlackoutReleasesLightsThatBecomeEmergencyFixturesMidPulse()
    {
        var light = await WinWithBlackoutLight();
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.True);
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
        var vendor = await WinWithBlackout();
        await Server.WaitAssertion(() =>
        {
            var pulse = new EmpPulseEvent(0, false, false, TimeSpan.Zero, SpawnAtCenter("MobHuman"));
            SEntMan.EventBus.RaiseLocalEvent(_apc, ref pulse);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(_rule.Links, Is.Empty);
            AssertVictory(MalfAiRoute.Takeover);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(_rule.NextIncidentTick, Is.Null));
    }

    [Test]
    public async Task BlackoutPulsesPreserveSwitchesAndMedicalVendingAndStopAtRoundEnd()
    {
        var vendor = await WinWithBlackout();
        EntityUid light = default, medical = default, other = default;
        await Server.WaitAssertion(() =>
        {
            light = SpawnAtCenter("Poweredlight");
            other = SpawnInSector("Poweredlight", 1);
            medical = SpawnInSector("VendingMachineMedical", 3);
            foreach (var uid in new[] { light, other, medical })
                SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
            SEntMan.AddComponent<BlinkingPoweredLightComponent>(other);
        });
        await RunSeconds(14);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(other), Is.True);
        });
        await RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(medical).SuppressOrderPrediction, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.True);
            AssertBlackoutLight(light, false);
            SEntMan.System<SharedPoweredLightSystem>().SetState(light, false);
            EndRoundWithReport();
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            Assert.That(SComp<PoweredLightComponent>(light).On, Is.False);
            Assert.That(SComp<PointLightComponent>(light).Enabled, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(other), Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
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
            _rule.HoldDuration = 0.001f;
            StartFinale();
        });
        await RunSeconds(3f);

        ApcNet wingNet = null!;
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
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
    public async Task BlackoutAbortsWithoutFalseContainmentWhenStationGridDisappears()
    {
        await WinWithBlackout();
        var shuttle = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            // Keep a non-owned cargo shuttle/auxiliary grid attached to the station when the main grid disappears.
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
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(_rule.Fuses, Is.Empty);
            Assert.That(SEntMan.System<MalfAiRuleSystem>().RequestCrisisEvacuation(
                _rule.Station, MalfAiCrisisOutcome.Breached), Is.False);

            // A station recovering later must not turn a cancelled incident into containment.
            stations.RemoveGridFromStation(_rule.Station, shuttle.Grid);
            stations.AddGridToStation(_rule.Station, shuttle.Grid, owned: true);
            Assert.That(SComp<StationDataComponent>(_rule.Station).OwnedGrids, Does.Contain(shuttle.Grid.Owner));
            EndRoundWithReport();
            AssertReportedOutcome(MalfAiOutcome.Won, MalfAiRoute.Takeover);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
        });
    }
}
