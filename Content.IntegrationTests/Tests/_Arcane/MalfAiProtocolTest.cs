#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.EntitySystems;
using Content.Shared.Doors.Systems;
using Content.Shared.Power.EntitySystems;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private void AssertProtocolRejected()
    {
        var balance = (_role.Cpu, _rule.CpuSpent);
        Assert.That(DeceptionState().CanBuyProtocol, Is.False);
        _rule.Window!.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Protocol));
        Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo(balance));
        Assert.That((_role.Protocol, DeceptionState().Protocol), Is.EqualTo((false, false)));
    }

    private void BuyProtocol()
    {
        var expected = (_role.Cpu - 10, _rule.CpuSpent + 10);
        var buy = new MalfAiPurchaseMessage(MalfAiModule.Protocol);
        Assert.That(DeceptionState().CanBuyProtocol, Is.True);
        _rule.Window!.HandleMessage(buy);
        Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo(expected));
        var state = DeceptionState();
        Assert.That((_role.Protocol, state.Protocol, state.CanBuyProtocol), Is.EqualTo((true, true, false)));
        _rule.Window.HandleMessage(buy);
        Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo(expected));
    }

    [Test]
    public async Task ProtocolRequiresSpecializationAndFundsBeforeTransmission()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            OpenShop();
            _role.Cpu = 10;
            _rule.TransmissionDuration = 0.3f;
            _rule.IncomeInterval = 100;
            AssertProtocolRejected();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Stealth));
            var state = DeceptionState();
            Assert.That((state.ProtocolCost, state.ProtocolUnlock), Is.EqualTo((10, 1)));
            AssertProtocolRejected();
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = 9;
            AssertProtocolRejected();
            _role.Cpu = 10;
            Assert.That(DeceptionState().CanBuyProtocol, Is.True);
            StartFinale();
            Assert.That(DeceptionState().LiveLinks, Is.EqualTo(1));
            AssertProtocolRejected();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Completed, Is.True);
            Assert.That(_rule.Finalizing, Is.False);
            var completed = DeceptionState();
            Assert.That((completed.Completed, completed.Links, completed.LiveLinks), Is.EqualTo((true, 1, 1)));
            Assert.That(completed.CrisisActive, Is.True);
            Assert.That(completed.Operations.Select(operation => operation.Module), Is.EqualTo(new[] { MalfAiModule.Bastion }));
            AssertProtocolRejected();
        });
    }

    [Test]
    public async Task ExpansionProtocolTradesCaptureTimeForSlowerIncomeAndSurvivesTransfer()
    {
        var second = await StartDeception(MalfAiSpecialization.Expansion, startAtCapacity: true);
        EntityUid third = default, fourth = default;
        await Server.WaitAssertion(() =>
        {
            _rule.Required = 3;
            Assert.That(DeceptionState().ProtocolUnlock, Is.EqualTo(2));
            AssertProtocolRejected();
            third = SpawnInSector("APCBasic");
            fourth = SpawnInSector("APCBasic", 3);
            Capture(second);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var apcs = SEntMan.System<ApcSystem>();
            Assert.That(DeceptionState().CanBuyProtocol, Is.True);
            apcs.ApcToggleBreaker(second);
            var interrupted = DeceptionState();
            Assert.That((interrupted.Links, interrupted.LiveLinks), Is.EqualTo((2, 1)));
            AssertProtocolRejected();
            apcs.ApcToggleBreaker(second);

            _rule.CaptureDuration = 7.5f;
            _rule.AcceleratedDuration = 4.5f;
            _rule.IncomeInterval = 3.75f;
            var state = DeceptionState();
            Assert.That((state.CaptureDuration, state.AcceleratedDuration, state.IncomeInterval),
                Is.EqualTo((6f, 3.5f, 3.75f)));
            Assert.That((state.ProtocolCaptureDuration, state.ProtocolAcceleratedDuration, state.ProtocolIncomeInterval),
                Is.EqualTo((4.5d, 2.5d, 4d)));
            Capture(third);
            Assert.That(_rule.Remaining, Is.EqualTo(6));
            AssertProtocolRejected();
            Capture(third);
            BuyProtocol();
            var upgraded = DeceptionState();
            Assert.That((upgraded.CaptureDuration, upgraded.AcceleratedDuration, upgraded.IncomeInterval),
                Is.EqualTo((4.5f, 2.5f, 4f)));
            Assert.That((upgraded.MaskCost, upgraded.LockdownCost), Is.EqualTo((20, 20)));
            Assert.That((upgraded.MaskDuration, upgraded.LockdownCooldown),
                Is.EqualTo((state.MaskDuration, state.LockdownCooldown)));
            Capture(third);
            Assert.That(_rule.Remaining, Is.EqualTo(4.5f));
        });
        await RunSeconds(3.875f);
        await Server.WaitAssertion(() => Assert.That(_role.Cpu,
            Is.EqualTo(_rule.CpuCapacity - _rule.ProtocolCost), "A full CPU bank cannot accrue partial income before purchase."));
        await RunSeconds(0.375f);
        await Server.WaitAssertion(() => Assert.That(_role.Cpu,
            Is.EqualTo(_rule.CpuCapacity - _rule.ProtocolCost + 2), "Both links earned one CPU at the new four-second interval."));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(third), Is.True);
            _rule.Window!.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Accelerator));
            Capture(fourth);
            Assert.That(_rule.Remaining, Is.EqualTo(2.5f));
            var card = SpawnAtCenter("Intellicard");
            Remove(_brain);
            Insert(card);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Window, Is.Null);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Remove(_brain);
            Insert(_core);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            OpenShop();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
            var state = DeceptionState();
            Assert.That(state.Specialization, Is.EqualTo(MalfAiSpecialization.Expansion));
            Assert.That(state.Protocol, Is.True);
            Assert.That(state.AcceleratedDuration, Is.EqualTo(2.5f));
        });
    }

    [TestCase(MalfAiSpecialization.Stealth, MalfAiModule.Mask, 40, 55)]
    [TestCase(MalfAiSpecialization.Control, MalfAiModule.Lockdown, 10, 32)]
    public async Task ProtocolChangesOnlyIdleSpecializedAbility(MalfAiSpecialization choice,
        MalfAiModule module, int duration, int cooldown)
    {
        await StartSabotage(choice);
        var mask = module == MalfAiModule.Mask;
        EntityUid door = default;
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That(state.ProtocolDuration, Is.EqualTo(duration));
            Assert.That(state.ProtocolCooldown, Is.EqualTo(cooldown));
            Assert.That((state.MaskCost, state.LockdownCost, state.ProtocolAbilityCost), Is.EqualTo((20, 20, 12)));
            door = SpawnInSector("Airlock", 2);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(door, false);
            _rule.MaskDuration = TimeSpan.FromSeconds(1.5);
            _rule.LockdownDuration = TimeSpan.FromSeconds(2);
            _rule.MaskCooldown = _rule.LockdownCooldown = TimeSpan.FromSeconds(0.5);
        });
        await RunSeconds(0.3f);
        await Server.WaitAssertion(() =>
        {
            var spent = _rule.CpuSpent;
            UseDeception(module);
            Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo((60, spent + 20)));
        });
        await RunSeconds(0.75f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Active(), Is.True);
            Assert.That(Ready(), Is.LessThanOrEqualTo(SGameTiming.CurTime));
            AssertProtocolRejected();
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.MaskCooldown = TimeSpan.FromSeconds(4.5);
            _rule.LockdownCooldown = TimeSpan.FromSeconds(3.75);
            UseDeception(module);
            Assert.That(Active(), Is.True);
            Assert.That((Ready() - SGameTiming.CurTime).TotalSeconds, Is.EqualTo(mask ? 4.5 : 3));
        });
        await RunSeconds(2.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Active(), Is.False);
            Assert.That(Ready(), Is.GreaterThan(SGameTiming.CurTime));
            AssertProtocolRejected();
        });
        await RunSeconds(mask ? 2.5f : 1f);
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = 10;
            var before = DeceptionState();
            var seconds = mask ? 2.75 : 2;
            Assert.That((before.ProtocolDuration, before.ProtocolCooldown), Is.EqualTo((1d, seconds)));
            BuyProtocol();
            var after = DeceptionState();
            var maskTimes = mask ? (1d, seconds) : (before.MaskDuration, before.MaskCooldown);
            var doorTimes = mask ? (before.LockdownDuration, before.LockdownCooldown) : (1d, seconds);
            Assert.That((after.MaskDuration, after.MaskCooldown), Is.EqualTo(maskTimes));
            Assert.That((after.LockdownDuration, after.LockdownCooldown), Is.EqualTo(doorTimes));
            Assert.That((after.CaptureDuration, after.AcceleratedDuration, after.IncomeInterval, after.LightsCooldown),
                Is.EqualTo((before.CaptureDuration, before.AcceleratedDuration, before.IncomeInterval, before.LightsCooldown)));
            Assert.That((after.MaskCost, after.LockdownCost), Is.EqualTo(mask ? (12, 20) : (20, 12)));
            var spent = _rule.CpuSpent;
            var ready = Ready();
            _role.Cpu = 11;
            UseDeception(module);
            Assert.That((_role.Cpu, _rule.CpuSpent, Ready(), Active()), Is.EqualTo((11, spent, ready, false)));
            _role.Cpu = 12;
            UseDeception(module);
            Assert.That((_role.Cpu, _rule.CpuSpent, Active()), Is.EqualTo((0, spent + 12, true)));
            _role.Cpu = 20;
            UseDeception(mask ? MalfAiModule.Lockdown : MalfAiModule.Mask);
            Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo((0, spent + 32)));
            var now = SGameTiming.CurTime;
            Assert.That(((_rule.Mask!.Value.Until - now).TotalSeconds, (_role.MaskReady - now).TotalSeconds),
                Is.EqualTo(maskTimes));
            Assert.That(((_rule.Doors[door].Until - now).TotalSeconds, (_role.LockdownReady - now).TotalSeconds),
                Is.EqualTo(doorTimes));
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiMaskedComponent>(_apc), Is.EqualTo(!mask));
            Assert.That(SEntMan.System<SharedDoorSystem>().IsBolted(door), Is.EqualTo(mask));
        });

        TimeSpan Ready() => mask ? _role.MaskReady : _role.LockdownReady;
        bool Active() => mask
            ? SEntMan.HasComponent<MalfAiMaskedComponent>(_apc)
            : SEntMan.System<SharedDoorSystem>().IsBolted(door);
    }

    [TestCase(MalfAiSpecialization.Stealth)]
    [TestCase(MalfAiSpecialization.Control)]
    [TestCase(MalfAiSpecialization.Expansion)]
    public async Task ProtocolWindowShowsTradeoffAndSendsPurchase(MalfAiSpecialization choice)
    {
        await StartSabotage(choice);
        await Server.WaitAssertion(() =>
        {
            _rule.CaptureDuration = _rule.IncomeInterval = 15;
            _rule.AcceleratedDuration = 9;
            _rule.Window!.StateDirty();
        });
        await RunTicksSync(5);
        Button buy = null!;
        await Client.WaitAssertion(() =>
        {
            SelectShopTab(RouteWindow, ShopTab.Modules);
            CheckWindow(false);
        });
        await ClickButton(buy);
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That((state.Protocol, state.Cpu), Is.EqualTo((true, 70)));
            if (choice == MalfAiSpecialization.Expansion)
                Assert.That((state.CaptureDuration, state.AcceleratedDuration, state.IncomeInterval),
                    Is.EqualTo((9f, 5f, 16f)));
        });
        await Client.WaitAssertion(() => CheckWindow(true));

        void CheckWindow(bool installed)
        {
            var window = Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();
            buy = window.FindControl<Button>("Protocol");
            var hint = window.FindControl<RichTextLabel>("ProtocolHint");
            var culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            try
            {
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(window.FindControl<TabContainer>("SectionTabs").CurrentTab, Is.EqualTo(1));
                    CheckShopLayout(window, buy);
                    Assert.That(window.FindControl<RichTextLabel>("ProtocolRisk").VisibleInTree, Is.EqualTo(!installed));
                    Assert.That(buy.Disabled, Is.EqualTo(installed));
                    if (!installed)
                        Assert.That(buy.Text, Does.Contain("10"));
                    if (choice == MalfAiSpecialization.Expansion)
                    {
                        Assert.That(hint.Text, Does.Contain("9").And.Contain("5").And.Contain("16"));
                        if (!installed)
                            Assert.That(hint.Text, Does.Contain("12").And.Contain("7").And.Contain("15"));
                    }
                    else
                    {
                        Assert.That(hint.Text, Does.Contain("12"));
                        if (!installed)
                            Assert.That(hint.Text, Does.Contain("20"));
                        var ability = window.FindControl<Button>(choice == MalfAiSpecialization.Stealth ? "Mask" : "Lockdown");
                        Assert.That(ability.Text, Does.Contain(installed ? "12" : "20"));
                    }
                }
            }
            finally
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
            }
        }
    }

    [TestCase(MalfAiSpecialization.Stealth, "Mask")]
    [TestCase(MalfAiSpecialization.Control, "Lockdown")]
    public async Task ProtocolActionShowsShortfallAndSpendsExactCost(MalfAiSpecialization choice, string name)
    {
        await StartSabotage(choice);
        var spent = 0;
        await Server.WaitAssertion(() =>
        {
            if (choice == MalfAiSpecialization.Control)
                SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(SpawnInSector("Airlock", 2), false);
            BuyProtocol();
            spent = _rule.CpuSpent;
            _role.Cpu = 11;
            _rule.Window!.StateDirty();
        });
        await RunTicksSync(5);
        Button action = null!;
        RichTextLabel reason = null!;
        await Client.WaitAssertion(() =>
        {
            SelectShopTab(RouteWindow, ShopTab.Actions);
            action = RouteWindow.FindControl<Button>(name);
            reason = RouteWindow.FindControl<RichTextLabel>(name + "Reason");
            CheckShopLayout(RouteWindow, action);
            Assert.That(action.Disabled, Is.True);
            Assert.That(reason.VisibleInTree, Is.True);
            Assert.That(reason.Text, Is.EqualTo(Client.ResolveDependency<ILocalizationManager>()
                .GetString("malf-ai-ui-reason-cpu", ("missing", 1), ("cpu", 11), ("cost", 12))));
        });
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = 12;
            _rule.Window!.StateDirty();
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(reason.VisibleInTree, Is.False);
            Assert.That(reason.Text, Is.Empty);
        });
        await ClickButton(action);
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo((0, spent + 12))));
    }
}
