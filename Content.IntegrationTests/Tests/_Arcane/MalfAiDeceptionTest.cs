#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.UserInterface.Systems.Chat;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Station.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.APC;
using Content.Shared.Chat;
using Content.Shared.Examine;
using Content.Shared.Pinpointer;
using Content.Shared.Popups;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private MalfAiState DeceptionState() => (MalfAiState) _rule.Window!.GetNewState();

    private void UseDeception(MalfAiModule module) =>
        _rule.Window!.HandleMessage(new MalfAiAbilityMessage(module, _netApc));

    private async Task<EntityUid> StartDeception(MalfAiSpecialization specialization = MalfAiSpecialization.Control,
        bool medical = true, bool startAtCapacity = false)
    {
        await StartNetwork();
        EntityUid other = default;
        await Server.WaitAssertion(() =>
        {
            SpawnAtCenter("DefaultStationBeaconEngineering");
            if (medical)
                SEntMan.SpawnAttachedTo("DefaultStationBeaconMedical", _center.Offset(new Vector2(3, 0)));
            other = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            _rule.IncomeInterval = 200;
            _role.Cpu = startAtCapacity ? _rule.CpuCapacity : 80;
            OpenShop();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(specialization));
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Assert.That(DeceptionState().Sectors.Single().Apc, Is.EqualTo(_netApc)));
        return other;
    }

    private double ExtraLoad(EntityUid apc)
    {
        var ev = new PowerMonitoringDeviceLoadEvent(SComp<TransformComponent>(apc).GridUid!.Value, apc);
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
        return ev.ExtraLoad;
    }

    private string InspectApc(EntityUid apc, EntityUid user) =>
        SEntMan.System<ExamineSystemShared>().GetExamineText(apc, user).ToString();

    private ChatUIController Chat => Client.Resolve<IUserInterfaceManager>().GetUIController<ChatUIController>();

    [Test]
    public async Task DeceptionRequiresLiveSourceFundsAndLocalDecoyTarget()
    {
        var other = await StartDeception();
        var remote = await Pair.CreateTestMap();
        EntityUid distant = default;
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<ServerStationSystem>().AddGridToStation(_rule.Station, remote.Grid);
            distant = SEntMan.SpawnAttachedTo("APCBasic", remote.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcComponent>(distant).Net, Is.Not.Null);
            var apcs = SEntMan.System<ApcSystem>();
            var abilities = new[] { (MalfAiModule.Decoy, 10), (MalfAiModule.Mask, 20), (MalfAiModule.Spoof, 25) };
            foreach (var (module, cost) in abilities)
            {
                _role.Cpu = cost - 1;
                UseDeception(module);
                Assert.That(_role.Cpu, Is.EqualTo(cost - 1));
                _role.Cpu = 80;
                _rule.Window!.HandleMessage(new MalfAiAbilityMessage(module, SEntMan.GetNetEntity(other)));
                apcs.ApcToggleBreaker(_apc);
                UseDeception(module);
                apcs.ApcToggleBreaker(_apc);
                Assert.That(_role.Cpu, Is.EqualTo(80));
            }
            apcs.ApcToggleBreaker(other);
            UseDeception(MalfAiModule.Decoy);
            UseDeception(MalfAiModule.Spoof);
            var state = DeceptionState();
            Assert.That(state.Cpu, Is.EqualTo(80), "The only working alternative is on another grid.");
            Assert.That((state.DecoyRemaining, state.MaskRemaining, state.SpoofRemaining), Is.EqualTo((0, 0, 0)));
            Assert.That(ExtraLoad(distant), Is.Zero);
        });
    }

    [Test]
    public async Task SpoofRejectsSameAreaAndCustomBeaconWithoutCharge()
    {
        var other = await StartDeception(medical: false);
        // The pooled client keeps chat history across rounds.
        var firstMessage = 0;
        await Client.WaitPost(() => firstMessage = Chat.History.Count);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Spoof);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            Assert.That(DeceptionState().SpoofRemaining, Is.Zero);

            var beacon = SEntMan.SpawnAttachedTo("DefaultStationBeaconMedical", _center.Offset(new Vector2(3, 0)));
            var rename = new NavMapBeaconConfigureBuiMessage("Custom beacon", true, Color.White) { Actor = _brain };
            SEntMan.EventBus.RaiseLocalEvent(beacon, rename);
            Assert.That(SComp<NavMapBeaconComponent>(beacon).Text, Is.EqualTo("Custom beacon"));
            UseDeception(MalfAiModule.Spoof);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            Assert.That(DeceptionState().SpoofRemaining, Is.Zero);
            Assert.That(_rule.Spoof, Is.Null);
            Assert.That(InspectApc(other, SpawnAtCenter("MobHuman")), Does.Not.Contain(Loc.GetString("malf-ai-spoof-examine")));
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            Assert.That(Chat.History.Skip(firstMessage).Any(entry => entry.Msg.Channel == ChatChannel.Radio &&
                entry.Msg.WrappedMessage.Contains(Loc.GetString("malf-ai-spoof-sender"))), Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task LosingLureTargetClearsBothEffects(bool capture)
    {
        var other = await StartDeception();
        NetEntity target = default;
        await Server.WaitAssertion(() =>
            SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(1, 0))));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Decoy);
            UseDeception(MalfAiModule.Spoof);
            target = SEntMan.GetNetEntity(other);
            Assert.That(_role.Cpu, Is.EqualTo(45));
            Assert.That(ExtraLoad(other), Is.EqualTo(2500d));
            Assert.That(InspectApc(other, SpawnAtCenter("MobHuman")), Does.Contain(Loc.GetString("malf-ai-spoof-examine")));
            if (capture)
                Capture(other);
            else
                SEntMan.System<ApcSystem>().ApcToggleBreaker(other);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(_rule.Links.ContainsKey(other), Is.EqualTo(capture));
            Assert.That(_rule.Decoy, Is.Null);
            Assert.That(_rule.Spoof, Is.Null);
            Assert.That(ExtraLoad(other), Is.EqualTo(capture ? 2500d : 0d));
            Assert.That(InspectApc(other, SpawnAtCenter("MobHuman")),
                Does.Not.Contain(Loc.GetString("malf-ai-decoy-examine")).And.Not.Contain(Loc.GetString("malf-ai-spoof-examine")));
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() => AssertDisplay(capture, target));
    }

    [Test]
    public async Task DeceptionEndsOnBreakerTripEvenWhenResetBeforeNextTick()
    {
        var other = await StartDeception(MalfAiSpecialization.Control);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Decoy);
            UseDeception(MalfAiModule.Spoof);
            Assert.That(_rule.Spoof?.Target, Is.EqualTo(other));
            Assert.That(_rule.Decoy?.Target, Is.EqualTo(other));
            Assert.That(SEntMan.HasComponent<MalfAiDisplayComponent>(other), Is.True);
            var ready = _role.DecoyReady;
            var spoofReady = _role.SpoofReady;
            var cpu = _role.Cpu;
            SEntMan.System<AccessReaderSystem>().TryClearAccesses((other, SComp<AccessReaderComponent>(other)));
            void Toggle() => SEntMan.EventBus.RaiseLocalEvent(other, new ApcToggleMainBreakerMessage { Actor = _brain });
            Toggle();
            Assert.That(SComp<ApcComponent>(other).MainBreakerEnabled, Is.False);
            Toggle();
            Assert.That(SComp<ApcComponent>(other).MainBreakerEnabled, Is.True);
            Assert.That(_rule.Decoy, Is.Null);
            Assert.That(_rule.Spoof, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiSpoofComponent>(other), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiDecoyComponent>(other), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiDisplayComponent>(other), Is.False);
            Assert.That(_role.DecoyReady, Is.EqualTo(ready));
            Assert.That(_role.SpoofReady, Is.EqualTo(spoofReady));
            Assert.That(DeceptionState().DecoyRemaining, Is.EqualTo(48));
            Assert.That(_role.Cpu, Is.EqualTo(cpu));
            Assert.That(_rule.Links.Keys.Single(), Is.EqualTo(_apc));
        });
    }

    [Test]
    public async Task DecoySharesLinkDisplayUntilRoundEnd()
    {
        var other = await StartDeception(MalfAiSpecialization.Stealth);
        NetEntity target = default;
        await Server.WaitAssertion(() =>
        {
            target = SEntMan.GetNetEntity(other);
            UseDeception(MalfAiModule.Decoy);
            Assert.That(_rule.Decoy?.Target, Is.EqualTo(other));
            Assert.That(_rule.Links.Keys.Single(), Is.EqualTo(_apc));
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(other), Is.False);
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            AssertDisplay(true);
            AssertDisplay(true, target);
        });
        await Server.WaitAssertion(() => Ticker.EndRound());
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Decoy, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiDisplayComponent>(other), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiDisplayComponent>(_apc), Is.False);
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            AssertDisplay(false);
            AssertDisplay(false, target);
        });
    }

    [Test]
    public async Task DeceptionButtonsChargeOnceAndLeaveTimeLimitedEvidence()
    {
        var other = await StartDeception();
        NetEntity netOther = default;
        var message = string.Empty;
        var sender = string.Empty;
        var decoyFeedback = string.Empty;
        var spoofFeedback = string.Empty;
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That((state.DecoyCost, state.MaskCost, state.SpoofCost), Is.EqualTo((10, 20, 25)));
            Assert.That((state.DecoyDuration, state.MaskDuration, state.SpoofDuration), Is.EqualTo((60d, 60d, 45d)));
            Assert.That((state.DecoyCooldown, state.MaskCooldown, state.SpoofCooldown), Is.EqualTo((48d, 72d, 96d)));
            var area = Loc.GetString("station-beacon-medical");
            netOther = SEntMan.GetNetEntity(other);
            var target = new MalfAiSector(netOther, area).DisplayName();
            var sourceArea = Loc.GetString("station-beacon-engineering");
            Assert.That(state.Sectors.Single().Beacon, Is.EqualTo(sourceArea));
            message = Loc.GetString("malf-ai-spoof-message", ("sector", area));
            Assert.That(message, Does.Contain(area).And.Not.Contain(sourceArea)
                .And.Not.Contain(_netApc.ToString()).And.Not.Contain(SEntMan.GetNetEntity(other).ToString()));
            sender = Loc.GetString("malf-ai-spoof-sender");
            decoyFeedback = Loc.GetString("malf-ai-decoy-used", ("cost", 10), ("sector", target));
            spoofFeedback = Loc.GetString("malf-ai-spoof-used", ("cost", 25), ("sector", target));
        });
        await RunUntilSynced();
        var buttons = new List<Button>();
        var firstMessage = 0;
        await Client.WaitAssertion(() =>
        {
            firstMessage = Chat.History.Count;
            CEntMan.System<MalfAiLurePopupSystem>().Messages = new();
            var window = Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();
            SelectShopTab(window, ShopTab.Actions);
            CheckButton("Decoy", "10", "60", "48");
            CheckButton("Mask", "20", "60", "72");
            CheckButton("Spoof", "25", "45", "96");

            void CheckButton(string name, string cost, string duration, string cooldown)
            {
                var button = window.FindControl<Button>(name);
                Assert.That(button.Disabled, Is.False);
                Assert.That(button.Text, Does.Contain(cost));
                Assert.That(window.FindControl<RichTextLabel>(name + "Hint").Text,
                    Does.Contain(duration).And.Contain(cooldown));
                buttons.Add(button);
            }
        });
        foreach (var button in buttons)
            await ClickButton(button);
        await RunSeconds(0.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(25));
            foreach (var module in new[] { MalfAiModule.Decoy, MalfAiModule.Mask, MalfAiModule.Spoof })
                UseDeception(module);
            var state = DeceptionState();
            Assert.That(state.Cpu, Is.EqualTo(25));
            Assert.That((state.DecoyRemaining, state.MaskRemaining, state.SpoofRemaining), Is.EqualTo((60, 72, 96)));
            Assert.That(state.Links, Is.EqualTo(1));
            Assert.That(state.Sectors.Single().Masked, Is.True);
            var near = SpawnAtCenter("MobHuman");
            var far = SEntMan.SpawnAtPosition("MobHuman", _center.Offset(new Vector2(-4, 0)));
            var clue = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-examine"));
            var spoof = Loc.GetString("malf-ai-spoof-examine");
            var decoy = Loc.GetString("malf-ai-decoy-examine");
            Assert.That(InspectApc(_apc, near), Does.Contain(clue).And.Contain(Loc.GetString("malf-ai-examine-details"))
                .And.Not.Contain(spoof).And.Not.Contain(decoy));
            Assert.That(InspectApc(_apc, far), Does.Not.Contain(clue).And.Not.Contain(spoof));
            Assert.That(InspectApc(other, near), Does.Contain(decoy).And.Contain(spoof).And.Not.Contain(clue));
            Assert.That(InspectApc(other, far), Does.Contain(clue).And.Not.Contain(decoy).And.Not.Contain(spoof)
                .And.Not.Contain(FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-examine-finale")))
                .And.Not.Contain(Loc.GetString("malf-ai-examine-details")));
            Assert.That(_rule.FinaleLinks, Does.Not.Contain(other));
            Assert.That(_rule.Samples, Is.Empty);
            Assert.That(_rule.Fragments, Is.Empty);
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            AssertDisplay(true, masked: true);
            AssertDisplay(true, netOther);
            foreach (var button in buttons)
                Assert.That(button.Disabled, Is.True);
            var report = Chat.History.Skip(firstMessage).Single(entry =>
                entry.Msg.Channel == ChatChannel.Radio && entry.Msg.WrappedMessage.Contains(sender));
            Assert.That(report.Msg.Message, Is.EqualTo(message));
            var popups = CEntMan.System<MalfAiLurePopupSystem>();
            Assert.That(popups.Messages, Does.Contain(decoyFeedback).And.Contain(spoofFeedback));
            popups.Messages = null;
        });

        await RunSeconds(44);
        await Server.WaitAssertion(() =>
            Assert.That(InspectApc(other, SpawnAtCenter("MobHuman")), Does.Contain(Loc.GetString("malf-ai-spoof-examine"))));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
            Assert.That(InspectApc(other, SpawnAtCenter("MobHuman")), Does.Not.Contain(Loc.GetString("malf-ai-spoof-examine"))));
        await RunSeconds(13);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Sectors.Single().Masked, Is.True);
            Assert.That(DeceptionState().DecoyRemaining, Is.Positive);
            Assert.That(ExtraLoad(other), Is.EqualTo(2500d));
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Sectors.Single().Masked, Is.False);
            Assert.That(DeceptionState().DecoyRemaining, Is.Zero);
            Assert.That(ExtraLoad(other), Is.Zero);
            Assert.That(InspectApc(other, SpawnAtCenter("MobHuman")), Does.Not.Contain(Loc.GetString("malf-ai-decoy-examine")));
            var far = SEntMan.SpawnAtPosition("MobHuman", _center.Offset(new Vector2(-4, 0)));
            Assert.That(InspectApc(other, far), Does.Not.Contain(FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-examine"))));
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            AssertDisplay(true);
            AssertDisplay(false, netOther);
        });
        await RunSeconds(12);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().MaskRemaining, Is.Zero);
            StartFinale();
            UseDeception(MalfAiModule.Mask);
            Assert.That(DeceptionState().Sectors.Single().Masked, Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(25));
        });
    }

    [Test]
    public async Task DecoyCannotEarnCpuOrReplaceMaskedSource()
    {
        var other = await StartDeception();
        await Server.WaitAssertion(() =>
        {
            _rule.IncomeInterval = 1;
            UseDeception(MalfAiModule.Mask);
            UseDeception(MalfAiModule.Decoy);
            Assert.That(ExtraLoad(other), Is.EqualTo(2500d));
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(50));
            Assert.That(_rule.FinaleLinks, Is.EquivalentTo(new[] { _apc }));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(other);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ExtraLoad(other), Is.Zero);
            Assert.That(DeceptionState().DecoyRemaining, Is.InRange(45, 46));
            Assert.That(_rule.Samples, Is.Empty);
        });
    }

    [Test]
    public async Task MaskFreesIncomeSlotAndDiscardsPartialInterval()
    {
        var other = await StartDeception(MalfAiSpecialization.Expansion);
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That((state.DecoyCooldown, state.MaskCooldown, state.SpoofCooldown), Is.EqualTo((60d, 90d, 120d)));
            _rule.IncomeInterval = 3;
            _rule.IncomeLimit = 1;
            _role.Cpu = 20;
            Capture(other);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Links, Is.EqualTo(2));
            UseDeception(MalfAiModule.Mask);
            Assert.That(ExtraLoad(_apc), Is.Zero);
            Assert.That(ExtraLoad(other), Is.EqualTo(2500d));
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(_role.Cpu, Is.Zero));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(1));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(other);
        });
        await RunSeconds(3.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Sectors.Single().Masked, Is.True);
            Assert.That(_role.Cpu, Is.EqualTo(1), "The only remaining link is masked.");
            StartFinale();
            Assert.That(ExtraLoad(_apc), Is.EqualTo(2500d));
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(_role.Cpu, Is.EqualTo(1)));
        await RunSeconds(2);
        await Server.WaitAssertion(() => Assert.That(_role.Cpu, Is.EqualTo(2)));
    }

    [TestCase("breaker")]
    [TestCase("repair")]
    [TestCase("transfer")]
    public async Task LosingSourceClearsDeception(string cause)
    {
        var other = await StartDeception();
        NetEntity target = default;
        await Server.WaitAssertion(() =>
        {
            target = SEntMan.GetNetEntity(other);
            UseDeception(MalfAiModule.Decoy);
            Assert.That(_role.Cpu, Is.EqualTo(70));
            UseDeception(MalfAiModule.Mask);
            Assert.That(_role.Cpu, Is.EqualTo(50));
            UseDeception(MalfAiModule.Spoof);
            Assert.That(_role.Cpu, Is.EqualTo(25));
            Assert.That(ExtraLoad(other), Is.EqualTo(2500d));
            Assert.That(SEntMan.HasComponent<MalfAiMaskedComponent>(_apc), Is.True);
            Assert.That(InspectApc(other, SpawnAtCenter("MobHuman")), Does.Contain(Loc.GetString("malf-ai-spoof-examine")));
            switch (cause)
            {
                case "breaker":
                    SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
                    break;
                case "repair":
                    BeginRepair();
                    break;
                case "transfer":
                    Remove(_brain);
                    Insert(SpawnAtCenter("Intellicard"));
                    break;
            }
        });
        await RunSeconds(cause == "repair" ? 5 : 0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(ExtraLoad(other), Is.Zero);
            Assert.That(SEntMan.HasComponent<MalfAiMaskedComponent>(_apc), Is.False);
            var user = SpawnAtCenter("MobHuman");
            Assert.That(InspectApc(other, user), Does.Not.Contain(Loc.GetString("malf-ai-decoy-examine")));
            Assert.That(InspectApc(other, user), Does.Not.Contain(Loc.GetString("malf-ai-spoof-examine")));
            Assert.That(InspectApc(_apc, user), Does.Not.Contain(Loc.GetString("malf-ai-spoof-examine")));
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            AssertDisplay(false);
            AssertDisplay(false, target);
        });
        if (cause != "breaker")
            return;

        await Server.WaitAssertion(() =>
        {
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Sectors.Single().Masked, Is.False);
            Assert.That(InspectApc(_apc, SpawnAtCenter("MobHuman")), Does.Not.Contain(Loc.GetString("malf-ai-spoof-examine")));
            Assert.That(InspectApc(other, SpawnAtCenter("MobHuman")), Does.Not.Contain(Loc.GetString("malf-ai-spoof-examine")));
        });
    }
}

public sealed partial class MalfAiLurePopupSystem : EntitySystem
{
    public List<string>? Messages;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<PopupCursorEvent>(popup => Messages?.Add(popup.Message));
    }
}
