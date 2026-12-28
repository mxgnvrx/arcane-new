#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Destructible;
using Content.Server.Power.EntitySystems;
using Content.Server.Silicons.Laws;
using Content.Server.Station.Systems;
using Content.Shared.Access.Systems;
using Content.Shared.CCVar;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DoAfter;
using Content.Shared.Emp;
using Content.Shared.Eui;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Content.Shared.Pinpointer;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Verbs;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private MalfAiRuleSystem BorgRules => SEntMan.System<MalfAiRuleSystem>();

    private async Task<ICommonSession> StartBorgNetwork(bool capture = true)
    {
        await StartNetwork();
        var player = await Server.AddDummySession();
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(player.Status, Is.EqualTo(SessionStatus.InGame));
            Assert.That(player, Is.Not.SameAs(ServerSession));
            var jobs = SEntMan.System<ServerStationJobsSystem>();
            Assert.That(jobs.TrySetJobSlot(_rule.Station, "Borg", 1, createSlot: true), Is.True);
            Assert.That(jobs.TryAssignJob(_rule.Station, "Borg", player.UserId), Is.True);
            _borg = SpawnInSector("PlayerBorgBattery", 2);
            var brain = SComp<BorgChassisComponent>(_borg).BrainEntity;
            Assert.That(brain, Is.Not.Null);
            Assert.That(SEntMan.HasComponent<BorgBrainComponent>(brain!.Value), Is.True);
            var minds = SEntMan.System<SharedMindSystem>();
            var mind = minds.GetOrCreateMind(player.UserId).Owner;
            minds.TransferTo(mind, _borg);
            Roles.MindAddJobRole(mind, jobPrototype: "Borg");
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(_borg), Is.True);
            Assert.That(SComp<BorgChassisComponent>(_borg).Active, Is.True);
            Assert.That(SEntMan.System<ServerStationSystem>().GetOwningStation(_borg), Is.EqualTo(_rule.Station));
            _rule.IncomeInterval = 200;
            _role.Cpu = 0;
            OpenShop();
            if (capture)
            {
                _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
                Capture();
            }
        });
        if (capture)
        {
            await RunSeconds(0.5f);
            await Server.WaitAssertion(() => Assert.That(_rule.Links.ContainsKey(_apc), Is.True));
        }
        return player;
    }

    private void InviteBorg() => _rule.Window!.HandleMessage(new MalfAiBorgInviteMessage(_netApc));

    private void AssertBorgState(bool pending = false, bool linked = false)
    {
        var state = DeceptionState();
        Assert.That(state.BorgPending, Is.EqualTo(pending));
        Assert.That(state.BorgLinked, Is.EqualTo(linked));
        Assert.That(_rule.BorgWindow != null, Is.EqualTo(pending || linked));
        Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.EqualTo(linked));
        Assert.That(_role.Cpu, Is.Zero);
        Assert.That(_rule.CpuSpent, Is.Zero);
    }

    private MalfAiBorgEui InvitePlayerBorg(ICommonSession player)
    {
        InviteBorg();
        AssertBorgState(pending: true);
        var window = _rule.BorgWindow!;
        Assert.That(window, Is.Not.Null);
        Assert.That(window.Player, Is.SameAs(player));
        Assert.That(window.IsShutDown, Is.False);
        Assert.That(BorgRules.TryBorgState(window, _borg, out var linked, out var seconds), Is.True);
        Assert.That(linked, Is.False);
        Assert.That(seconds, Is.EqualTo(30));
        Assert.That(DeceptionState().BorgRemaining, Is.EqualTo(90));
        return window;
    }

    private void AcceptBorg(MalfAiBorgEui window)
    {
        BorgRules.RespondBorg(window, _borg, true);
        AssertBorgState(linked: true);
        Assert.That(BorgRules.TryBorgState(window, _borg, out var linked, out _), Is.True);
        Assert.That(linked, Is.True);
    }

    [Test]
    public async Task CompletedTransmissionBlocksBorgInviteOnClientAndServer()
    {
        var player = await StartBorgNetwork();
        await Client.WaitAssertion(() =>
        {
            SelectShopTab(RouteWindow, ShopTab.Actions);
            Assert.That(RouteWindow.FindControl<Button>("BorgInvite").Disabled, Is.False);
        });
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 0.5f;
            StartFinale();
        });
        await RunSeconds(0.75f);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            var state = DeceptionState();
            Assert.That(state.Completed, Is.True);
            Assert.That(state.Sectors.Single().Apc, Is.EqualTo(_netApc));
            Assert.That(state.BorgRemaining, Is.Zero);
            InviteBorg();
            AssertBorgState();
            Assert.That(DeceptionState().BorgRemaining, Is.Zero);
        });

        Button invite = null!;
        var pressed = false;
        var sent = false;
        void OnPressed(BaseButton.ButtonEventArgs _) => pressed = true;
        void OnInvite(NetEntity _) => sent = true;

        await Client.WaitAssertion(() =>
        {
            invite = RouteWindow.FindControl<Button>("BorgInvite");
            Assert.That(invite.Disabled, Is.True);
            invite.OnPressed += OnPressed;
            RouteWindow.InviteBorg += OnInvite;
            // Exercise the handler even if an input event slips past the disabled button.
            invite.Disabled = false;
        });
        try
        {
            await ClickButton(invite);
            await Client.WaitAssertion(() =>
            {
                Assert.That(pressed, Is.True);
                Assert.That(sent, Is.False);
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                invite.OnPressed -= OnPressed;
                RouteWindow.InviteBorg -= OnInvite;
                invite.Disabled = true;
            });
        }
    }

    [Test]
    public async Task CompletedTransmissionClearsBorgCooldownAndBlocksReinvite()
    {
        var player = await StartBorgNetwork();
        MalfAiBorgEui offer = null!;
        await Server.WaitAssertion(() =>
        {
            offer = InvitePlayerBorg(player);
            Assert.That(DeceptionState().BorgRemaining, Is.Positive);
            _rule.TransmissionDuration = 0.5f;
            StartFinale();
            Assert.That(DeceptionState().BorgRemaining, Is.Positive);
        });
        await RunSeconds(0.75f);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(offer.IsShutDown, Is.True);
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            AssertBorgState();
            var state = DeceptionState();
            Assert.That(state.Completed, Is.True);
            Assert.That(state.BorgRemaining, Is.Zero);
            Assert.That(_rule.BorgReady, Is.EqualTo(TimeSpan.Zero));
            Assert.That(_rule.LastCooldown, Is.Zero);
            InviteBorg();
            AssertBorgState();
            Assert.That(DeceptionState().BorgRemaining, Is.Zero);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Window!.PendingStateUpdate, Is.False);
            Assert.That(_rule.LastCooldown, Is.Zero);
            Assert.That(DeceptionState().BorgRemaining, Is.Zero);
        });
    }


    [Test]
    public async Task AcceptedVoluntaryBorgSurvivesTransmissionAndOnlyItsDronesIgnoreItUntilContainment()
    {
        var player = await StartBorgNetwork();
        MalfAiBorgEui offer = null!;
        List<EntityUid> spawned = null!;
        EntityUid bystander = default;
        var factions = SEntMan.System<NpcFactionSystem>();
        await Server.WaitAssertion(() =>
        {
            // Reserve open, ordinary station tiles for the real spawn solver.
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;
            for (var x = -6; x <= 8; x++)
            for (var y = -6; y <= 6; y++)
                maps.SetTile(grid, new Vector2i(x, y), tile);
            offer = InvitePlayerBorg(player);
            AcceptBorg(offer);
            _rule.TransmissionDuration = 0.5f;
            _rule.SignalWaveInterval = TimeSpan.FromSeconds(30);
            BorgRules.SignalDelay = TimeSpan.FromSeconds(2);
            StartFinale();
        });
        await RunSeconds(0.75f);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.BorgAssisted, Is.True);
            Assert.That(offer.IsShutDown, Is.False);
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            AssertBorgState(linked: true);
        });
        await RunSeconds(2.5f);
        await Server.WaitAssertion(() =>
        {
            spawned = GetSignalDrones();
            Assert.That(spawned, Has.Count.EqualTo(2), "Use actual landing and escort, not synthetic markers.");
            bystander = SpawnInSector("BorgChassisGeneric", 3);
            // A stock copy of the exact prototype must not inherit the per-instance exception.
            var unrelated = SpawnInSector(MalfAiRuleSystem.SignalDroneProto.Id, 3);
            Assert.That(factions.IsIgnored(unrelated, _borg), Is.False);
            SEntMan.DeleteEntity(unrelated);
            foreach (var drone in spawned)
            {
                Assert.That(SComp<MalfAiSignalDroneComponent>(drone).IgnoredAlly, Is.EqualTo(_borg));
                Assert.That(factions.IsIgnored(drone, _borg), Is.True);
                Assert.That(factions.IsIgnored(drone, bystander), Is.False);
            }
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.BorgAssisted, Is.True);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Contained));
            Assert.That(offer.IsShutDown, Is.True);
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            AssertBorgState();
            foreach (var drone in spawned)
            {
                Assert.That(SEntMan.Deleted(drone), Is.False, "Stopping the signal never despawns an existing wave.");
                Assert.That(SComp<MalfAiSignalDroneComponent>(drone).IgnoredAlly, Is.Null);
                Assert.That(factions.IsIgnored(drone, _borg), Is.False);
                Assert.That(factions.IsIgnored(drone, bystander), Is.False);
            }
        });
    }

    [Test]
    public async Task AbortedTransmissionPreservesBorgCooldown()
    {
        var player = await StartBorgNetwork();
        await Server.WaitAssertion(() =>
        {
            InvitePlayerBorg(player);
            Assert.That(DeceptionState().BorgRemaining, Is.Positive);
            _rule.TransmissionDuration = 5f;
            StartFinale();
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_role.Completed, Is.False);
            Assert.That(_rule.Aborts, Is.EqualTo(1));
            AssertBorgState();
            Assert.That(DeceptionState().BorgRemaining, Is.Positive);
        });
    }

    [Test]
    public async Task BorgInviteNeedsSpecializationLiveSelectedApcAndPlayerWithinSixTiles()
    {
        var player = await StartBorgNetwork(capture: false);
        await Server.WaitAssertion(() =>
        {
            InviteBorg();
            AssertBorgState();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
            InviteBorg();
            AssertBorgState();
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            var other = SpawnInSector("APCBasic");
            _rule.Window!.HandleMessage(new MalfAiBorgInviteMessage(SEntMan.GetNetEntity(other)));
            AssertBorgState();
            var apcs = SEntMan.System<ApcSystem>();
            apcs.ApcToggleBreaker(_apc);
            InviteBorg();
            AssertBorgState();
            apcs.ApcToggleBreaker(_apc);

            var map = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = map.GetTileRef(grid, _center).Tile;
            for (var x = 4; x <= 7; x++)
                map.SetTile(grid, new Vector2i(x, 0), tile);
            var transform = SEntMan.System<SharedTransformSystem>();
            transform.SetCoordinates(_borg, _center.Offset(new Vector2(7, 0)));
            var empty = SpawnInSector("PlayerBorgBattery", 2);
            var npc = SpawnInSector("MobCleanBot");
            Assert.That(SEntMan.HasComponent<ActiveNPCComponent>(npc), Is.True);
            Assert.That(SEntMan.System<SharedMindSystem>().GetMind(empty), Is.Null);
            InviteBorg();
            AssertBorgState();
            Assert.That(DeceptionState().BorgRemaining, Is.Zero);
            transform.SetCoordinates(_borg, _center.Offset(new Vector2(6, 0)));
            var window = InvitePlayerBorg(player);
            InviteBorg();
            Assert.That(_rule.BorgWindow, Is.SameAs(window));
            BorgRules.RespondBorg(window, empty, true);
            AssertBorgState(pending: true);
            AcceptBorg(window);
            Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(empty), Is.False);
            Assert.That(SEntMan.System<SharedMindSystem>().GetMind(empty), Is.Null);
            Assert.That(SEntMan.HasComponent<ActiveNPCComponent>(npc), Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(npc), Is.False);
            Assert.That(SEntMan.System<SharedMindSystem>().GetMind(npc), Is.Null);
        });
    }

    [Test]
    public async Task BorgConsentAndVoluntaryExitPreserveLawsAndControl()
    {
        var player = await StartBorgNetwork();
        await Server.WaitAssertion(() =>
        {
            var mind = SEntMan.System<SharedMindSystem>().GetMind(_borg);
            var laws = SEntMan.System<SiliconLawSystem>();
            var snapshot = () => laws.GetLaws(_borg).Laws
                .Select(law => (law.Order, law.LawString, law.LawIdentifierOverride, law.Corrupted)).ToArray();
            var before = snapshot();
            Assert.That(before, Is.Not.Empty);
            var window = InvitePlayerBorg(player);
            Assert.That(snapshot(), Is.EqualTo(before));
            AcceptBorg(window);
            Assert.That(snapshot(), Is.EqualTo(before));
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(SEntMan.System<SharedMindSystem>().GetMind(_borg), Is.EqualTo(mind));
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(_brain));
            Assert.That(ActionCount(_borg), Is.Zero);
            window.Close();
            AssertBorgState();
            Assert.That(snapshot(), Is.EqualTo(before));
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
        });
    }

    [Test]
    public async Task BorgEuiAcceptsOnlyTheCurrentRevisionAndIgnoresReplayedResponses()
    {
        var player = await StartBorgNetwork();
        await Server.WaitAssertion(() =>
        {
            var window = InvitePlayerBorg(player);
            var offer = (MalfAiBorgState) window.GetNewState();
            Assert.That(offer.Valid, Is.True);
            Assert.That(offer.Linked, Is.False);
            Assert.That(offer.Remaining, Is.EqualTo(30));
            Assert.That(offer.Revision, Is.Positive);

            window.HandleMessage(new MalfAiBorgResponseMessage(true, offer.Linked, offer.Revision - 1));
            AssertBorgState(pending: true);
            var accept = new MalfAiBorgResponseMessage(true, offer.Linked, offer.Revision);
            window.HandleMessage(accept);
            AssertBorgState(linked: true);

            var linked = (MalfAiBorgState) window.GetNewState();
            Assert.That(linked.Valid, Is.True);
            Assert.That(linked.Linked, Is.True);
            Assert.That(linked.Revision, Is.GreaterThan(offer.Revision));
            window.HandleMessage(accept);
            window.HandleMessage(new MalfAiBorgResponseMessage(false, linked.Linked, offer.Revision));
            window.HandleMessage(new MalfAiBorgResponseMessage(false, offer.Linked, linked.Revision));
            AssertBorgState(linked: true);
            Assert.That(((MalfAiBorgState) window.GetNewState()).Revision, Is.EqualTo(linked.Revision));

            window.HandleMessage(new MalfAiBorgResponseMessage(false, linked.Linked, linked.Revision));
            Assert.That(window.IsShutDown, Is.True);
            AssertBorgState();
        });
    }

    [Test]
    public async Task BorgEuiCloseWithoutConsentRejectsLateAcceptance()
    {
        var player = await StartBorgNetwork();
        await Server.WaitAssertion(() =>
        {
            var window = InvitePlayerBorg(player);
            var offer = (MalfAiBorgState) window.GetNewState();
            Assert.That(offer.Valid, Is.True);
            Assert.That(offer.Linked, Is.False);
            window.HandleMessage(new CloseEuiMessage());
            Assert.That(window.IsShutDown, Is.True);
            AssertBorgState();

            window.HandleMessage(new MalfAiBorgResponseMessage(true, offer.Linked, offer.Revision));
            Assert.That(((MalfAiBorgState) window.GetNewState()).Valid, Is.False);
            AssertBorgState();
        });
    }

    [TestCase("decline")]
    [TestCase("close")]
    [TestCase("cancel")]
    public async Task BorgInvitationCannotBeRevivedAfterDismissal(string reason)
    {
        var player = await StartBorgNetwork();
        await Server.WaitAssertion(() =>
        {
            var window = InvitePlayerBorg(player);
            switch (reason)
            {
                case "decline":
                    BorgRules.RespondBorg(window, _borg, false);
                    break;
                case "close":
                    window.Close();
                    break;
                case "cancel":
                    _rule.Window!.HandleMessage(new MalfAiBorgCancelMessage());
                    break;
            }
            Assert.That(window.IsShutDown, Is.True);
            Assert.That(BorgRules.TryBorgState(window, _borg, out _, out _), Is.False);
            BorgRules.RespondBorg(window, _borg, true);
            InviteBorg();
            AssertBorgState();
            Assert.That(DeceptionState().BorgRemaining, Is.Positive);

            // Isolate the refusal from the separate 90-second cooldown tested below.
            _rule.BorgReady = TimeSpan.Zero;
            if (reason == "cancel")
            {
                var replacement = InvitePlayerBorg(player);
                BorgRules.RespondBorg(window, _borg, true);
                AssertBorgState(pending: true);
                AcceptBorg(replacement);
            }
            else
            {
                InviteBorg();
                AssertBorgState();
            }
        });
    }

    [Test]
    public async Task BorgInvitationExpiresAfterThirtySecondsAndRetriesAfterNinety()
    {
        var player = await StartBorgNetwork();
        MalfAiBorgEui old = null!;
        await Server.WaitAssertion(() => old = InvitePlayerBorg(player));
        await RunSeconds(29);
        await Server.WaitAssertion(() => AssertBorgState(pending: true));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(old.IsShutDown, Is.True);
            AssertBorgState();
        });
        await RunSeconds(58);
        await Server.WaitAssertion(() =>
        {
            InviteBorg();
            AssertBorgState();
            Assert.That(DeceptionState().BorgRemaining, Is.Positive);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().BorgRemaining, Is.Zero);
            var next = InvitePlayerBorg(player);
            Assert.That(next, Is.Not.SameAs(old));
            BorgRules.RespondBorg(old, _borg, true);
            BorgRules.CloseBorg(old, _borg);
            AssertBorgState(pending: true);
            AcceptBorg(next);
        });
    }

    [Test]
    public async Task ReplacedBorgMarkerDoesNotInheritConsentOrGetRemovedByTheOldLink()
    {
        var player = await StartBorgNetwork();
        await Server.WaitAssertion(() =>
        {
            var window = InvitePlayerBorg(player);
            AcceptBorg(window);
            SEntMan.RemoveComponent<MalfAiBorgLinkComponent>(_borg);
            var replacement = SEntMan.AddComponent<MalfAiBorgLinkComponent>(_borg);
            Assert.That(BorgRules.TryBorgState(window, _borg, out _, out _), Is.False);
            BorgRules.RespondBorg(window, _borg, false);
            Assert.That(_rule.BorgWindow, Is.Null);
            Assert.That(_rule.BorgRefusals, Does.Not.Contain(player.UserId));
            Assert.That(SComp<MalfAiBorgLinkComponent>(_borg), Is.SameAs(replacement));
            SEntMan.RemoveComponent<MalfAiBorgLinkComponent>(_borg);
        });
    }

    [TestCase("body", false)]
    [TestCase("body", true)]
    [TestCase("disconnect", true)]
    [TestCase("death", false)]
    [TestCase("death", true)]
    [TestCase("brain", true)]
    [TestCase("breaker", false)]
    [TestCase("breaker", true)]
    [TestCase("core", true)]
    [TestCase("disabled", true)]
    [TestCase("cancel", true)]
    public async Task BorgConsentEndsWithItsOriginalContext(string reason, bool accept)
    {
        var player = await StartBorgNetwork();
        MalfAiBorgEui window = null!;
        EntityUid replacement = default;
        await Server.WaitAssertion(() =>
        {
            window = InvitePlayerBorg(player);
            if (accept)
                AcceptBorg(window);
            switch (reason)
            {
                case "body":
                    replacement = SpawnInSector("PlayerBorgBattery");
                    var minds = SEntMan.System<SharedMindSystem>();
                    minds.TransferTo(minds.GetMind(_borg)!.Value, replacement);
                    Assert.That(player.AttachedEntity, Is.EqualTo(replacement));
                    break;
                case "death":
                    var mobs = SEntMan.System<MobStateSystem>();
                    mobs.ChangeMobState(_borg, MobState.Dead);
                    Assert.That(mobs.IsDead(_borg), Is.True);
                    Assert.That(_rule.BorgWindow, Is.Null);
                    break;
                case "brain":
                    Remove(SComp<BorgChassisComponent>(_borg).BrainEntity!.Value);
                    Assert.That(SComp<BorgChassisComponent>(_borg).BrainEntity, Is.Null);
                    break;
                case "breaker":
                    SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
                    break;
                case "core":
                    Remove(_brain);
                    Insert(SpawnAtCenter("Intellicard"));
                    break;
                case "disabled":
                    Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
                    break;
                case "cancel":
                    _rule.Window!.HandleMessage(new MalfAiBorgCancelMessage());
                    break;
            }
            if (!accept)
            {
                BorgRules.RespondBorg(window, _borg, true);
                Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.False);
            }
        });
        if (reason == "disconnect")
            await Server.RemoveDummySession(player);
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(BorgRules.TryBorgState(window, _borg, out _, out _), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.False);
            if (reason == "body")
                Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(replacement), Is.False);
            if (reason == "disabled")
            {
                AssertNoRole();
                Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
                BorgRules.RespondBorg(window, _borg, true);
                Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.False);
            }
            if (reason is not ("core" or "disabled"))
                AssertBorgState();
        });
    }

    [Test]
    public async Task BorgLinkShowsUpCloseAndResetTakesFourSecondsWithMultitool()
    {
        var player = await StartBorgNetwork();
        EntityUid user = default, tool = default;
        var hands = SEntMan.System<SharedHandsSystem>();
        var verbs = SEntMan.System<SharedVerbSystem>();
        var label = string.Empty;
        await Server.WaitAssertion(() =>
        {
            user = SpawnInSector("MobHuman");
            tool = SpawnInSector("Multitool");
            var far = SEntMan.SpawnAtPosition("MobHuman", _center.Offset(new Vector2(-4, 0)));
            label = Loc.GetString("malf-ai-borg-reset");
            var window = InvitePlayerBorg(player);
            var nearBefore = InspectApc(_borg, user);
            var farBefore = InspectApc(_borg, far);
            AcceptBorg(window);
            Assert.That(InspectApc(_borg, user), Is.Not.EqualTo(nearBefore));
            Assert.That(InspectApc(_borg, far), Is.EqualTo(farBefore));
            Assert.That(HasReset(), Is.False);
            StartReset();
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(user), Is.True);
            Assert.That(hands.TryDrop(user, tool), Is.True);
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            AssertBorgState(linked: true);
            Assert.That(HasReset(), Is.False);
            StartReset();
        });
        await RunSeconds(3.75f);
        await Server.WaitAssertion(() => AssertBorgState(linked: true));
        await RunSeconds(1.25f);
        await Server.WaitAssertion(() =>
        {
            AssertBorgState();
            Assert.That(HasReset(), Is.False);
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
        });

        bool HasReset() => verbs.GetLocalVerbs(_borg, user, typeof(AlternativeVerb)).Any(v => v.Text == label);

        void StartReset()
        {
            Assert.That(hands.TryPickupAnyHand(user, tool), Is.True);
            var verb = verbs.GetLocalVerbs(_borg, user, typeof(AlternativeVerb)).Single(v => v.Text == label);
            verbs.ExecuteVerb(verb, user, _borg);
        }
    }

    [Test]
    public async Task BorgResetDoAfterFromPreviousLinkDoesNotBreakNewAlliance()
    {
        var player = await StartBorgNetwork();
        EntityUid user = default, tool = default;
        var hands = SEntMan.System<SharedHandsSystem>();
        var verbs = SEntMan.System<SharedVerbSystem>();
        var label = string.Empty;
        var firstLinkId = 0;
        var secondLinkId = 0;
        MalfAiBorgEui second = null!;
        await Server.WaitAssertion(() =>
        {
            user = SpawnInSector("MobHuman");
            tool = SpawnInSector("Multitool");
            label = Loc.GetString("malf-ai-borg-reset");
            Assert.That(hands.TryPickupAnyHand(user, tool), Is.True);

            var first = InvitePlayerBorg(player);
            AcceptBorg(first);
            firstLinkId = SComp<MalfAiBorgLinkComponent>(_borg).LinkId;
            Assert.That(firstLinkId, Is.Positive);
            StartReset();
        });
        await RunSeconds(1.0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(user), Is.True);
            AssertBorgState(linked: true);
            _rule.Window!.HandleMessage(new MalfAiBorgCancelMessage());
            AssertBorgState();

            _rule.BorgReady = TimeSpan.Zero;
            second = InvitePlayerBorg(player);
            AcceptBorg(second);
            secondLinkId = SComp<MalfAiBorgLinkComponent>(_borg).LinkId;
            Assert.That(secondLinkId, Is.Positive.And.Not.EqualTo(firstLinkId));
        });
        await RunSeconds(4.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(user), Is.False);
            AssertBorgState(linked: true);
            Assert.That(SComp<MalfAiBorgLinkComponent>(_borg).LinkId, Is.EqualTo(secondLinkId));
            Assert.That(BorgRules.TryBorgState(second, _borg, out var linked, out _), Is.True);
            Assert.That(linked, Is.True);
            StartReset();
        });
        await RunSeconds(5.0f);
        await Server.WaitAssertion(() =>
        {
            AssertBorgState();
            Assert.That(HasReset(), Is.False);
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
        });

        bool HasReset() => verbs.GetLocalVerbs(_borg, user, typeof(AlternativeVerb)).Any(v => v.Text == label);

        void StartReset()
        {
            var verb = verbs.GetLocalVerbs(_borg, user, typeof(AlternativeVerb)).Single(v => v.Text == label);
            verbs.ExecuteVerb(verb, user, _borg);
        }
    }

    private async Task<(ICommonSession AiPlayer, ICommonSession BorgPlayer, EntityUid ClientMind)> StartClientBorgNetwork(
        bool clientIsBorg = true)
    {
        await Server.WaitPost(() =>
        {
            Config.SetCVar(CCVars.GameLobbyEnabled, true);
            Config.SetCVar(CCVars.GameMap, "MalfAiTestMap");
            Ticker.RestartRound();
            Ticker.PauseStart();
            Ticker.SetGamePreset("sandbox");
            Ticker.StartRound(force: true);
        });
        var aiPlayer = await Server.AddDummySession();
        var borgPlayer = clientIsBorg ? ServerSession! : await Server.AddDummySession();
        await RunTicksSync(5);
        await Pair.SetAntagPreference("MalfAi", true, aiPlayer.UserId);
        await Pair.SetAntagPreference("MalfAi", false);
        var map = await Pair.CreateTestMap();
        _center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));

        EntityUid clientMind = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(aiPlayer.Status, Is.EqualTo(SessionStatus.InGame));
            Assert.That(borgPlayer.Status, Is.EqualTo(SessionStatus.InGame));

            var station = CreateTestStation(map.Grid);
            for (var x = 1; x <= 3; x++)
                SEntMan.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            var jobs = SEntMan.System<ServerStationJobsSystem>();
            Assert.That(jobs.TrySetJobSlot(station, "StationAi", 1, createSlot: true), Is.True);
            Assert.That(jobs.TryAssignJob(station, "StationAi", aiPlayer.UserId), Is.True);
            Assert.That(jobs.TrySetJobSlot(station, "Borg", clientIsBorg ? 1 : 2, createSlot: true), Is.True);
            Assert.That(jobs.TryAssignJob(station, "Borg", borgPlayer.UserId), Is.True);
            if (!clientIsBorg)
                Assert.That(jobs.TryAssignJob(station, "Borg", ServerSession!.UserId), Is.True);

            _core = SpawnAtCenter("PlayerStationAiEmpty");
            _brain = SpawnAtCenter("StationAiBrain");
            _apc = SpawnAtCenter("APCBasic");
            _netApc = SEntMan.GetNetEntity(_apc);
            _camera = SEntMan.SpawnAttachedTo("SurveillanceCameraEngineering", _center.Offset(new Vector2(3, 0)));
            _borg = SpawnInSector("PlayerBorgBattery", 2);
            var power = SEntMan.System<SharedPowerReceiverSystem>();
            power.SetNeedsPower(_core, false);
            power.SetNeedsPower(_camera, false);
            Insert(_core);

            var minds = SEntMan.System<SharedMindSystem>();
            if (minds.TryGetMind(aiPlayer, out var existingAi, out _))
                minds.WipeMind(existingAi);
            _mind = minds.CreateMind(aiPlayer.UserId, "Network AI").Owner;
            minds.TransferTo(_mind, _brain);
            Roles.MindAddJobRole(_mind, jobPrototype: "StationAi");

            if (minds.TryGetMind(borgPlayer, out var existingBorg, out _))
                minds.WipeMind(existingBorg);
            var borgMind = minds.CreateMind(borgPlayer.UserId, "Allied Borg").Owner;
            minds.TransferTo(borgMind, _borg);
            Roles.MindAddJobRole(borgMind, jobPrototype: "Borg");

            if (clientIsBorg)
            {
                clientMind = borgMind;
            }
            else
            {
                if (minds.TryGetMind(ServerSession!, out var existingClient, out _))
                    minds.WipeMind(existingClient);
                clientMind = minds.CreateMind(ServerSession!.UserId, "Station Bystander").Owner;
                minds.TransferTo(clientMind, SpawnAtCenter("MobHuman"));
                Roles.MindAddJobRole(clientMind, jobPrototype: "Borg");
            }

            Assert.That(aiPlayer.AttachedEntity, Is.EqualTo(_brain));
            Assert.That(borgPlayer.AttachedEntity, Is.EqualTo(_borg));
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _rule = SComp<MalfAiRuleComponent>(gameRule!.Value.Owner);
            _rule.CaptureDuration = 0.3f * 15f / 18f;
            _rule.IncomeInterval = 200;
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind, out var role), Is.True);
            _role = role!.Value.Comp2;
            _role.Cpu = 0;
            OpenShop();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Assert.That(_rule.Links.ContainsKey(_apc), Is.True));
        return (aiPlayer, borgPlayer, clientMind);
    }

    [TestCase("stock")]
    [TestCase("renamed")]
    [TestCase("none")]
    public async Task SnapshotEvacuationSendsOneTimePrivateSectorHintToAlliedBorg(string beaconMode)
    {
        var (_, borgPlayer, _) = await StartClientBorgNetwork(clientIsBorg: true);
        EntityUid server = default;
        MalfAiBorgEui window = null!;
        var expected = string.Empty;
        (FixedPoint2 Order, string LawString, string? LawIdentifierOverride, bool Corrupted)[] lawsBefore = null!;
        string[] accessBefore = null!;

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("ResearchAndDevelopmentServer", offset: 1);
            if (beaconMode is "stock" or "renamed")
            {
                var beacon = SpawnInSector("DefaultStationBeaconMedical", offset: 1);
                if (beaconMode == "renamed")
                {
                    var rename = new NavMapBeaconConfigureBuiMessage("Custom rescue trap", true, Color.White) { Actor = _brain };
                    SEntMan.EventBus.RaiseLocalEvent(beacon, rename);
                    Assert.That(SComp<NavMapBeaconComponent>(beacon).Text, Is.EqualTo("Custom rescue trap"));
                }
            }
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            var laws = SEntMan.System<SiliconLawSystem>();
            lawsBefore = laws.GetLaws(_borg).Laws
                .Select(law => (law.Order, law.LawString, law.LawIdentifierOverride, law.Corrupted)).ToArray();
            accessBefore = SEntMan.System<AccessReaderSystem>().FindAccessTags(_borg)
                .Select(tag => tag.Id).OrderBy(id => id).ToArray();

            window = InvitePlayerBorg(borgPlayer);
            AcceptBorg(window);
            _role.Cpu = 40;
            PrepareSnapshotViaVerb(server);

            expected = beaconMode == "stock"
                ? Loc.GetString("malf-ai-snapshot-borg-rescue", ("sector", Loc.GetString("station-beacon-medical")))
                : Loc.GetString("malf-ai-snapshot-borg-rescue-unknown");
        });
        await RunUntilSynced();
        await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = new());
        try
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
            });
            await RunTicksSync(5);
            await RunUntilSynced();

            await Server.WaitAssertion(() =>
            {
                Assert.That(_rule.SnapshotUsed, Is.True);
                Assert.That(SnapshotCountIntellicards(), Is.EqualTo(1));
                Assert.That(_rule.Borg, Is.Null);
                Assert.That(window.IsShutDown, Is.True);
                Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.False);
                Assert.That(BorgRules.TryBorgState(window, _borg, out _, out _), Is.False);
                Assert.That(borgPlayer.AttachedEntity, Is.EqualTo(_borg));
                Assert.That(ActionCount(_borg), Is.Zero);

                var lawsAfter = SEntMan.System<SiliconLawSystem>().GetLaws(_borg).Laws
                    .Select(law => (law.Order, law.LawString, law.LawIdentifierOverride, law.Corrupted)).ToArray();
                var accessAfter = SEntMan.System<AccessReaderSystem>().FindAccessTags(_borg)
                    .Select(tag => tag.Id).OrderBy(id => id).ToArray();
                Assert.That(lawsAfter, Is.EqualTo(lawsBefore));
                Assert.That(accessAfter, Is.EqualTo(accessBefore));
            });

            await Client.WaitAssertion(() =>
            {
                var popups = CEntMan.System<MalfAiLurePopupSystem>().Messages!;
                Assert.That(popups.Count(m => m == expected), Is.EqualTo(1), $"Expected {expected}, received {string.Join(", ", popups)}");
                if (beaconMode == "renamed")
                    Assert.That(popups.Any(m => m.Contains("Custom rescue trap")), Is.False);
            });
        }
        finally
        {
            await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = null);
        }
    }

    [TestCase("stranger")]
    [TestCase("swapped")]
    [TestCase("swapped-out")]
    [TestCase("exited")]
    [TestCase("declined")]
    [TestCase("pending")]
    [TestCase("disconnected")]
    [TestCase("failed-transfer")]
    [TestCase("insert-cancelled")]
    public async Task SnapshotEvacuationWithholdsRescueHintFromInvalidRecipientsAndFailedTransfers(string scenario)
    {
        var clientIsBorg = scenario is not ("stranger" or "swapped" or "disconnected");
        var (_, borgPlayer, clientMind) = await StartClientBorgNetwork(clientIsBorg);
        EntityUid server = default;
        MalfAiBorgEui window = null!;
        var rescueWithSector = string.Empty;
        var rescueUnknown = string.Empty;

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("ResearchAndDevelopmentServer", offset: 1);
            SpawnInSector("DefaultStationBeaconMedical", offset: 1);
            rescueWithSector = Loc.GetString("malf-ai-snapshot-borg-rescue", ("sector", Loc.GetString("station-beacon-medical")));
            rescueUnknown = Loc.GetString("malf-ai-snapshot-borg-rescue-unknown");
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            window = InvitePlayerBorg(borgPlayer);
            if (scenario is not ("declined" or "pending"))
                AcceptBorg(window);

            _role.Cpu = 40;
            PrepareSnapshotViaVerb(server);

            var minds = SEntMan.System<SharedMindSystem>();
            switch (scenario)
            {
                case "swapped":
                {
                    var previous = minds.GetMind(_borg)!.Value;
                    minds.TransferTo(previous, SpawnInSector("MobHuman"));
                    minds.TransferTo(clientMind, _borg);
                    Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(_borg));
                    break;
                }
                case "swapped-out":
                {
                    var replacement = SpawnInSector("PlayerBorgBattery");
                    minds.TransferTo(minds.GetMind(_borg)!.Value, replacement);
                    Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(replacement));
                    break;
                }
                case "exited":
                    window.Close();
                    break;
                case "declined":
                    BorgRules.RespondBorg(window, _borg, false);
                    break;
                case "failed-transfer":
                    Assert.That(SEntMan.System<SharedEmpSystem>().TryEmpEffects(server, 0, TimeSpan.FromSeconds(30)), Is.True);
                    break;
            }
        });
        if (scenario == "disconnected")
        {
            await Server.RemoveDummySession(borgPlayer);
            await RunSeconds(0.5f);
        }

        await RunTicksSync(3);
        await RunUntilSynced();
        await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = new());
        try
        {
            await Server.WaitAssertion(() =>
            {
                if (scenario == "disconnected")
                {
                    Assert.That(borgPlayer.Status, Is.EqualTo(SessionStatus.Disconnected));
                    Assert.That(_rule.Borg, Is.Null);
                    Assert.That(BorgRules.TryBorgState(window, _borg, out _, out _), Is.False);
                }

                var probe = SEntMan.System<MalfAiSnapshotInsertProbe>();
                if (scenario == "insert-cancelled")
                    probe.Brain = _brain;
                try
                {
                    Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
                    if (scenario == "insert-cancelled")
                    {
                        Assert.That(probe.Rejected, Is.True);
                        Assert.That(probe.RestoredTo, Is.EqualTo(_core));
                    }
                }
                finally
                {
                    probe.Brain = null;
                }
            });
            await RunTicksSync(5);
            await RunUntilSynced();

            await Server.WaitAssertion(() =>
            {
                var shouldEvacuate = scenario is not ("failed-transfer" or "insert-cancelled");
                Assert.That(_rule.SnapshotUsed, Is.EqualTo(shouldEvacuate));
                Assert.That(SnapshotCountIntellicards(), Is.EqualTo(shouldEvacuate ? 1 : 0));
                Assert.That(_rule.Borg, Is.Null);
                // Disconnect calls Closed directly, without BaseEui.Shutdown.
                if (scenario != "disconnected")
                    Assert.That(window.IsShutDown, Is.True);
                Assert.That(((MalfAiBorgState) window.GetNewState()).Valid, Is.False);
                Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.False);
            });

            await Client.WaitAssertion(() =>
            {
                var popups = CEntMan.System<MalfAiLurePopupSystem>().Messages!;
                Assert.That(popups, Does.Not.Contain(rescueWithSector).And.Not.Contain(rescueUnknown));
            });
        }
        finally
        {
            await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = null);
        }
    }
}

public sealed partial class MalfAiSnapshotInsertProbe : EntitySystem
{
    public EntityUid? Brain;
    public bool Rejected;
    public EntityUid? RestoredTo;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StationAiHolderComponent, ItemSlotInsertAttemptEvent>(OnInsertAttempt);
        SubscribeLocalEvent<EntInsertedIntoContainerMessage>(OnRestored);
    }

    private void OnInsertAttempt(Entity<StationAiHolderComponent> ent, ref ItemSlotInsertAttemptEvent args)
    {
        if (args.Item != Brain || EntityManager.System<SharedContainerSystem>().TryGetContainingContainer(args.Item, out _))
            return;

        args.Cancelled = true;
        Rejected = true;
    }

    private void OnRestored(EntInsertedIntoContainerMessage args)
    {
        if (Rejected && args.Entity == Brain && args.Container.ID == StationAiCoreComponent.Container)
            RestoredTo = args.Container.Owner;
    }
}
