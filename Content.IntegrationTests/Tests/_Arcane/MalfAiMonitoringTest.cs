#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task PowerMonitoringTelemetryAndFinaleFlag()
    {
        await StartNetwork();
        EntityUid second = default, console = default;
        var ui = SEntMan.System<SharedUserInterfaceSystem>();
        const PowerMonitoringConsoleUiKey key = PowerMonitoringConsoleUiKey.Key;
        await Server.WaitAssertion(() =>
        {
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            console = SEntMan.SpawnAttachedTo("ComputerPowerMonitoring", _center.Offset(new Vector2(1, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
            var user = SpawnAtCenter("MobHuman");
            Assert.That(ui.TryOpenUi(console, key, user), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(console, new PowerMonitoringConsoleMessage(null, PowerMonitoringConsoleGroup.APC));
        });

        PowerMonitoringConsoleBoundInterfaceState Read(bool rogue)
        {
            Assert.That(ui.TryGetUiState<PowerMonitoringConsoleBoundInterfaceState>(console, key, out var state), Is.True);
            Assert.That(SComp<PowerMonitoringConsoleComponent>(console).Flags.HasFlag(PowerMonitoringFlags.RoguePowerConsumer), Is.EqualTo(rogue));
            return state!;
        }

        double Load(PowerMonitoringConsoleBoundInterfaceState state, EntityUid uid) =>
            state.AllEntries.Single(e => e.NetEntity == SEntMan.GetNetEntity(uid)).PowerValue;

        await RunSeconds(1.3f);
        PowerMonitoringConsoleBoundInterfaceState baseline = default!;
        await Server.WaitAssertion(() =>
        {
            baseline = Read(false);
            Assert.That(baseline.AllEntries, Has.Length.EqualTo(2));
            Capture();
        });
        await RunSeconds(1.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Load(Read(false), _apc), Is.EqualTo(Load(baseline, _apc)).Within(0.01));
            Capture(second);
        });
        await RunSeconds(1.6f);
        await Server.WaitAssertion(() =>
        {
            var linked = Read(false);
            foreach (var uid in new[] { _apc, second })
            {
                Assert.That(Load(linked, uid), Is.EqualTo(Load(baseline, uid) + 2500).Within(0.01));
                Assert.That(SComp<PowerNetworkBatteryComponent>(uid).CurrentSupply, Is.LessThan(2500));
            }
            Assert.That(linked.TotalLoads, Is.EqualTo(baseline.TotalLoads + 5000).Within(0.01));
            StartFinale();
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            Read(true);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(second);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(Load(Read(false), _apc), Is.LessThan(2500));
        });
    }

    [Test]
    public async Task WindowRendersPhasesSectorsAbilitiesAndLocale()
    {
        await Client.WaitAssertion(() =>
        {
            var window = new MalfAiWindow();
            var culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            try
            {
                window.OpenCentered();
                var eng = new MalfAiSector(new NetEntity(10), "Engineering");
                var med = new MalfAiSector(new NetEntity(11), "Medbay");
                var state = new MalfAiState
                {
                    Cpu = 5, Capacity = 80, Links = 1, Required = 2, HoldRemaining = 180,
                    MonitorCost = 10, AcceleratorCost = 18, LightsCost = 12, LockdownCost = 20, CamerasCost = 15,
                    IncomeInterval = 15, IncomeLimit = 5, CaptureDuration = 15, AcceleratedDuration = 9,
                    Sectors = [eng],
                };
                var start = window.FindControl<Button>("StartFinaleButton");
                var sectors = window.FindControl<OptionButton>("SectorSelection");
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.True);
                Assert.That(window.FindControl<Button>("Monitor").Disabled, Is.True);
                Assert.That(window.FindControl<Button>("Lights").Disabled, Is.True);

                state.Cpu = 25;
                state.Links = 2;
                state.CamerasRemaining = 12;
                state.Sectors = [med, eng];
                window.UpdateState(state);
                Assert.That(sectors.Disabled, Is.False);
                Assert.That(sectors.SelectedId, Is.EqualTo(1), "Keep the selected APC when the list is reordered.");
                Assert.That(start.Disabled, Is.False);
                Assert.That(window.FindControl<Button>("Cameras").Disabled, Is.True);
                Assert.That(window.FindControl<Button>("Lights").Disabled, Is.False);

                state.Finalizing = true;
                state.HoldRemaining = 175;
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.True);
                Assert.That(start.Text, Does.Contain("175"));

                state.Finalizing = false;
                state.Completed = true;
                state.HoldRemaining = 0;
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.True);
                var loc = Client.ResolveDependency<ILocalizationManager>();
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(sectors.SelectedId, Is.EqualTo(1));
                    var selected = sectors.Children.SelectMany(child => child.Children).OfType<Label>().Single();
                    Assert.That(selected.Text, Does.Contain(language == "ru-RU" ? "ЛКП №" : "APC #"));
                    Assert.That(selected.Text, Does.Contain("Engineering"));
                    Assert.That(window.FindControl<Label>("Network").Text, Is.EqualTo(loc.GetString("malf-ai-complete")));
                    foreach (var control in new[] { "StartFinaleButton", "Monitor", "Accelerator", "Lights", "Lockdown", "Cameras" })
                        Assert.That(window.FindControl<Button>(control).Text, Does.Not.Contain("malf-ai-"), control);
                }
            }
            finally
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
            }
        });
    }
}
