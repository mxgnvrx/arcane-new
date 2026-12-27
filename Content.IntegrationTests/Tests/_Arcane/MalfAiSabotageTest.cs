#nullable enable
using System.Linq;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Atmos.Monitor.Components;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.NPC;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Stealth.Components;
using Content.Shared.UserInterface;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;
using Content.Shared.Verbs;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private async Task StartSabotage(MalfAiSpecialization specialization = MalfAiSpecialization.Control)
    {
        // Keep a single provider so receivers cannot be assigned to an adjacent APC.
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            _rule.IncomeInterval = 200;
            _role.Cpu = 80;
            OpenShop();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(specialization));
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Assert.That(DeceptionState().Sectors.Single().Apc, Is.EqualTo(_netApc)));
    }

    private EntityUid SpawnInSector(string prototype, int offset = 1) =>
        SEntMan.SpawnAttachedTo(prototype, _center.Offset(new Vector2(offset, 0)));

    private void AssertInterference(EntityUid target, MalfAiModule module) =>
        Assert.That(SComp<MalfAiInterferenceComponent>(target).Module, Is.EqualTo(module));

    private void AssertClear(EntityUid target)
    {
        Assert.That(SEntMan.HasComponent<MalfAiInterferenceComponent>(target), Is.False);
        Assert.That(_rule.Interference.ContainsKey(target), Is.False);
    }

    [Test]
    public async Task SabotageRejectsMissingTargetsInvalidSourcesAndInsufficientCpu()
    {
        await StartSabotage(MalfAiSpecialization.Stealth);
        var abilities = new[] { (MalfAiModule.Scout, 10), (MalfAiModule.Sensor, 12), (MalfAiModule.Overload, 18) };
        EntityUid bot = default, sensor = default, vendor = default;
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That((state.ScoutCost, state.SensorCost, state.OverloadCost), Is.EqualTo((10, 12, 18)));
            Assert.That((state.ScoutCooldown, state.SensorCooldown, state.OverloadCooldown), Is.EqualTo((60d, 75d, 90d)));
            Assert.That((state.ScoutDuration, state.SensorDuration, state.OverloadDuration), Is.EqualTo((30d, 20d, 25d)));
            foreach (var (module, _) in abilities)
                UseDeception(module);
            AssertRejected();
            bot = SpawnInSector("MobCleanBot");
            sensor = SpawnInSector("AirSensor", 2);
            vendor = SpawnInSector("VendingMachineCola", 3);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var apcs = SEntMan.System<ApcSystem>();
            UseDeception((MalfAiModule) 255);
            foreach (var (module, cost) in abilities)
            {
                _rule.Window!.HandleMessage(new MalfAiAbilityMessage(module, SEntMan.GetNetEntity(_camera)));
                AssertRejected();
                _role.Cpu = cost - 1;
                UseDeception(module);
                Assert.That(_role.Cpu, Is.EqualTo(cost - 1));
                _role.Cpu = 80;
            }
            apcs.ApcToggleBreaker(_apc);
            foreach (var (module, _) in abilities)
                UseDeception(module);
            AssertRejected();
            apcs.ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            foreach (var (module, _) in abilities)
                UseDeception(module);
            AssertInterference(bot, MalfAiModule.Scout);
            AssertInterference(sensor, MalfAiModule.Sensor);
            AssertInterference(vendor, MalfAiModule.Overload);
            Assert.That(_role.Cpu, Is.EqualTo(40));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertClear(bot);
            AssertClear(sensor);
            AssertClear(vendor);
            Assert.That(_rule.Links, Is.Empty);
        });

        void AssertRejected()
        {
            var state = DeceptionState();
            Assert.That(state.Cpu, Is.EqualTo(80));
            Assert.That((state.ScoutRemaining, state.SensorRemaining, state.OverloadRemaining), Is.EqualTo((0, 0, 0)));
            Assert.That(_rule.Interference, Is.Empty);
        }
    }

    [Test]
    public async Task ControlSabotageChargesOnceAndExpiresBeforeCooldown()
    {
        await StartSabotage();
        EntityUid bot = default, alarm = default, vendor = default;
        await Server.WaitAssertion(() =>
        {
            bot = SpawnInSector("MobCleanBot");
            alarm = SpawnInSector("AirAlarm", 2);
            vendor = SpawnInSector("VendingMachineCola", 3);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That((state.ScoutCooldown, state.SensorCooldown, state.OverloadCooldown), Is.EqualTo((48d, 60d, 72d)));
            Assert.That((state.ScoutDuration, state.SensorDuration, state.OverloadDuration), Is.EqualTo((30d, 20d, 25d)));
            UseDeception(MalfAiModule.Scout);
            Assert.That(_role.Cpu, Is.EqualTo(70));
            UseDeception(MalfAiModule.Sensor);
            Assert.That(_role.Cpu, Is.EqualTo(58));
            UseDeception(MalfAiModule.Overload);
            RetryAll();
            state = DeceptionState();
            Assert.That((state.ScoutRemaining, state.SensorRemaining, state.OverloadRemaining), Is.EqualTo((48, 60, 72)));
            AssertInterference(bot, MalfAiModule.Scout);
            AssertInterference(alarm, MalfAiModule.Sensor);
            AssertInterference(vendor, MalfAiModule.Overload);
        });
        await RunSeconds(19);
        await Server.WaitAssertion(() => AssertInterference(alarm, MalfAiModule.Sensor));
        await RunSeconds(2);
        await Server.WaitAssertion(() => AssertClear(alarm));
        await RunSeconds(3);
        await Server.WaitAssertion(() => AssertInterference(vendor, MalfAiModule.Overload));
        await RunSeconds(2);
        await Server.WaitAssertion(() => AssertClear(vendor));
        await RunSeconds(3);
        await Server.WaitAssertion(() => AssertInterference(bot, MalfAiModule.Scout));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            AssertClear(bot);
            RetryAll();
            Assert.That(_rule.Interference, Is.Empty);
        });

        void RetryAll()
        {
            UseDeception(MalfAiModule.Scout);
            UseDeception(MalfAiModule.Sensor);
            UseDeception(MalfAiModule.Overload);
            Assert.That(_role.Cpu, Is.EqualTo(40));
        }
    }

    [Test]
    public async Task SabotageSkipsUnpoweredDevicesAndSelectsOnlyOneEligibleTarget()
    {
        await StartSabotage();
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        EntityUid sensor = default, vendor = default;
        await Server.WaitAssertion(() =>
        {
            sensor = SpawnInSector("AirSensor");
            vendor = SpawnInSector("VendingMachineCola", 3);
            power.SetPowerDisabled(sensor, true);
            power.SetPowerDisabled(vendor, true);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(power.IsPowered(sensor), Is.False);
            Assert.That(power.IsPowered(vendor), Is.False);
            UseDeception(MalfAiModule.Sensor);
            UseDeception(MalfAiModule.Overload);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            Assert.That(_rule.Interference, Is.Empty);
            power.SetPowerDisabled(sensor, false);
            power.SetPowerDisabled(vendor, false);
            SpawnInSector("AirAlarm", 2);
            SpawnInSector("VendingMachineCola", 2);
            SpawnInSector("MobCleanBot");
            SpawnInSector("MobCleanBot");
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var modules = new[] { MalfAiModule.Scout, MalfAiModule.Sensor, MalfAiModule.Overload };
            Assert.That(power.IsPowered(sensor), Is.True);
            Assert.That(power.IsPowered(vendor), Is.True);
            foreach (var module in modules)
                UseDeception(module);
            Assert.That(_rule.Interference.Values.Select(effect => effect.Module), Is.EquivalentTo(modules));
            foreach (var target in _rule.Interference.Keys.ToArray())
                SEntMan.DeleteEntity(target);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Interference, Is.Empty);
            Assert.That(_role.Cpu, Is.EqualTo(40));
        });
    }

    [Test]
    public async Task ScoutReportsVisibleCrewUntilPlayerTakesControl()
    {
        await StartSabotage();
        var player = await Server.AddDummySession();
        EntityUid controlled = default, bot = default, mind = default;
        var empty = string.Empty;
        var occupied = string.Empty;
        await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = []);
        await Server.WaitAssertion(() =>
        {
            var minds = SEntMan.System<SharedMindSystem>();
            controlled = SpawnInSector("MobCleanBot");
            mind = minds.CreateMind(player.UserId).Owner;
            minds.TransferTo(mind, controlled);
            Assert.That(player.AttachedEntity, Is.EqualTo(controlled));
            UseDeception(MalfAiModule.Scout);
            Assert.That(DeceptionState().ScoutRemaining, Is.Zero);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            AssertClear(controlled);
            bot = SpawnInSector("MobCleanBot", 2);
            var hidden = SpawnInSector("MobHuman", 3);
            SEntMan.AddComponent<StealthComponent>(hidden);
            empty = Loc.GetString("malf-ai-scout-report", ("count", 0));
            occupied = Loc.GetString("malf-ai-scout-report", ("count", 1));
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Scout);
            AssertInterference(bot, MalfAiModule.Scout);
            Assert.That(player.AttachedEntity, Is.EqualTo(controlled));
            AssertClear(controlled);
        });
        await RunSeconds(9);
        await Client.WaitAssertion(() => Assert.That(Reports(), Is.EqualTo(new[] { empty })));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedMindSystem>().GetMind(bot), Is.Null);
            Assert.That(SEntMan.HasComponent<ActiveNPCComponent>(bot), Is.True);
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(_brain));
            SpawnInSector("MobHuman", 2);
        });
        await RunSeconds(2);
        await Client.WaitAssertion(() => Assert.That(Reports(), Is.EqualTo(new[] { empty, occupied })));
        await Server.WaitAssertion(() => SEntMan.System<SharedMindSystem>().TransferTo(mind, bot));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertClear(bot);
            Assert.That(player.AttachedEntity, Is.EqualTo(bot));
            Assert.That(SEntMan.System<SharedMindSystem>().GetMind(bot), Is.EqualTo(mind));
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
        });
        await RunSeconds(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Reports(), Is.EqualTo(new[] { empty, occupied }));
            CEntMan.System<MalfAiLurePopupSystem>().Messages = null;
        });

        string[] Reports() => CEntMan.System<MalfAiLurePopupSystem>().Messages!
            .Where(text => text == empty || text == occupied).ToArray();
    }

    [Test]
    public async Task SensorWarnsLocallyWithoutChangingAirAlarmAutomation()
    {
        await StartSabotage();
        EntityUid alarm = default;
        NetEntity netAlarm = default;
        var alert = string.Empty;
        await Server.WaitAssertion(() =>
        {
            alarm = SpawnInSector("AirAlarm");
            netAlarm = SEntMan.GetNetEntity(alarm);
            alert = Loc.GetString("malf-ai-sensor-alert");
        });
        await RunSeconds(1);
        await RunUntilSynced();
        await Client.WaitPost(() => CEntMan.System<MalfAiDevicePopupSystem>().Messages = []);
        (AtmosAlarmType, bool, AirAlarmMode, AtmosAlarmType) baseline = default;
        await Server.WaitAssertion(() =>
        {
            baseline = AlarmState();
            UseDeception(MalfAiModule.Sensor);
            AssertInterference(alarm, MalfAiModule.Sensor);
            Assert.That(AlarmState(), Is.EqualTo(baseline));
        });
        await RunSeconds(1);
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var popups = CEntMan.System<MalfAiDevicePopupSystem>();
            Assert.That(popups.Messages, Does.Contain((netAlarm, alert)));
            popups.Messages = null;
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(AlarmState(), Is.EqualTo(baseline));
            SEntMan.System<SharedPowerReceiverSystem>().SetPowerDisabled(alarm, true);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertClear(alarm);
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
        });

        (AtmosAlarmType, bool, AirAlarmMode, AtmosAlarmType) AlarmState()
        {
            var device = SComp<AirAlarmComponent>(alarm);
            var network = SComp<AtmosAlarmableComponent>(alarm);
            Assert.That(network.NetworkAlarmStates, Is.Empty);
            return (device.State, device.AutoMode, device.CurrentMode, network.LastAlarmState);
        }
    }

    [Test]
    public async Task OverloadBlocksNewAndExistingUiOrdersUntilExpiry()
    {
        await StartSabotage();
        const VendingMachineUiKey key = VendingMachineUiKey.Key;
        var ui = SEntMan.System<SharedUserInterfaceSystem>();
        EntityUid vendor = default, user = default;
        NetEntity netVendor = default;
        const string product = "DrinkColaCan";
        var blocked = string.Empty;
        var stock = new Dictionary<string, uint>();
        await Server.WaitAssertion(() =>
        {
            vendor = SpawnInSector("VendingMachineCola", 2);
            netVendor = SEntMan.GetNetEntity(vendor);
            var machine = SComp<VendingMachineComponent>(vendor);
            machine.Inventory[product].Amount = 3;
            SEntMan.Dirty(vendor, machine);
            user = SpawnInSector("MobHuman");
            blocked = Loc.GetString("malf-ai-overload-blocked");
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertPowered();
            stock = Inventory();
            Assert.That(stock[product], Is.EqualTo(3));
            Assert.That(Dispensed(), Is.Zero);
            Assert.That(ui.TryOpenUi(vendor, key, _brain), Is.True);
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() => Assert.That(ClientUi().ClientOpenInterfaces.ContainsKey(key), Is.True));
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Overload);
            AssertInterference(vendor, MalfAiModule.Overload);
            Assert.That(ui.IsUiOpen(vendor, key, _brain), Is.True);
            Assert.That(OpenVendor(vendor, user), Is.False);
            AssertPowered();
        });
        await RunSeconds(4.384f);
        await Client.WaitAssertion(() =>
        {
            CEntMan.System<MalfAiDevicePopupSystem>().Messages = [];
            Assert.That(ClientStock(), Is.EqualTo(3));
            Order();
            Assert.That(ClientStock(), Is.EqualTo(3));
            Assert.That(CComp<VendingMachineEjectComponent>(CEntMan.GetEntity(netVendor)).Ejecting, Is.False);
        });
        await RunSeconds(3);
        await Client.WaitAssertion(() =>
        {
            var popups = CEntMan.System<MalfAiDevicePopupSystem>();
            Assert.That(popups.Messages, Does.Contain((netVendor, blocked)));
            popups.Messages = null;
            Assert.That(ClientStock(), Is.EqualTo(3));
        });
        await Server.WaitAssertion(() =>
        {
            AssertInterference(vendor, MalfAiModule.Overload);
            Assert.That(Inventory(), Is.EquivalentTo(stock));
            Assert.That(Dispensed(), Is.Zero);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).Ejecting, Is.False);
            Assert.That(ui.IsUiOpen(vendor, key, _brain), Is.True);
            AssertPowered();
        });
        await RunSeconds(18);
        await Server.WaitAssertion(() =>
        {
            AssertClear(vendor);
            AssertPowered();
            Assert.That(Inventory(), Is.EquivalentTo(stock));
            Assert.That(Dispensed(), Is.Zero);
            // Use a fresh bystander after 25 seconds on the airless test grid.
            Assert.That(OpenVendor(vendor, SpawnInSector("MobHuman")), Is.True);
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientStock(), Is.EqualTo(3));
            Order();
            Assert.That(ClientStock(), Is.EqualTo(2));
        });
        await RunSeconds(3);
        await Client.WaitAssertion(() => Assert.That(ClientStock(), Is.EqualTo(2)));
        await Server.WaitAssertion(() =>
        {
            stock[product]--;
            Assert.That(Inventory(), Is.EquivalentTo(stock));
            Assert.That(Dispensed(), Is.EqualTo(1));
            AssertPowered();
        });

        int Dispensed() => SEntMan.AllEntities<MetaDataComponent>().Count(entity =>
            entity.Comp.EntityPrototype?.ID == product &&
            SComp<TransformComponent>(entity.Owner).MapID == SComp<TransformComponent>(vendor).MapID);

        Dictionary<string, uint> Inventory() =>
            SComp<VendingMachineComponent>(vendor).Inventory.ToDictionary(pair => pair.Key, pair => pair.Value.Amount);

        UserInterfaceComponent ClientUi() => CComp<UserInterfaceComponent>(CEntMan.GetEntity(netVendor));

        uint ClientStock() => CComp<VendingMachineComponent>(CEntMan.GetEntity(netVendor)).Inventory[product].Amount;

        void Order() => ClientUi().ClientOpenInterfaces[key]
            .SendPredictedMessage(new VendingMachineEjectMessage(InventoryType.Regular, product));

        void AssertPowered()
        {
            var receiver = SComp<ApcPowerReceiverComponent>(vendor);
            Assert.That(receiver.Provider?.Owner, Is.EqualTo(_apc));
            Assert.That(receiver.Powered, Is.True);
            Assert.That(receiver.NeedsPower, Is.True);
            Assert.That(receiver.PowerDisabled, Is.False);
            Assert.That(SComp<VendingMachineComponent>(vendor).Broken, Is.False);
        }
    }

    private bool OpenVendor(EntityUid vendor, EntityUid user) => SEntMan.System<ActivatableUISystem>()
        .InteractUI(user, vendor, SComp<ActivatableUIComponent>(vendor));

    [Test]
    public async Task MultitoolDiagnosisCanBeInterruptedAndRetriedWithoutUnlinkingApc()
    {
        await StartSabotage();
        var hands = SEntMan.System<SharedHandsSystem>();
        var verbs = SEntMan.System<SharedVerbSystem>();
        EntityUid vendor = default, user = default, tool = default;
        var label = string.Empty;
        var clue = string.Empty;
        await Server.WaitAssertion(() =>
        {
            vendor = SpawnInSector("VendingMachineCola", 2);
            user = SpawnInSector("MobHuman");
            tool = SpawnInSector("Multitool");
            label = Loc.GetString("malf-ai-diagnose");
            clue = Loc.GetString("malf-ai-interference-examine");
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Overload);
            var distant = SEntMan.SpawnAtPosition("MobHuman", _center.Offset(new Vector2(-4, 0)));
            Assert.That(InspectApc(vendor, user), Does.Contain(clue));
            Assert.That(InspectApc(vendor, distant), Does.Not.Contain(clue));
            Assert.That(CanDiagnose(), Is.False);
            Diagnose();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(user), Is.True);
            Assert.That(hands.TryDrop(user, tool), Is.True);
        });
        await RunSeconds(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(user), Is.False);
            AssertInterference(vendor, MalfAiModule.Overload);
            Assert.That(OpenVendor(vendor, user), Is.False);
            Assert.That(CanDiagnose(), Is.False);
            Diagnose();
        });
        await RunSeconds(5);
        await Server.WaitAssertion(() =>
        {
            AssertClear(vendor);
            Assert.That(CanDiagnose(), Is.False);
            Assert.That(InspectApc(vendor, user), Does.Not.Contain(clue));
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(DeceptionState().OverloadRemaining, Is.Positive);
            Assert.That(OpenVendor(vendor, user), Is.True);
        });

        bool CanDiagnose() => verbs.GetLocalVerbs(vendor, user, typeof(AlternativeVerb)).Any(v => v.Text == label);

        void Diagnose()
        {
            Assert.That(hands.TryPickupAnyHand(user, tool), Is.True);
            var verb = verbs.GetLocalVerbs(vendor, user, typeof(AlternativeVerb)).Single(v => v.Text == label);
            verbs.ExecuteVerb(verb, user, vendor);
            AssertInterference(vendor, MalfAiModule.Overload);
        }
    }
}

public sealed partial class MalfAiDevicePopupSystem : EntitySystem
{
    public List<(NetEntity, string)>? Messages;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<PopupEntityEvent>(popup => Messages?.Add((popup.Uid, popup.Message)));
    }
}
