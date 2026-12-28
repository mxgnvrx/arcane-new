#nullable enable
using System.Linq;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Atmos.Monitor.Components;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Content.Shared.UserInterface;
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

    private void AssertSensorInterference(EntityUid target) =>
        Assert.That(_rule.Interference.GetValueOrDefault(target), Is.SameAs(SComp<MalfAiInterferenceComponent>(target)));

    private void AssertClear(EntityUid target)
    {
        Assert.That(SEntMan.HasComponent<MalfAiInterferenceComponent>(target), Is.False);
        Assert.That(_rule.Interference.ContainsKey(target), Is.False);
    }

    [Test]
    public async Task SensorRejectsMissingTargetsInvalidSourcesAndInsufficientCpu()
    {
        await StartSabotage(MalfAiSpecialization.Stealth);
        EntityUid sensor = default;
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That((state.SensorCost, state.SensorCooldown, state.SensorDuration), Is.EqualTo((12, 75d, 20d)));
            UseDeception(MalfAiModule.Sensor);
            AssertRejected();
            sensor = SpawnInSector("AirSensor", 2);
            // Give retired requests an otherwise eligible target so rejection is not accidental.
            SpawnInSector("MobCleanBot");
            SpawnInSector("VendingMachineCola", 3);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var apcs = SEntMan.System<ApcSystem>();
            foreach (var value in new byte[] { 8, 10, 255 })
            {
                UseDeception((MalfAiModule) value);
                AssertRejected();
            }

            _rule.Window!.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Sensor, SEntMan.GetNetEntity(_camera)));
            AssertRejected();
            _role.Cpu = 11;
            UseDeception(MalfAiModule.Sensor);
            Assert.That(_role.Cpu, Is.EqualTo(11));
            Assert.That(_rule.Interference, Is.Empty);
            _role.Cpu = 80;
            apcs.ApcToggleBreaker(_apc);
            UseDeception(MalfAiModule.Sensor);
            AssertRejected();
            apcs.ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Sensor);
            AssertSensorInterference(sensor);
            Assert.That(_role.Cpu, Is.EqualTo(68));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertClear(sensor);
            Assert.That(_rule.Links, Is.Empty);
        });

        void AssertRejected()
        {
            var state = DeceptionState();
            Assert.That(state.Cpu, Is.EqualTo(80));
            Assert.That(state.SensorRemaining, Is.Zero);
            Assert.That(_rule.Interference, Is.Empty);
        }
    }

    [Test]
    public async Task ControlSensorChargesOnceAndExpiresBeforeCooldown()
    {
        await StartSabotage();
        EntityUid alarm = default;
        await Server.WaitAssertion(() => alarm = SpawnInSector("AirAlarm", 2));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That((state.SensorCooldown, state.SensorDuration), Is.EqualTo((60d, 20d)));
            UseDeception(MalfAiModule.Sensor);
            UseDeception(MalfAiModule.Sensor);
            Assert.That(DeceptionState().SensorRemaining, Is.EqualTo(60));
            AssertSensorInterference(alarm);
            Assert.That(_role.Cpu, Is.EqualTo(68));
        });
        await RunSeconds(19);
        await Server.WaitAssertion(() => AssertSensorInterference(alarm));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            AssertClear(alarm);
            UseDeception(MalfAiModule.Sensor);
            Assert.That(_rule.Interference, Is.Empty);
            Assert.That(_role.Cpu, Is.EqualTo(68));
        });
    }

    [Test]
    public async Task SensorSkipsUnpoweredDevicesAndSelectsOnlyOneEligibleTarget()
    {
        await StartSabotage();
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        EntityUid sensor = default, alarm = default;
        await Server.WaitAssertion(() =>
        {
            sensor = SpawnInSector("AirSensor");
            power.SetPowerDisabled(sensor, true);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(power.IsPowered(sensor), Is.False);
            UseDeception(MalfAiModule.Sensor);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            Assert.That(_rule.Interference, Is.Empty);
            power.SetPowerDisabled(sensor, false);
            alarm = SpawnInSector("AirAlarm", 2);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(power.IsPowered(sensor), Is.True);
            Assert.That(power.IsPowered(alarm), Is.True);
            UseDeception(MalfAiModule.Sensor);
            Assert.That(_rule.Interference, Has.Count.EqualTo(1));
            var selected = _rule.Interference.Keys.Single();
            Assert.That(selected == sensor || selected == alarm, Is.True);
            SEntMan.DeleteEntity(selected);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Interference, Is.Empty);
            Assert.That(_role.Cpu, Is.EqualTo(68));
        });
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
            AssertSensorInterference(alarm);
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

    private bool OpenVendor(EntityUid vendor, EntityUid user) => SEntMan.System<ActivatableUISystem>()
        .InteractUI(user, vendor, SComp<ActivatableUIComponent>(vendor));

    [Test]
    public async Task MultitoolDiagnosisCanBeInterruptedAndRetriedWithoutUnlinkingApc()
    {
        await StartSabotage();
        var hands = SEntMan.System<SharedHandsSystem>();
        var verbs = SEntMan.System<SharedVerbSystem>();
        EntityUid sensor = default, user = default, tool = default;
        var label = string.Empty;
        var clue = string.Empty;
        await Server.WaitAssertion(() =>
        {
            sensor = SpawnInSector("AirSensor", 2);
            user = SpawnInSector("MobHuman");
            tool = SpawnInSector("Multitool");
            label = Loc.GetString("malf-ai-diagnose");
            clue = Loc.GetString("malf-ai-interference-examine");
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Sensor);
            var distant = SEntMan.SpawnAtPosition("MobHuman", _center.Offset(new Vector2(-4, 0)));
            Assert.That(InspectApc(sensor, user), Does.Contain(clue));
            Assert.That(InspectApc(sensor, distant), Does.Not.Contain(clue));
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
            AssertSensorInterference(sensor);
            Assert.That(CanDiagnose(), Is.False);
            Diagnose();
        });
        await RunSeconds(5);
        await Server.WaitAssertion(() =>
        {
            AssertClear(sensor);
            Assert.That(CanDiagnose(), Is.False);
            Assert.That(InspectApc(sensor, user), Does.Not.Contain(clue));
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(DeceptionState().SensorRemaining, Is.Positive);
        });

        bool CanDiagnose() => verbs.GetLocalVerbs(sensor, user, typeof(AlternativeVerb)).Any(v => v.Text == label);

        void Diagnose()
        {
            Assert.That(hands.TryPickupAnyHand(user, tool), Is.True);
            var verb = verbs.GetLocalVerbs(sensor, user, typeof(AlternativeVerb)).Single(v => v.Text == label);
            verbs.ExecuteVerb(verb, user, sensor);
            AssertSensorInterference(sensor);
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
