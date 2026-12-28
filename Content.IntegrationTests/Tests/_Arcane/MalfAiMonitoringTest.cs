#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private async Task ClickButton(BaseButton button)
    {
        await Client.WaitAssertion(() =>
        {
            Assert.That(button.VisibleInTree, Is.True, button.Name);
            Assert.That(button.Disabled, Is.False, button.Name);
            button.Mode = BaseButton.ActionMode.Press;
        });
        await Client.DoGuiEvent(button, new GUIBoundKeyEventArgs(
            EngineKeyFunctions.UIClick, BoundKeyState.Down, default, default, default, default));
        await Client.DoGuiEvent(button, new GUIBoundKeyEventArgs(
            EngineKeyFunctions.UIClick, BoundKeyState.Up, default, default, default, default));
    }

    private enum ShopTab { Actions, Modules, Finale }

    private static void SelectShopTab(MalfAiWindow window, ShopTab tab)
    {
        var tabs = window.FindControl<TabContainer>("SectionTabs");
        Assert.That(tabs.VisibleInTree, Is.True);
        tabs.CurrentTab = (int) tab;
        foreach (var page in Enum.GetValues<ShopTab>())
            Assert.That(window.FindControl<ScrollContainer>($"{page}Tab").VisibleInTree, Is.EqualTo(page == tab));
        Assert.That(window.FindControl<OptionButton>("SectorSelection").VisibleInTree, Is.True);
    }

    private static void CheckShopLayout(MalfAiWindow window, Control target)
    {
        var bounds = UIBox2.FromDimensions(Vector2.Zero, new Vector2(540, 560));
        window.SetSize = bounds.Size;
        for (Control? child = target; child != null; child = child.Parent)
        {
            child.InvalidateMeasure();
            child.InvalidateArrange();
            if (child == window)
                break;
        }
        window.Measure(bounds.Size);
        window.Arrange(bounds);
        Assert.That(window.Size, Is.EqualTo(bounds.Size));
        Assert.That(window.DesiredSize.X, Is.LessThanOrEqualTo(bounds.Width));
        Assert.That(window.DesiredSize.Y, Is.LessThanOrEqualTo(bounds.Height));
        Assert.That(target.VisibleInTree, Is.True);
        Assert.That(target.Size.Y, Is.Positive);
        Assert.That(target.Size.X, Is.InRange(1f, bounds.Width));
    }

    [Test]
    public async Task StealthTelemetryCountsOnlyUnmaskedLinks()
    {
        var second = await StartDeception(MalfAiSpecialization.Stealth);
        EntityUid third = default, fourth = default;
        await Server.WaitAssertion(() =>
        {
            third = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(1, 0)));
            fourth = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(3, 0)));
            Capture(second);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(third));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Decoy);
            Assert.That(ExtraLoad(fourth), Is.EqualTo(2500d));
            Assert.That(ExtraLoad(second), Is.Zero);
            Capture(fourth);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Decoy, Is.Null);
            Assert.That(ExtraLoad(second), Is.EqualTo(2500d));
            UseDeception(MalfAiModule.Mask);
            Assert.That(_rule.Links, Has.Count.EqualTo(4));
            foreach (var apc in new[] { _apc, second, third, fourth })
                Assert.That(ExtraLoad(apc), Is.Zero);

            StartFinale();
            Assert.That(_rule.Mask, Is.Null);
            Assert.That(ExtraLoad(_apc), Is.EqualTo(2500d));
            Assert.That(ExtraLoad(second), Is.EqualTo(2500d));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(fourth);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Assert.That(ExtraLoad(second), Is.Zero));
    }

    [Test]
    public async Task PowerMonitoringTelemetryAndFinaleFlag()
    {
        await StartNetwork();
        EntityUid second = default, console = default, user = default;
        EntityUid capturedConsole = default, spareApc = default;
        var ui = SEntMan.System<SharedUserInterfaceSystem>();
        const PowerMonitoringConsoleUiKey key = PowerMonitoringConsoleUiKey.Key;
        await Server.WaitAssertion(() =>
        {
            OpenShop();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
            Assert.That(((MalfAiState) _rule.Window.GetNewState()).Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            console = SEntMan.SpawnAttachedTo("ComputerPowerMonitoring", _center.Offset(new Vector2(1, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
            user = SpawnAtCenter("MobHuman");
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedPowerReceiverSystem>().IsPowered(console), Is.True);
            Assert.That(ui.TryOpenUi(console, key, user), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(console, new PowerMonitoringConsoleMessage(null, PowerMonitoringConsoleGroup.APC));
        });

        PowerMonitoringConsoleBoundInterfaceState Read(bool rogue)
        {
            Assert.That(ui.IsUiOpen(console, key, user), Is.True, "Telemetry must come from an operational console.");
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
            _role.Cpu = 40;
            UseDeception(MalfAiModule.Decoy);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            var decoy = Read(false);
            Assert.That(Load(decoy, _apc), Is.EqualTo(Load(baseline, _apc)).Within(0.01));
            Assert.That(Load(decoy, second), Is.EqualTo(Load(baseline, second) + 2500).Within(0.01));
            Assert.That(decoy.TotalLoads, Is.EqualTo(baseline.TotalLoads + 2500).Within(0.01));
            Assert.That(SComp<PowerNetworkBatteryComponent>(second).CurrentSupply, Is.LessThan(2500));
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(second), Is.False);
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
            UseDeception(MalfAiModule.Mask);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            var masked = Read(false);
            Assert.That(Load(masked, _apc), Is.EqualTo(Load(baseline, _apc)).Within(0.01));
            Assert.That(Load(masked, second), Is.EqualTo(Load(baseline, second) + 2500).Within(0.01));
            Assert.That(masked.TotalLoads, Is.EqualTo(baseline.TotalLoads + 2500).Within(0.01));

            // Transmission isolates workstations (including power monitoring consoles) in its compromised domains.
            // Observe the station's telemetry from a genuinely uncaptured circuit instead of a stale closed UI.
            capturedConsole = console;
            spareApc = SpawnInSector("APCBasic", 3);
            console = SpawnInSector("ComputerPowerMonitoring", 3);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
            user = SpawnInSector("MobHuman", 3);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(console).Provider?.Owner, Is.EqualTo(spareApc));
            Assert.That(_rule.Links.ContainsKey(spareApc), Is.False);
            Assert.That(ui.TryOpenUi(console, key, user), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(console, new PowerMonitoringConsoleMessage(null, PowerMonitoringConsoleGroup.APC));
            StartFinale();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiMachineIsolationComponent>(capturedConsole), Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiMachineIsolationComponent>(console), Is.False);
            Assert.That(DeceptionState().Sectors.Single(s => s.Apc == _netApc).Masked, Is.False);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            var duringTransmission = Read(true);
            foreach (var uid in new[] { _apc, second })
            {
                // Blackout changes actual demand. The reported anomaly must remain virtual,
                // exactly 2.5 kW above the physical APC supply (the monitor's normal PowerValue source).
                var actualSupply = SComp<PowerNetworkBatteryComponent>(uid).CurrentSupply;
                Assert.That(actualSupply, Is.LessThan(2500f));
                Assert.That(Load(duringTransmission, uid), Is.EqualTo(actualSupply + 2500d).Within(0.01));
            }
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
    public async Task WindowConfirmsTransmissionAndClearsStaleChoices()
    {
        MalfAiWindow window = null!;
        Button start = null!, confirm = null!;
        var launches = 0;
        var key = new MalfAiSector(new NetEntity(10), "Engineering", Selected: true);
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Capacity = 80,
            Links = 1,
            Required = 1,
            FinaleCount = 1,
            FinaleLimit = 1,
            HoldRemaining = 150,
            TransmissionDuration = 150,
            RequiredFragmentCount = 1,
            Fragments = 1,
            CanTransmit = true,
            Sectors = [key with { Fragment = true }],
        };
        await Client.WaitPost(() =>
        {
            window = new MalfAiWindow();
            window.StartTransmission += targets =>
            {
                Assert.That(targets, Is.EqualTo(new[] { new NetEntity(11) }));
                launches++;
            };
            window.OpenCentered();
            window.UpdateState(state);
            start = window.FindControl<Button>("StartTransmissionButton");
            confirm = window.FindControl<Button>("ConfirmLaunch");
        });
        try
        {
            await Client.WaitAssertion(() =>
            {
                SelectShopTab(window, ShopTab.Finale);
                Assert.That(ControlDescendants(window).OfType<Button>().Any(b => b.Name == "StartFinaleButton"), Is.False);
                var loc = Client.ResolveDependency<ILocalizationManager>();
                Assert.That(start.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-transmit-button", ("seconds", 150))));
                state.Fragments = 0;
                state.CanTransmit = false;
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.True, "Key APC count alone does not unlock a second victory path.");
                state.Fragments = 1;
                state.CanTransmit = true;
                window.UpdateState(state);
            });
            await ClickButton(start);
            await Client.WaitAssertion(() =>
            {
                state.Cpu++;
                window.UpdateState(state);
                CheckShopLayout(window, confirm);
                Assert.That(launches, Is.Zero);
                Assert.That(window.FindControl<RichTextLabel>("LaunchWarning").Text,
                    Is.EqualTo(Client.ResolveDependency<ILocalizationManager>().GetString("malf-ai-ui-confirm-transmission",
                        ("count", 1), ("required", 1), ("seconds", 150))));
                SelectShopTab(window, ShopTab.Actions);
                SelectShopTab(window, ShopTab.Finale);
                Assert.That(confirm.VisibleInTree, Is.False);
            });
            await ClickButton(start);
            await Client.WaitAssertion(() =>
            {
                state.Sectors = [key with { Apc = new NetEntity(11), Fragment = true }];
                window.UpdateState(state);
                Assert.That(confirm.VisibleInTree, Is.False);
                Assert.That(launches, Is.Zero);
            });
            await ClickButton(start);
            await ClickButton(confirm);
            await Client.WaitAssertion(() =>
            {
                Assert.That(launches, Is.EqualTo(1));
                Assert.That(confirm.VisibleInTree, Is.False);
                state.Route = MalfAiRoute.Extraction;
                window.UpdateState(state);
            });
            await ClickButton(start);
            await Client.WaitAssertion(() => Assert.That(launches, Is.EqualTo(2)));
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task BorgWindowRevokesAnInvalidOfferAndKeepsSubmittedRevision()
    {
        MalfAiBorgWindow window = null!;
        Button accept = null!;
        var offer = new MalfAiBorgState { Valid = true, Revision = 1, Remaining = 15 };
        await Client.WaitPost(() =>
        {
            window = new MalfAiBorgWindow();
            window.OpenCentered();
            window.UpdateState(offer);
            accept = window.FindControl<Button>("AcceptButton");
        });
        try
        {
            await ClickButton(accept);
            await Client.WaitAssertion(() =>
            {
                window.UpdateState(new MalfAiBorgState());
                Assert.That(accept.VisibleInTree, Is.False);
                Assert.That(window.FindControl<Button>("DeclineButton").Disabled, Is.True);
                window.UpdateState(offer);
                Assert.That(accept.Disabled, Is.True);
                window.UpdateState(new MalfAiBorgState { Valid = true, Revision = 2, Linked = true });
                var leave = window.FindControl<Button>("LeaveButton");
                Assert.That(leave.VisibleInTree, Is.True);
                Assert.That(leave.Disabled, Is.False);
                window.UpdateState(new MalfAiBorgState());
                Assert.That(leave.VisibleInTree, Is.False);
                Assert.That(leave.Disabled, Is.True);
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task WindowRendersPhasesSectorsAbilitiesAndLocale()
    {
        MalfAiWindow window = null!;
        string culture = string.Empty;
        var submitted = new List<MalfAiSpecialization>();
        BoxContainer setup = null!;
        PanelContainer summary = null!;
        BoxContainer operations = null!;
        Button stealth = null!;
        Button expansion = null!;
        Button control = null!;
        Button confirm = null!;
        RichTextLabel confirmHint = null!;
        Label active = null!;
        RichTextLabel effect = null!;
        Button start = null!;
        Button toggle = null!;
        RichTextLabel hint = null!;
        RichTextLabel capture = null!;
        Label network = null!;
        OptionButton sectors = null!;
        Button monitor = null!;
        Button accelerator = null!;
        RichTextLabel acceleratorHint = null!;
        Button lights = null!;
        Button lockdown = null!;
        RichTextLabel lockdownHint = null!;
        Button cameras = null!;
        RichTextLabel camerasHint = null!;
        RichTextLabel lightsHint = null!;

        await Client.WaitPost(() =>
        {
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            window = new MalfAiWindow();
            window.Specialize += spec => submitted.Add(spec);
            window.OpenCentered();
            setup = window.FindControl<BoxContainer>("SpecializationSetup");
            summary = window.FindControl<PanelContainer>("SpecializationSummary");
            operations = window.FindControl<BoxContainer>("OperationsSection");
            stealth = window.FindControl<Button>("StealthOption");
            expansion = window.FindControl<Button>("ExpansionOption");
            control = window.FindControl<Button>("ControlOption");
            confirm = window.FindControl<Button>("ConfirmSpecialization");
            confirmHint = window.FindControl<RichTextLabel>("ConfirmHint");
            active = window.FindControl<Label>("SpecializationActive");
            effect = window.FindControl<RichTextLabel>("SpecializationEffect");
            start = window.FindControl<Button>("StartTransmissionButton");
            toggle = window.FindControl<Button>("ToggleLink");
            hint = window.FindControl<RichTextLabel>("SelectionHint");
            capture = window.FindControl<RichTextLabel>("Capture");
            network = window.FindControl<Label>("Network");
            sectors = window.FindControl<OptionButton>("SectorSelection");
            monitor = window.FindControl<Button>("Monitor");
            accelerator = window.FindControl<Button>("Accelerator");
            acceleratorHint = window.FindControl<RichTextLabel>("AcceleratorHint");
            lights = window.FindControl<Button>("Lights");
            lightsHint = window.FindControl<RichTextLabel>("LightsHint");
            lockdown = window.FindControl<Button>("Lockdown");
            lockdownHint = window.FindControl<RichTextLabel>("LockdownHint");
            cameras = window.FindControl<Button>("Cameras");
            camerasHint = window.FindControl<RichTextLabel>("CamerasHint");
        });

        try
        {
            var eng = new MalfAiSector(new NetEntity(10), "Engineering");
            var med = new MalfAiSector(new NetEntity(11), "Medbay");
            var sci = new MalfAiSector(new NetEntity(12), "Science");
            var engKey = eng with { Selected = true };
            var medKey = med with { Selected = true };
            var loc = Client.ResolveDependency<ILocalizationManager>();

            var state = new MalfAiState
            {
                Specialization = MalfAiSpecialization.None,
                Cpu = 50, Capacity = 80, Links = 1, LiveLinks = 1, Required = 4, HoldRemaining = 150,
                TransmissionDuration = 150, RequiredFragmentCount = 2,
                FinaleCount = 1, FinaleLimit = 6,
                AcceleratorUnlock = 3, LockdownUnlock = 2,
                MonitorCost = 10, AcceleratorCost = 18, LightsCost = 12, LockdownCost = 20, CamerasCost = 15,
                IncomeInterval = 15, IncomeLimit = 5, CaptureDuration = 15, AcceleratedDuration = 9,
                LightsDuration = 18, LightsCooldown = 35, LockdownDuration = 20, LockdownCooldown = 60,
                CamerasCooldown = 45, CameraLimit = 6, CameraRadius = 14,
                Sectors = [engKey],
            };

            await Client.WaitAssertion(() =>
            {
                window.UpdateState(state);
                Assert.That(setup.Visible, Is.True);
                Assert.That(window.FindControl<TabContainer>("SectionTabs").VisibleInTree, Is.False);
                Assert.That(sectors.VisibleInTree, Is.False);
                Assert.That(lights.VisibleInTree || monitor.VisibleInTree || start.VisibleInTree, Is.False);
                CheckShopLayout(window, confirm);
                Assert.That(summary.Visible, Is.False);
                Assert.That(operations.Visible, Is.False);
                Assert.That(confirm.Disabled, Is.True);
                Assert.That(sectors.Disabled, Is.True);
                Assert.That(start.Disabled, Is.True);
                Assert.That(monitor.Disabled, Is.True);
                Assert.That(accelerator.Disabled, Is.True);
                Assert.That(lights.Disabled, Is.True);
                Assert.That(lockdown.Disabled, Is.True);
                Assert.That(cameras.Disabled, Is.True);
                Assert.That(toggle.Visible, Is.False);
                Assert.That(hint.Visible, Is.False);
                Assert.That(capture.Text, Is.EqualTo(loc.GetString("malf-ai-specialization-required")));

                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(stealth.Text, Is.EqualTo(loc.GetString("malf-ai-spec-stealth-name")));
                    Assert.That(expansion.Text, Is.EqualTo(loc.GetString("malf-ai-spec-expansion-name")));
                    Assert.That(control.Text, Is.EqualTo(loc.GetString("malf-ai-spec-control-name")));
                    Assert.That(window.FindControl<RichTextLabel>("StealthSummary").Text,
                        Is.EqualTo(loc.GetString("malf-ai-spec-stealth-summary")));
                    Assert.That(window.FindControl<RichTextLabel>("ExpansionSummary").Text,
                        Is.EqualTo(loc.GetString("malf-ai-spec-expansion-summary")));
                    Assert.That(window.FindControl<RichTextLabel>("ControlSummary").Text,
                        Is.EqualTo(loc.GetString("malf-ai-spec-control-summary")));
                    Assert.That(confirmHint.Text, Is.EqualTo(loc.GetString("malf-ai-spec-confirm-idle")));
                    Assert.That(confirm.Text, Is.EqualTo(loc.GetString("malf-ai-spec-confirm-button-idle")));
                    Assert.That(capture.Text, Is.EqualTo(loc.GetString("malf-ai-specialization-required")));
                }
            });

            await ClickButton(stealth);
            await Client.WaitAssertion(() =>
            {
                Assert.That(stealth.Pressed, Is.True);
                Assert.That(expansion.Pressed, Is.False);
                Assert.That(control.Pressed, Is.False);
                Assert.That(confirm.Disabled, Is.False);
                Assert.That(submitted, Is.Empty);

                foreach (var language in new[] { "ru-RU", "en-US" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    var stealthName = loc.GetString("malf-ai-spec-stealth-name");
                    Assert.That(stealth.Pressed, Is.True);
                    Assert.That(confirmHint.Text, Is.EqualTo(loc.GetString("malf-ai-spec-confirm-hint", ("spec", stealthName))));
                    Assert.That(confirm.Text, Is.EqualTo(loc.GetString("malf-ai-spec-confirm-button", ("spec", stealthName))));
                }
            });

            await ClickButton(expansion);
            await Client.WaitAssertion(() =>
            {
                Assert.That(stealth.Pressed, Is.False);
                Assert.That(expansion.Pressed, Is.True);
                Assert.That(control.Pressed, Is.False);
                Assert.That(confirm.Disabled, Is.False);
                Assert.That(submitted, Is.Empty);
            });

            await ClickButton(confirm);
            await Client.WaitAssertion(() =>
            {
                Assert.That(submitted, Is.EqualTo(new[] { MalfAiSpecialization.Expansion }));
                Assert.That(stealth.Disabled, Is.True);
                Assert.That(expansion.Disabled, Is.True);
                Assert.That(control.Disabled, Is.True);
                Assert.That(confirm.Disabled, Is.True);
                Assert.That(operations.Visible, Is.False, "Wait for server confirmation before unlocking operations.");

                window.UpdateState(state);
                Assert.That(stealth.Disabled, Is.False);
                Assert.That(expansion.Disabled, Is.False);
                Assert.That(control.Disabled, Is.False);
                Assert.That(confirm.Disabled, Is.False);
                Assert.That(operations.Visible, Is.False);
            });

            await Client.WaitAssertion(() =>
            {
                state.Specialization = MalfAiSpecialization.Stealth;
                state.IncomeInterval = 20;
                // Two breakers are off, but the network has not pruned the links yet.
                state.Links = 3;
                state.LiveLinks = 1;
                state.ProtocolUnlock = 2;
                state.ProtocolCost = 10;
                state.Cpu = 50;
                state.AcceleratorUnlock = 3;
                state.LockdownUnlock = 2;
                window.UpdateState(state);
                Assert.That(setup.Visible, Is.False);
                Assert.That(summary.Visible, Is.True);
                Assert.That(operations.Visible, Is.True);
                Assert.That(monitor.Disabled, Is.False);
                Assert.That(lights.Disabled, Is.False);
                Assert.That(cameras.Disabled, Is.False);
                Assert.That(lockdown.Disabled, Is.True);
                Assert.That(accelerator.Disabled, Is.True);
                Assert.That(lockdown.Text, Does.Contain("1 / 2"));
                Assert.That(accelerator.Text, Does.Contain("1 / 3"));
                var protocol = window.FindControl<Button>("Protocol");
                Assert.That(protocol.Disabled, Is.True);
                Assert.That(protocol.Text, Does.Contain("1 / 2"));
                Assert.That(window.FindControl<RichTextLabel>("Balance").Text,
                    Is.EqualTo(loc.GetString("malf-ai-cpu", ("cpu", 50), ("capacity", 80),
                        ("links", 3), ("interval", 20), ("limit", 5))));
                foreach (var name in new[] { "LockdownReason", "AcceleratorReason", "ProtocolReason" })
                {
                    Assert.That(window.FindControl<RichTextLabel>(name).Text,
                        Is.EqualTo(loc.GetString("malf-ai-ui-reason-links", ("count", 1),
                            ("required", name == "AcceleratorReason" ? 3 : 2))), name);
                }

                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(active.Text, Is.EqualTo(loc.GetString("malf-ai-spec-active",
                        ("spec", loc.GetString("malf-ai-spec-stealth-name")))));
                    Assert.That(effect.Text, Is.EqualTo(loc.GetString("malf-ai-spec-stealth-active", ("interval", 20))));
                    Assert.That(lockdown.Text, Is.EqualTo(loc.GetString("malf-ai-lockdown-locked",
                        ("cost", 20), ("count", 1), ("required", 2))));
                    Assert.That(accelerator.Text, Is.EqualTo(loc.GetString("malf-ai-accelerator-locked",
                        ("cost", 18), ("count", 1), ("required", 3))));
                    Assert.That(lockdownHint.Text, Is.EqualTo(loc.GetString("malf-ai-lockdown-hint-unlock",
                        ("duration", 20), ("cooldown", 60), ("required", 2))));
                    Assert.That(acceleratorHint.Text, Is.EqualTo(loc.GetString("malf-ai-accelerator-hint-unlock",
                        ("normal", 15), ("fast", 9), ("required", 3))));
                }

                state.LiveLinks = 2;
                state.CanBuyProtocol = true;
                window.UpdateState(state);
                Assert.That(protocol.Disabled, Is.False);
                Assert.That(lockdown.Disabled, Is.False);
                Assert.That(accelerator.Disabled, Is.True);
                Assert.That(accelerator.Text, Does.Contain("2 / 3"));

                state.LiveLinks = 3;
                state.Cpu = 10;
                state.SnapshotCost = 20;
                window.UpdateState(state);
                var backupReason = window.FindControl<RichTextLabel>("BackupReason");
                Assert.That(backupReason.Text, Is.EqualTo(loc.GetString("malf-ai-ui-reason-cpu",
                    ("missing", 10), ("cpu", 10), ("cost", 20))));
                state.SnapshotStored = true;
                window.UpdateState(state);
                Assert.That(backupReason.Visible, Is.False);
                Assert.That(window.FindControl<RichTextLabel>("BackupStatus").Text,
                    Is.EqualTo(loc.GetString("malf-ai-snapshot-stored")));
                state.SnapshotStored = false;
                state.SnapshotSpent = true;
                window.UpdateState(state);
                Assert.That(backupReason.Visible, Is.False);
                Assert.That(window.FindControl<RichTextLabel>("BackupStatus").Text,
                    Is.EqualTo(loc.GetString("malf-ai-snapshot-spent")));
                Assert.That(accelerator.Disabled, Is.True);
                Assert.That(accelerator.Text, Is.EqualTo(loc.GetString("malf-ai-accelerator", ("cost", 18))));

                state.Cpu = 50;
                window.UpdateState(state);
                Assert.That(accelerator.Disabled, Is.False);

                state.Accelerator = true;
                state.Links = 1;
                state.LiveLinks = 1;
                state.CanBuyProtocol = false;
                window.UpdateState(state);
                Assert.That(accelerator.Text, Is.EqualTo(loc.GetString("malf-ai-accelerator-installed")));
                Assert.That(accelerator.Disabled, Is.True);
                Assert.That(lockdown.Disabled, Is.True);
                Assert.That(lockdown.Text, Does.Contain("1 / 2"));

                state.Accelerator = false;
                state.Specialization = MalfAiSpecialization.Expansion;
                state.IncomeInterval = 15;
                state.CaptureDuration = 12;
                state.AcceleratedDuration = 7;
                state.Required = 1;
                state.ProtocolUnlock = 1;
                state.CanBuyProtocol = true;
                state.AcceleratorUnlock = 1;
                state.LockdownUnlock = 1;
                window.UpdateState(state);
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(active.Text, Is.EqualTo(loc.GetString("malf-ai-spec-active",
                        ("spec", loc.GetString("malf-ai-spec-expansion-name")))));
                    Assert.That(effect.Text, Is.EqualTo(loc.GetString("malf-ai-spec-expansion-active",
                        ("normal", 12), ("fast", 7))));
                    Assert.That(acceleratorHint.Text, Is.EqualTo(loc.GetString("malf-ai-accelerator-hint-unlock",
                        ("normal", 12), ("fast", 7), ("required", 1))));
                    Assert.That(lockdownHint.Text, Is.EqualTo(loc.GetString("malf-ai-lockdown-hint-unlock",
                        ("duration", 20), ("cooldown", 60), ("required", 1))));
                }

                state.Specialization = MalfAiSpecialization.Control;
                state.Cpu = 5;
                state.ProtocolUnlock = 2;
                state.CanBuyProtocol = false;
                state.Links = 1;
                state.Required = 2;
                state.HoldRemaining = 150;
                state.FinaleCount = 1;
                state.FinaleLimit = 4;
                state.AcceleratorUnlock = 2;
                state.LockdownUnlock = 2;
                state.CaptureDuration = 18;
                state.AcceleratedDuration = 11;
                state.LightsCooldown = 28;
                state.LockdownCooldown = 48;
                state.CamerasCooldown = 36;
                state.Sectors = [engKey];
                window.UpdateState(state);
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(active.Text, Is.EqualTo(loc.GetString("malf-ai-spec-active",
                        ("spec", loc.GetString("malf-ai-spec-control-name")))));
                    Assert.That(effect.Text, Is.EqualTo(loc.GetString("malf-ai-spec-control-active",
                        ("lights", 28), ("lockdown", 48), ("cameras", 36), ("normal", 18), ("fast", 11))));
                    Assert.That(lightsHint.Text, Does.Contain("28"));
                    Assert.That(lockdownHint.Text, Does.Contain("48"));
                    Assert.That(camerasHint.Text, Does.Contain("36"));
                }

                Assert.That(start.Disabled, Is.True);
                Assert.That(monitor.Disabled, Is.True);
                Assert.That(lights.Disabled, Is.True);

                state.Cpu = 25;
                state.Links = 2;
                state.LiveLinks = 2;
                state.CanBuyProtocol = true;
                state.CamerasRemaining = 12;
                state.Sectors = [med, engKey];
                SelectShopTab(window, ShopTab.Finale);
                window.UpdateState(state);
                Assert.That(window.FindControl<TabContainer>("SectionTabs").CurrentTab, Is.EqualTo(2));
                CheckShopLayout(window, start);
                Assert.That(sectors.Disabled, Is.False);
                Assert.That(sectors.SelectedId, Is.EqualTo(1), "Keep the selected APC when the list is reordered.");
                Assert.That(start.Disabled, Is.True, "Enough linked APCs alone must not start an incomplete selection.");
                Assert.That(network.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-network-extraction",
                    ("count", 1), ("required", 2), ("fragments", 0), ("requiredFragments", 2), ("seconds", 150))));
                Assert.That(cameras.Disabled, Is.True);
                Assert.That(lights.Disabled, Is.False);
                Assert.That(window.FindControl<RichTextLabel>("CamerasReason").Text,
                    Is.EqualTo(loc.GetString("malf-ai-ui-cooldown-cost", ("cost", state.CamerasCost))));
                Assert.That(toggle.Visible, Is.True);
                Assert.That(hint.Visible, Is.True);

                state.FinaleCount = 2;
                state.Sectors = [medKey, engKey];
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.True, "An otherwise ready APC selection still needs the data fragments.");
                state.Fragments = 2;
                state.CanTransmit = true;
                state.Sectors = [medKey with { Fragment = true }, engKey with { Fragment = true }];
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.False);
                Assert.That(toggle.Visible, Is.True);
                Assert.That(toggle.Disabled, Is.False);

                state.Route = MalfAiRoute.Extraction;
                state.RetryRemaining = 30;
                state.FinaleCount = 1;
                state.CanTransmit = false;
                state.Sectors = [med, engKey];
                window.UpdateState(state);
                state.FinaleCount = 2;
                state.CanTransmit = true;
                state.Sectors = [medKey with { Fragment = true }, engKey with { Fragment = true }];
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.True, "Retry cooldown must block a ready selection.");
                Assert.That(start.Text, Does.Contain("30"));
                Assert.That(toggle.Visible, Is.True);

                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(sectors.SelectedId, Is.EqualTo(1));
                    Assert.That(window.FindControl<TabContainer>("SectionTabs").CurrentTab, Is.EqualTo(2));
                    CheckShopLayout(window, start);
                    var selected = sectors.Children.SelectMany(child => child.Children).OfType<Label>().Single();
                    Assert.That(selected.Text, Does.Contain(language == "ru-RU" ? "Ключевой · " : "Key · "));
                    Assert.That(selected.Text, Does.Contain(language == "ru-RU" ? "ЛКП №" : "APC #"));
                    Assert.That(selected.Text, Does.Contain("Engineering"));
                    Assert.That(hint.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-selection-extraction",
                        ("count", state.FinaleCount), ("required", state.Required), ("max", state.FinaleLimit))));
                    Assert.That(toggle.Text, Is.EqualTo(loc.GetString("malf-ai-finale-remove")));
                    Assert.That(toggle.Text, Does.Contain(language == "ru-RU" ? "Исключить" : "Remove"));
                    Assert.That(start.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-transmit-retry", ("seconds", 30))));
                    Assert.That(network.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-network-extraction",
                        ("count", state.FinaleCount), ("required", state.Required), ("fragments", state.Fragments),
                        ("requiredFragments", state.RequiredFragmentCount), ("seconds", state.TransmissionDuration))));
                    Assert.That(start.Text, Does.Contain("30"));
                    foreach (var needed in new[] { 1, 2, 3 })
                    {
                        var announcement = loc.GetString("malf-ai-transmission-start", ("seconds", 150), ("needed", needed));
                        Assert.That(announcement, Does.Contain("150").And.Contain(needed.ToString()));
                    }
                    Assert.That(loc.GetString("malf-ai-finale-areas", ("areas", "Engineering")), Does.Contain("Engineering"));
                }

                state.RetryRemaining = 0;
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.False);
                Assert.That(network.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-network-extraction-ready",
                    ("count", state.FinaleCount), ("required", state.Required), ("fragments", state.Fragments),
                    ("requiredFragments", state.RequiredFragmentCount), ("seconds", state.TransmissionDuration))));
                state.Finalizing = true;
                state.CanBuyProtocol = false;
                state.HoldRemaining = 145;
                state.Links = 3;
                state.LiveLinks = 3;
                state.Sectors = [medKey, engKey, sci];
                window.UpdateState(state);
                Assert.That(start.Disabled, Is.True);
                Assert.That(start.Text, Does.Contain("145"));
                Assert.That(toggle.Visible, Is.False, "Key APC selection is locked during the finale.");
                Assert.That(hint.Visible, Is.False);
                Assert.That(network.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-network-transmitting",
                    ("count", state.FinaleCount), ("required", state.Required), ("seconds", state.HoldRemaining))));
                var siege = window.FindControl<Button>("Siege");
                var reason = window.FindControl<RichTextLabel>("SiegeReason");
                Assert.That(siege.Disabled, Is.True);
                Assert.That(reason.Text, Is.EqualTo(loc.GetString("malf-ai-ui-siege-locked")));
                state.SiegeUnlocked = true;
                state.Cpu = MalfAiState.SiegeCost - 1;
                window.UpdateState(state);
                Assert.That(siege.Disabled, Is.True);
                Assert.That(reason.Text, Is.EqualTo(loc.GetString("malf-ai-ui-reason-cpu",
                    ("missing", 1), ("cpu", state.Cpu), ("cost", MalfAiState.SiegeCost))));
                state.Cpu++;
                window.UpdateState(state);
                Assert.That(siege.Disabled, Is.False);
                Assert.That(reason.Visible, Is.False);
                state.SiegeUsed = true;
                window.UpdateState(state);
                Assert.That(siege.Disabled, Is.True);
                Assert.That(window.FindControl<RichTextLabel>("SiegeHint").Visible, Is.False);

                state.Finalizing = false;
                state.Completed = true;
                state.FinaleCount = 0;
                state.HoldRemaining = 0;
                state.Sectors = [med, eng, sci];
                window.UpdateState(state);
                Assert.That(accelerator.Disabled, Is.True);
                Assert.That(lockdown.Disabled, Is.True);
                Assert.That(protocol.Disabled, Is.True);
                Assert.That(window.FindControl<RichTextLabel>("ProtocolReason").Text,
                    Is.EqualTo(loc.GetString("malf-ai-ui-reason-protocol-completed")));
                Assert.That(start.Disabled, Is.True);
                Assert.That(toggle.Visible, Is.False);
                Assert.That(hint.Visible, Is.False);
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(sectors.SelectedId, Is.EqualTo(1));
                    var selected = sectors.Children.SelectMany(child => child.Children).OfType<Label>().Single();
                    Assert.That(selected.Text, Does.Contain(language == "ru-RU" ? "ЛКП №" : "APC #"));
                    Assert.That(selected.Text, Does.Contain("Engineering"));
                    Assert.That(network.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-complete-extraction")));
                    foreach (var controlName in new[] { "StartTransmissionButton", "Monitor", "Accelerator", "Lights", "Lockdown", "Cameras" })
                        Assert.That(window.FindControl<Button>(controlName).Text, Does.Not.Contain("malf-ai-"), controlName);
                }

                // Change language while the window is detached from CultureChanged.
                Client.CfgMan.SetCVar(CVars.LocCultureName, "en-US");
                Assert.That(active.Text, Does.Contain("Control"));
                window.Close();
                Client.CfgMan.SetCVar(CVars.LocCultureName, "ru-RU");
                window.OpenCentered();
                Assert.That(setup.Visible, Is.False);
                Assert.That(summary.Visible, Is.True);
                Assert.That(operations.Visible, Is.True);
                Assert.That(active.Text, Is.EqualTo(loc.GetString("malf-ai-spec-active",
                    ("spec", loc.GetString("malf-ai-spec-control-name")))));
                Assert.That(sectors.SelectedId, Is.EqualTo(1));
                var reopenedLabel = sectors.Children.SelectMany(child => child.Children).OfType<Label>().Single();
                Assert.That(reopenedLabel.Text, Does.Contain("ЛКП №"));
                Assert.That(reopenedLabel.Text, Does.Contain("Engineering"));
                Assert.That(window.FindControl<TabContainer>("SectionTabs").CurrentTab, Is.EqualTo(2));
                state.Sectors = [med];
                window.UpdateState(state);
                Assert.That(sectors.SelectedId, Is.EqualTo(-1));
                Assert.That(lights.Disabled, Is.True, "Ordinary sector abilities cannot start after the crisis ends.");
                Assert.That(sectors.Disabled, Is.False);
                state.Sectors = [];
                window.UpdateState(state);
                Assert.That(sectors.Disabled, Is.True);
                Assert.That(window.FindControl<TabContainer>("SectionTabs").CurrentTab, Is.EqualTo(2));
                SelectShopTab(window, ShopTab.Actions);
                Assert.That(lights.Disabled, Is.True);
                Assert.That(window.FindControl<RichTextLabel>("ActionsUnavailable").VisibleInTree, Is.True);
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task SpecializationEuiAuthorizationAndReopen()
    {
        await StartNetwork();
        await Server.WaitAssertion(OpenShop);
        await RunTicksSync(5);

        MalfAiWindow GetWindow() =>
            Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();

        await Client.WaitAssertion(() =>
        {
            var window = GetWindow();
            Assert.That(window.FindControl<BoxContainer>("SpecializationSetup").Visible, Is.True);
            Assert.That(window.FindControl<PanelContainer>("SpecializationSummary").Visible, Is.False);
            Assert.That(window.FindControl<BoxContainer>("OperationsSection").Visible, Is.False);
            Assert.That(window.FindControl<Button>("ConfirmSpecialization").Disabled, Is.True);
        });

        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            OpenShop();
        });
        await RunTicksSync(5);

        Button controlOption = null!;
        Button confirmButton = null!;
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow();
            Assert.That(window.FindControl<BoxContainer>("SpecializationSetup").Visible, Is.True);
            controlOption = window.FindControl<Button>("ControlOption");
            confirmButton = window.FindControl<Button>("ConfirmSpecialization");
            Assert.That(confirmButton.Disabled, Is.True);
        });

        await ClickButton(controlOption);
        await Client.WaitAssertion(() =>
        {
            Assert.That(controlOption.Pressed, Is.True);
            Assert.That(confirmButton.Disabled, Is.False);
        });
        await Server.WaitAssertion(() =>
            Assert.That(((MalfAiState) _rule.Window!.GetNewState()).Specialization, Is.EqualTo(MalfAiSpecialization.None)));

        await ClickButton(confirmButton);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var state = (MalfAiState) _rule.Window!.GetNewState();
            Assert.That(state.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(state.LightsCooldown, Is.EqualTo(28));
            Assert.That(state.LockdownCooldown, Is.EqualTo(48));
            Assert.That(state.CamerasCooldown, Is.EqualTo(36));
            Assert.That(state.AcceleratorUnlock, Is.EqualTo(Math.Min(3, state.Required)));
            Assert.That(state.LockdownUnlock, Is.EqualTo(Math.Min(2, state.Required)));

            _rule.Window.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Stealth));
            Assert.That(((MalfAiState) _rule.Window.GetNewState()).Specialization, Is.EqualTo(MalfAiSpecialization.Control));
        });

        await Client.WaitAssertion(() =>
        {
            var window = GetWindow();
            Assert.That(window.FindControl<BoxContainer>("SpecializationSetup").Visible, Is.False);
            Assert.That(window.FindControl<PanelContainer>("SpecializationSummary").Visible, Is.True);
            Assert.That(window.FindControl<BoxContainer>("OperationsSection").Visible, Is.True);
            Assert.That(window.FindControl<RichTextLabel>("LightsHint").Text, Does.Contain("28"));
            Assert.That(window.FindControl<RichTextLabel>("LockdownHint").Text, Does.Contain("48"));
            Assert.That(window.FindControl<RichTextLabel>("CamerasHint").Text, Does.Contain("36"));
            Assert.That(window.FindControl<Button>("Accelerator").Disabled, Is.True);
            Assert.That(window.FindControl<Button>("Lockdown").Disabled, Is.True);
        });

        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            OpenShop();
        });
        await RunTicksSync(5);

        var culture = string.Empty;
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow();
            var loc = Client.ResolveDependency<ILocalizationManager>();
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            try
            {
                Assert.That(window.FindControl<BoxContainer>("SpecializationSetup").Visible, Is.False);
                Assert.That(window.FindControl<PanelContainer>("SpecializationSummary").Visible, Is.True);
                Assert.That(window.FindControl<BoxContainer>("OperationsSection").Visible, Is.True);
                Assert.That(window.FindControl<RichTextLabel>("LightsHint").Text, Does.Contain("28"));
                Assert.That(window.FindControl<RichTextLabel>("LockdownHint").Text, Does.Contain("48"));
                Assert.That(window.FindControl<RichTextLabel>("CamerasHint").Text, Does.Contain("36"));
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(window.FindControl<Label>("SpecializationActive").Text,
                        Is.EqualTo(loc.GetString("malf-ai-spec-active",
                            ("spec", loc.GetString("malf-ai-spec-control-name")))));
                }
            }
            finally
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
            }
        });
    }

    private async Task PickSectorOption(OptionButton sectors, int index, int? expectedId = null)
    {
        Button item = null!;
        await Client.WaitAssertion(() =>
            item = ControlDescendants(sectors.OptionsScroll).OfType<Button>().ElementAt(index));
        await ClickButton(sectors);
        await ClickButton(item);
        await Client.WaitAssertion(() => Assert.That(sectors.SelectedId, Is.EqualTo(expectedId ?? index)));
    }

    private static IEnumerable<Control> ControlDescendants(Control root) =>
        root.Children.SelectMany(child => ControlDescendants(child).Prepend(child));

    [Test]
    public async Task ReopenDiagnosticsKeepsAvailableSectorAndRequiresSelectionAfterLoss()
    {
        await StartNetwork();
        EntityUid second = default;
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = 40;
            OpenShop();
        });
        await RunTicksSync(5);

        MalfAiWindow GetWindow() =>
            Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();

        MalfAiWindow firstWindow = null!;
        OptionButton sectors = null!;
        await Client.WaitAssertion(() =>
        {
            firstWindow = GetWindow();
            sectors = firstWindow.FindControl<OptionButton>("SectorSelection");
            Assert.That(sectors.ItemCount, Is.EqualTo(2));
            Assert.That(sectors.SelectedId, Is.Zero);
        });

        await PickSectorOption(sectors, 1);

        // Close via client window close and reopen through EUI.
        await Client.WaitPost(() => firstWindow.Close());
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Window, Is.Null);
            OpenShop();
        });
        await RunTicksSync(5);

        Button mask = null!;
        await Client.WaitAssertion(() =>
        {
            var reopened = GetWindow();
            Assert.That(reopened, Is.Not.SameAs(firstWindow));
            sectors = reopened.FindControl<OptionButton>("SectorSelection");
            Assert.That(sectors.SelectedId, Is.EqualTo(1));
            mask = reopened.FindControl<Button>("Mask");
        });

        // Prove actions on the reopened window target the preserved second APC, not index 0.
        await ClickButton(mask);
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Mask, Is.Not.Null);
            Assert.That(_rule.Mask!.Value.Apc, Is.EqualTo(second));
            _rule.Window!.Close();
            OpenShop();
        });
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
            Assert.That(GetWindow().FindControl<OptionButton>("SectorSelection").SelectedId, Is.EqualTo(1)));

        // A new EUI must forget a lost APC without silently targeting its neighbour.
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            SEntMan.System<ApcSystem>().ApcToggleBreaker(second);
        });
        await RunSeconds(0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(second), Is.False);
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            OpenShop();
        });
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            sectors = GetWindow().FindControl<OptionButton>("SectorSelection");
            Assert.That(sectors.ItemCount, Is.EqualTo(2));
            Assert.That(sectors.SelectedId, Is.EqualTo(-1));
            Assert.That(sectors.IsItemDisabled(0), Is.True);
            Assert.That(GetWindow().FindControl<Button>("Lights").Disabled, Is.True);
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.Null);
        });

        // Recapturing the previously dropped APC must not spuriously jump back to it on reopen.
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            SEntMan.System<ApcSystem>().ApcToggleBreaker(second);
        });
        await RunSeconds(0.25f);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(OpenShop);
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            sectors = GetWindow().FindControl<OptionButton>("SectorSelection");
            Assert.That(sectors.ItemCount, Is.EqualTo(3));
            Assert.That(sectors.SelectedId, Is.EqualTo(-1));
        });

        // Re-select index 1, then drop every APC so the empty state clears the remembered target.
        await PickSectorOption(sectors, 2, expectedId: 1);
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(second);
        });
        await RunSeconds(0.25f);
        await Server.WaitAssertion(OpenShop);
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            sectors = GetWindow().FindControl<OptionButton>("SectorSelection");
            Assert.That(sectors.Disabled, Is.True);
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.Null);
        });

        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(second);
        });
        await RunSeconds(0.25f);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(OpenShop);
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            sectors = GetWindow().FindControl<OptionButton>("SectorSelection");
            Assert.That(sectors.ItemCount, Is.EqualTo(3));
            Assert.That(sectors.SelectedId, Is.EqualTo(-1));
        });
        await PickSectorOption(sectors, 1, expectedId: 0);
    }

    [Test]
    public async Task RememberedSectorDoesNotLeakAcrossPlayersOrRounds()
    {
        await StartNetwork();
        EntityUid second = default;
        NetEntity netSecond = default;
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            netSecond = SEntMan.GetNetEntity(second);
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(OpenShop);
        await RunTicksSync(5);

        MalfAiWindow GetWindow() =>
            Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();

        OptionButton sectors = null!;
        await Client.WaitAssertion(() => sectors = GetWindow().FindControl<OptionButton>("SectorSelection"));
        await PickSectorOption(sectors, 1);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.EqualTo(netSecond)));

        // Detaching to another entity must clear the remembered sector even if the same APCs are recaptured.
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            var bystander = SpawnAtCenter("MobHuman");
            Server.PlayerMan.SetAttachedEntity(ServerSession, bystander);
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.Null));

        await Server.WaitAssertion(() => Server.PlayerMan.SetAttachedEntity(ServerSession, _brain));
        await RunSeconds(1.2f);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(OpenShop);
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            sectors = GetWindow().FindControl<OptionButton>("SectorSelection");
            Assert.That(sectors.ItemCount, Is.EqualTo(2));
            Assert.That(sectors.SelectedId, Is.Zero);
        });

        // Re-select index 1, then restart into a brand new round; selection must not carry over across rounds.
        await PickSectorOption(sectors, 1);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.EqualTo(netSecond)));
        await Server.WaitAssertion(() => _rule.Window!.Close());
        await RunTicksSync(5);

        // StartStation expects the mode to be off before it restarts the round.
        await Server.WaitAssertion(() => Config.SetCVar(ArcaneCVars.MalfAiEnabled, false));
        await StartNetwork();
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.Null));

        EntityUid roundTwoSecond = default;
        NetEntity netRoundTwoSecond = default;
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            roundTwoSecond = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            netRoundTwoSecond = SEntMan.GetNetEntity(roundTwoSecond);
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(roundTwoSecond));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(OpenShop);
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            sectors = GetWindow().FindControl<OptionButton>("SectorSelection");
            Assert.That(sectors.ItemCount, Is.EqualTo(2));
            Assert.That(sectors.SelectedId, Is.Zero);
        });

        // Re-select index 1, then disconnect and connect as a different player; selection must not carry over.
        await PickSectorOption(sectors, 1);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.EqualTo(netRoundTwoSecond)));
        await Server.WaitAssertion(() => _rule.Window!.Close());
        await RunTicksSync(5);

        var originalName = ServerSession!.Name;
        var net = Client.ResolveDependency<IClientNetManager>();
        await Client.WaitPost(() => net.ClientDisconnect("Switch Malf AI player"));
        await RunTicksSync(20);
        await Server.WaitAssertion(() => Assert.That(Server.PlayerMan.PlayerCount, Is.Zero));

        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => net.ClientConnect(null!, 0, "OtherMalfPlayer"));
        await RunTicksSync(20);
        await RunUntilSynced();
        await Server.WaitAssertion(() => Assert.That(ServerSession!.Name, Is.Not.EqualTo(originalName)));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.Null));

        await Client.WaitPost(() => net.ClientDisconnect("Restore Malf AI test player"));
        await RunTicksSync(20);
        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => net.ClientConnect(null!, 0, originalName));
        await RunTicksSync(20);
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.Null));
    }

    [Test]
    public async Task LongKeyFragmentSectorFitsSmallWindowAndExposesFullName()
    {
        MalfAiWindow window = null!;
        string culture = string.Empty;
        Label sectorLabel = null!;
        OptionButton sectors = null!;
        RichTextLabel details = null!;
        Label selectedLabel = null!;

        await Client.WaitPost(() =>
        {
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            window = new MalfAiWindow();
            window.OpenCentered();
            sectorLabel = window.FindControl<Label>("SectorLabel");
            sectors = window.FindControl<OptionButton>("SectorSelection");
            details = window.FindControl<RichTextLabel>("SectorDetails");
            selectedLabel = sectors.Children.SelectMany(child => child.Children).OfType<Label>().Single();
        });

        try
        {
            var cases = new[]
            {
                (Language: "ru-RU", Beacon: "Технологическое хранилище", Key: "Ключевой", Fragment: "Фрагмент", Masked: "Скрыт", Prefix: "ЛКП № "),
                (Language: "en-US", Beacon: "Technical Storage and Auxiliary Power", Key: "Key", Fragment: "Fragment", Masked: "Masked", Prefix: "APC #"),
            };

            foreach (var testCase in cases)
            {
                var shortSector = new MalfAiSector(new NetEntity(54115), "Bridge", Selected: true);
                var longFragmentSector = new MalfAiSector(new NetEntity(54116), testCase.Beacon, Selected: true, Fragment: true);
                var longOtherSector = new MalfAiSector(new NetEntity(54117), testCase.Beacon, Selected: true);
                var longMaskedSector = new MalfAiSector(new NetEntity(54118), testCase.Beacon, Selected: true, Masked: true, Fragment: true);
                var state = new MalfAiState
                {
                    Specialization = MalfAiSpecialization.Expansion,
                    Cpu = 80,
                    Capacity = 80,
                    Links = 4,
                    Required = 3,
                    HoldRemaining = 150,
                    FinaleCount = 4,
                    FinaleLimit = 4,
                    Fragments = 3,
                    RequiredFragmentCount = 3,
                    CanTransmit = true,
                    IncomeInterval = 15,
                    IncomeLimit = 5,
                    CaptureDuration = 12,
                    AcceleratedDuration = 7,
                    Sectors = [shortSector, longFragmentSector, longOtherSector, longMaskedSector],
                };

                await Client.WaitPost(() =>
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, testCase.Language);
                    window.UpdateState(state);
                });

                await PickSectorOption(sectors, 1);
                await Client.WaitAssertion(() =>
                {
                    CheckShopLayout(window, sectors);
                    CheckShopLayout(window, details);

                    Assert.That(sectors.GlobalRect.Top, Is.GreaterThanOrEqualTo(sectorLabel.GlobalRect.Bottom));
                    Assert.That(sectors.GlobalRect.Left, Is.GreaterThanOrEqualTo(window.GlobalRect.Left));
                    Assert.That(sectors.GlobalRect.Right, Is.LessThanOrEqualTo(window.GlobalRect.Right));
                    Assert.That(sectors.RectClipContent, Is.True);
                    Assert.That(selectedLabel.ClipText, Is.True);
                    Assert.That(selectedLabel.Align, Is.EqualTo(Label.AlignMode.Left));

                    var apc54116 = $"{testCase.Prefix}54116";
                    var apc54117 = $"{testCase.Prefix}54117";
                    var apc54118 = $"{testCase.Prefix}54118";

                    Assert.That(selectedLabel.Text, Does.Contain(testCase.Key));
                    Assert.That(selectedLabel.Text, Does.Contain(testCase.Fragment));
                    Assert.That(selectedLabel.Text, Does.Contain(apc54116));
                    Assert.That(sectors.ToolTip, Does.Contain(testCase.Key).And.Contain(testCase.Fragment)
                        .And.Contain(testCase.Beacon).And.Contain(apc54116));
                    Assert.That(details.VisibleInTree, Is.True);
                    Assert.That(details.Text, Is.EqualTo(sectors.ToolTip));

                    var optionButtons = ControlDescendants(sectors.OptionsScroll).OfType<Button>().ToList();
                    Assert.That(optionButtons, Has.Count.EqualTo(4));
                    foreach (var optionButton in optionButtons)
                    {
                        Assert.That(optionButton.ClipText, Is.True);
                        Assert.That(optionButton.TextAlign, Is.EqualTo(Label.AlignMode.Left));
                    }

                    Assert.That(optionButtons[1].Text, Does.Contain(testCase.Key).And.Contain(testCase.Fragment).And.Contain(apc54116));
                    Assert.That(optionButtons[1].ToolTip, Does.Contain(testCase.Beacon).And.Contain(apc54116));
                    Assert.That(optionButtons[2].Text, Does.Contain(testCase.Key).And.Contain(apc54117));
                    Assert.That(optionButtons[2].Text, Does.Not.Contain(testCase.Fragment));
                    Assert.That(optionButtons[2].ToolTip, Does.Contain(testCase.Beacon).And.Contain(apc54117));
                    Assert.That(optionButtons[3].Text, Does.Contain(testCase.Key).And.Contain(testCase.Fragment)
                        .And.Contain(testCase.Masked).And.Contain(apc54118));
                    Assert.That(optionButtons[3].ToolTip, Does.Contain(testCase.Beacon).And.Contain(apc54118));
                    var longName = string.Join(" ", Enumerable.Repeat(testCase.Beacon, 30));
                    state.Sectors[1] = longFragmentSector with { Beacon = longName };
                    window.UpdateState(state);
                    CheckShopLayout(window, details);
                    Assert.That(details.Text, Does.Contain(longName));
                    Assert.That(details.Parent!.Size.Y, Is.InRange(1f, 64f));
                    Assert.That(window.FindControl<TabContainer>("SectionTabs").Size.Y, Is.Positive);
                });

                await PickSectorOption(sectors, 0);
                await Client.WaitAssertion(() =>
                {
                    Assert.That(details.Visible, Is.False);
                    Assert.That(sectors.ToolTip, Does.Contain("Bridge").And.Contain("54115"));
                });
            }
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
                window.Dispose();
            });
        }
    }
}
