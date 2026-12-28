#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.Boris;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.IntegrationTests.Fixtures;
using Content.Server.Doors;
using Content.Server.GameTicking;
using Content.Server.Light.Components;
using Content.Server.Objectives;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Silicons.Laws;
using Content.Server.Silicons.StationAi;
using Content.Server.Station.Systems;
using Content.Server.Wires;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.APC;
using Content.Shared.CCVar;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Lock;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Objectives.Systems;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Roles;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Station.Components;
using Content.Shared.StationAi;
using Content.Shared.SurveillanceCamera;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.Verbs;
using Content.Shared.Wires;
using Content.Trauma.Common.Silicons.Borgs;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Utility;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest : GameTest
{
    private static readonly EntProtoId Rule = "MalfAi";
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Map = """
        - type: gameMap
          id: MalfAiTestMap
          mapName: MalfAiTestMap
          mapPath: /Maps/Test/empty.yml
          minPlayers: 0
          stations:
            Empty:
              stationProto: StandardNanotrasenStation
              components:
              - type: StationNameSetup
                mapNameTemplate: "Malf AI test"
              - type: StationTraits
                rolls: 0
                groups: {}
              - type: StationJobs
                availableJobs:
                  Passenger: [-1, -1]
        """;

    private EntityUid _brain, _core, _mind, _apc, _camera, _borg, _ruleId;
    private NetEntity _netApc;
    private EntityCoordinates _center;
    private MalfAiRuleComponent _rule = default!;
    private MalfAiRoleComponent _role = default!;
    private SharedActionsSystem Actions => SEntMan.System<SharedActionsSystem>();
    private SharedRoleSystem Roles => SEntMan.System<SharedRoleSystem>();
    private ServerGameTicker Ticker => SEntMan.System<ServerGameTicker>();
    private IConfigurationManager Config => Server.ResolveDependency<IConfigurationManager>();

    private EntityUid CreateTestStation(EntityUid grid)
    {
        var station = SEntMan.SpawnEntity("TestStation", MapCoordinates.Nullspace);
        SEntMan.System<ServerStationSystem>().AddGridToStation(station, grid, owned: true);
        return station;
    }

    private async Task StartStation()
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
        await Pair.SetAntagPreference("MalfAi", true);
        var map = await Pair.CreateTestMap();
        _center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            var station = CreateTestStation(map.Grid);
            for (var x = 1; x <= 3; x++)
                SEntMan.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            var jobs = SEntMan.System<ServerStationJobsSystem>();
            var player = ServerSession!;
            Assert.That(jobs.TrySetJobSlot(station, "StationAi", 1, createSlot: true), Is.True);
            Assert.That(jobs.TryAssignJob(station, "StationAi", player.UserId), Is.True);
            _core = SpawnAtCenter("PlayerStationAiEmpty");
            _brain = SpawnAtCenter("StationAiBrain");
            _apc = SpawnAtCenter("APCBasic");
            _netApc = SEntMan.GetNetEntity(_apc);
            _camera = SEntMan.SpawnAttachedTo("SurveillanceCameraEngineering", _center.Offset(new Vector2(3, 0)));
            _borg = SpawnAtCenter("BorgChassisGeneric");
            var power = SEntMan.System<SharedPowerReceiverSystem>();
            power.SetNeedsPower(_core, false);
            power.SetNeedsPower(_camera, false);
            Insert(_core);
            var minds = SEntMan.System<SharedMindSystem>();
            if (minds.TryGetMind(player, out var current, out _))
                minds.WipeMind(current);
            _mind = minds.CreateMind(player.UserId, "Network AI").Owner;
            minds.TransferTo(_mind, _brain);
            Roles.MindAddJobRole(_mind, jobPrototype: "StationAi");
            Assert.That(player.AttachedEntity, Is.EqualTo(_brain));
            Assert.That(Config.GetCVar(ArcaneCVars.MalfAiEnabled), Is.False);
        });
        await RunTicksSync(5);
    }

    [Test]
    public async Task SmallMapWithoutNamedDistrictsStillHasAReachableTransmission()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Required, Is.EqualTo(1));
            Assert.That(_rule.RequiredFragmentCount, Is.EqualTo(1));
            Assert.That(_rule.PhysicalFragmentSources, Is.True);
            _rule.FragmentDuration = 1;
            _rule.TransmissionDuration = 1;
            Specialize(MalfAiSpecialization.Control);
            OpenShop();
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.Keys, Is.EquivalentTo(new[] { _apc }));
            Assert.That(DeceptionState().CanExtract, Is.True);
        });
        await CollectFragments(_apc);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().CanTransmit, Is.True);
            Transmit();
            Assert.That(_rule.Finalizing, Is.True);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => AssertVictory(MalfAiRoute.Extraction));
    }

    [Test]
    public async Task DefaultTransmissionNeedsFiveOfTwentySevenAndFullCountdown()
    {
        await StartStation();
        // The core's own 50 kJ APC drains under its 500 W load before a full takeover.
        var targets = new List<EntityUid>();
        var rotated = new List<NetEntity>();
        await Server.WaitAssertion(() =>
        {
            var grid = SComp<TransformComponent>(_apc).GridUid!.Value;
            var maps = SEntMan.System<SharedMapSystem>();
            var mapGrid = SComp<MapGridComponent>(grid);
            var tile = maps.GetTileRef(grid, mapGrid, Vector2i.Zero).Tile;
            for (var i = 1; i < 27; i++)
            {
                var pos = new Vector2i(i % 6, i / 6);
                maps.SetTile((grid, mapGrid), pos, tile);
                var apc = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(pos));
                SEntMan.System<SharedTransformSystem>().SetLocalRotation(apc, Angle.FromDegrees(90 * (i % 4)));
                targets.Add(apc);
                if (i <= 4)
                    rotated.Add(SEntMan.GetNetEntity(apc));
            }

            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _rule = SComp<MalfAiRuleComponent>(gameRule!.Value.Owner);
            _rule.CaptureDuration = 0.1f;
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Required, Is.EqualTo(5));
            _role = SComp<MalfAiRoleComponent>(_rule.Role);
            Specialize(MalfAiSpecialization.Control);
        });
        foreach (var target in targets.Take(6))
        {
            await Server.WaitAssertion(() => Capture(target));
            await RunSeconds(0.25f);
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(6));
            Assert.That(_rule.Held, Is.Zero);
            StartFinale();
        });
        await RunSeconds(16);
        await Client.WaitAssertion(() =>
        {
            foreach (var apc in rotated)
                AssertDisplay(true, apc);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(6), "Every captured APC now earns CPU within the eight-link limit.");
            SEntMan.System<ApcSystem>().ApcToggleBreaker(targets[5]);
        });
        await RunSeconds(133);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(5));
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_role.Completed, Is.False);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Completed, Is.True);
            Assert.That(_role.Cpu, Is.EqualTo(51), "Five surviving APCs earned ten CPU each; the lost sixth earned one.");
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        });
    }

    [Test]
    public async Task TransmissionLocksSelectionAndLimitsReservesUntilRetry()
    {
        await StartNetwork();
        var targets = new List<EntityUid> { _apc };
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Assert.That(_rule.Required, Is.EqualTo(1));
            for (var x = 1; x <= 3; x++)
                targets.Add(SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(x, 0))));
            OpenShop();
        });
        await RunTicksSync(5);
        foreach (var target in targets)
        {
            await Server.WaitAssertion(() => Capture(target));
            await RunSeconds(0.5f);
        }

        void Select(EntityUid target, bool selected) =>
            _rule.Window!.HandleMessage(new MalfAiSelectMessage(SEntMan.GetNetEntity(target), selected));

        MalfAiState State() => (MalfAiState) _rule.Window!.GetNewState();
        await Client.WaitAssertion(() =>
        {
            var window = Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();
            Assert.That(window.FindControl<Button>("ToggleLink").Disabled, Is.False);
            Assert.That(window.FindControl<Button>("StartTransmissionButton").Disabled, Is.True, "Fragments have not been collected.");
            Assert.That(window.FindControl<OptionButton>("SectorSelection").ItemCount, Is.EqualTo(4));
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(State().Links, Is.EqualTo(4));
            Assert.That(State().FinaleCount, Is.EqualTo(3));
            Select(targets[3], true);
            Assert.That(State().FinaleCount, Is.EqualTo(3));
            foreach (var target in targets.Take(3))
                Select(target, false);
            Select(_camera, true);
            _rule.Window!.HandleMessage(new MalfAiTransmitMessage(DeceptionState().GetFinaleTargets()));
            Assert.That(_rule.Finalizing, Is.False);
            Select(targets[3], true);
            Select(targets[3], true);
            Assert.That(State().Sectors.Single(s => s.Selected).Apc, Is.EqualTo(SEntMan.GetNetEntity(targets[3])));
            StartFinale();
            Select(_apc, true);
            Select(targets[3], false);
            Assert.That(State().Sectors.Single(s => s.Selected).Apc, Is.EqualTo(SEntMan.GetNetEntity(targets[3])));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(targets[3]);
        });
        await RunSeconds(0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State().Links, Is.EqualTo(3));
            Assert.That(State().Finalizing, Is.False, "Unselected APCs cannot replace a lost key link.");
            Assert.That(State().RetryRemaining, Is.EqualTo(30));
            Select(_apc, true);
            _rule.Window!.HandleMessage(new MalfAiTransmitMessage(DeceptionState().GetFinaleTargets()));
            Assert.That(_rule.Finalizing, Is.False);
        });
        await RunSeconds(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State().RetryRemaining, Is.Zero);
            StartFinale();
            SEntMan.System<ApcSystem>().ApcToggleBreaker(targets[3]);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(targets[3]));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State().Links, Is.EqualTo(4));
            Assert.That(State().FinaleCount, Is.EqualTo(1), "New links must not replenish the locked selection.");
        });
        await Client.WaitAssertion(() =>
        {
            var window = Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();
            Assert.That(window.FindControl<Button>("ToggleLink").Visible, Is.False);
            Assert.That(window.FindControl<Button>("StartTransmissionButton").Disabled, Is.True);
        });
    }

    [Test]
    public async Task CrewSeesKeyLinksOnlyDuringTransmissionAndRepairInstructionsUpClose()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var nearby = SpawnAtCenter("MobHuman");
            var distant = SEntMan.SpawnAtPosition("MobHuman", _center.Offset(new Vector2(4, 0)));
            var examine = SEntMan.System<ExamineSystemShared>();
            string Inspect(EntityUid user) => examine.GetExamineText(_apc, user).ToString();
            var clue = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-examine"));
            var key = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-examine-finale"));
            var details = Loc.GetString("malf-ai-examine-details");
            Assert.That(Inspect(nearby), Does.Contain(details).And.Not.Contain(key));
            Assert.That(Inspect(distant), Does.Contain(clue).And.Not.Contain(details));
            StartFinale();
            Assert.That(Inspect(distant), Does.Contain(key));
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            Assert.That(Inspect(nearby), Does.Not.Contain(clue).And.Not.Contain(key));
            Assert.That(_rule.FinaleLinks, Is.Empty);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task QuotaExcludesRestrictedApcsButCountsOpenBreakers(bool restrictedOnly)
    {
        await StartStation();
        await Server.WaitAssertion(() =>
        {
            SpawnAtCenter("APCXenoborg");
            if (restrictedOnly)
                SEntMan.DeleteEntity(_apc);
            else
            {
                SpawnAtCenter("APCBasic");
                SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
                Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False);
            }

            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _rule = SComp<MalfAiRuleComponent>(gameRule!.Value.Owner);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            if (restrictedOnly)
            {
                AssertNoRole();
                return;
            }

            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.True);
            Assert.That(_rule.Required, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task QuotaRequiresWorkingCameraCoverage()
    {
        await StartStation();
        await Server.WaitAssertion(() =>
        {
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            SEntMan.System<SharedSurveillanceCameraSystem>().SetActive(_camera, false);
            Assert.That(Ticker.StartGameRule(Rule), Is.True);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            SEntMan.System<SharedSurveillanceCameraSystem>().SetActive(_camera, true);
            SEntMan.SpawnAttachedTo("WallSolid", _center.Offset(new Vector2(1, 0)));
            for (var i = 0; i < 2; i++)
                SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _rule = SComp<MalfAiRuleComponent>(gameRule!.Value.Owner);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Required, Is.EqualTo(2), "The third APC is behind an opaque wall.");
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind, out var role), Is.True);
            _role = role!.Value.Comp2;
            OpenShop();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            _rule.Window.HandleMessage(new MalfAiTransmitMessage(DeceptionState().GetFinaleTargets()));
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.TransmissionDuration, Is.EqualTo(150));
            Assert.That(_rule.CpuCapacity, Is.EqualTo(120));
            Assert.That(_rule.IncomeInterval, Is.EqualTo(15));
            Assert.That(_rule.CaptureDuration, Is.EqualTo(15));
            Assert.That(_rule.AcceleratedDuration, Is.EqualTo(9));
            Assert.That(_rule.IncomeLimit, Is.EqualTo(8));
            var state = (MalfAiState) _rule.Window.GetNewState();
            Assert.That(state.IncomeInterval, Is.EqualTo(15f));
            Assert.That(state.CaptureDuration, Is.EqualTo(18f));
            Assert.That(state.AcceleratedDuration, Is.EqualTo(11f));
        });
    }

    [Test]
    public async Task CoreBackupPreservesOnlyLiveLinksAndNeverAdvancesFinale()
    {
        await StartNetwork();
        EntityUid second = default;
        EntityUid shop = default, capture = default;
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        var apcs = SEntMan.System<ApcSystem>();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            Assert.That(_rule.BackupGrace, Is.EqualTo(TimeSpan.FromSeconds(20)));
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(0.55f);
        await Server.WaitAssertion(() =>
        {
            StartFinale();
            Assert.That(SComp<ApcPowerReceiverComponent>(_core).Provider, Is.SameAs(SComp<ApcPowerProviderComponent>(_apc)));
        });
        await RunSeconds(0.2f);
        await Server.WaitAssertion(() =>
        {
            var elapsed = _rule.Held;
            Assert.That(elapsed, Is.Positive);
            StartFinale();
            Assert.That(_rule.Held, Is.EqualTo(elapsed));
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            shop = _rule.Shop!.Value;
            capture = _rule.Capture!.Value;
            power.SetNeedsPower(_core, true);
            apcs.ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.BackupUntil, Is.Not.Null);
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.Held, Is.Zero);
            Assert.That(_role.Cpu, Is.Zero);
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(ActionCount(_brain), Is.Zero);
            Assert.That(Actions.GetAction(shop)!.Value.Comp.AttachedEntity, Is.Null);
            Assert.That(Actions.GetAction(capture)!.Value.Comp.AttachedEntity, Is.Null);
            Assert.That(_rule.Links.Keys.Single(), Is.EqualTo(second));
            power.SetNeedsPower(_core, false);
        });
        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.BackupUntil, Is.Null);
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(_rule.Shop, Is.EqualTo(shop));
            Assert.That(_rule.Capture, Is.EqualTo(capture));
            Assert.That(_role.Cpu, Is.EqualTo(1));
            Assert.That(_rule.Finalizing, Is.False);
            _rule.BackupGrace = TimeSpan.FromSeconds(0.5);
            power.SetNeedsPower(_core, true);
        });
        await RunSeconds(0.8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Sectors, Is.Empty);
            Assert.That(_role.Cpu, Is.EqualTo(1));
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(second), Is.False);
            Assert.That(ActionCount(_brain), Is.Zero);
            power.SetNeedsPower(_core, false);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(_rule.Shop, Is.EqualTo(shop));
            Assert.That(_rule.Capture, Is.EqualTo(capture));
            power.SetNeedsPower(_core, true);
        });
        await RunSeconds(0.8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ActionCount(_brain), Is.Zero);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            power.SetNeedsPower(_core, false);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ActionCount(_brain), Is.Zero);
            Assert.That(Actions.GetAction(shop), Is.Null);
            Assert.That(Actions.GetAction(capture), Is.Null);
        });
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task BackupRestoresOnlySurvivingActionsWhenPowerReturns(bool expired, bool detached)
    {
        await StartNetwork();
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        await Server.WaitAssertion(() =>
        {
            if (expired)
                _rule.BackupGrace = TimeSpan.FromSeconds(0.5);
            power.SetNeedsPower(_core, true);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.3f);
        EntityUid shop = default, capture = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.BackupUntil == null, Is.EqualTo(expired));
            Assert.That(_rule.BackupActions, Is.Not.Null);
            Assert.That(ActionCount(_brain), Is.Zero);
            var actions = _rule.BackupActions!.Value;
            shop = actions.Shop;
            capture = actions.Capture;
            if (detached)
            {
                SEntMan.System<ActionContainerSystem>().RemoveAction(shop);
                Assert.That(Actions.GetAction(shop)!.Value.Comp.Container, Is.Null);
                Actions.GrantContainedAction(_brain, _brain, capture);
                Assert.That(Actions.GetAction(capture)!.Value.Comp.AttachedEntity, Is.EqualTo(_brain));
            }
            else
                SEntMan.QueueDeleteEntity(shop);
            power.SetNeedsPower(_core, false);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(shop), Is.True);
            Assert.That(_rule.Shop, Is.Not.EqualTo(shop));
            Assert.That(_rule.Capture, Is.EqualTo(capture));
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            OpenShop();
            Assert.That(_rule.Window, Is.Not.Null);
        });
    }

    [Test]
    public async Task CameraRecoveryClearsSixEmpEffectsAndRespectsPowerAndWires()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Capture();
        });
        await RunSeconds(0.5f);
        var emp = SEntMan.System<SharedEmpSystem>();
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        var duration = TimeSpan.FromSeconds(60);
        EntityUid distant = default, unpowered = default;
        var nearby = new List<EntityUid>();
        await Server.WaitAssertion(() =>
        {
            OpenShop();
            var window = _rule.Window!;
            var restore = new MalfAiAbilityMessage(MalfAiModule.Cameras, _netApc);
            _role.Cpu = 80;
            window.HandleMessage(restore);
            Assert.That(_role.Cpu, Is.EqualTo(80), "No cameras affected by EMP.");
            var wire = SEntMan.System<WiresSystem>().TryGetWires<AiVisionWireAction>(_camera).Single();
            var engineer = SpawnAtCenter("MobHuman");
            Assert.That(wire.Action!.Cut(engineer, wire), Is.True);
            wire.IsCut = true;
            Assert.That(emp.TryEmpEffects(_camera, 0, duration), Is.True);
            window.HandleMessage(restore);
            Assert.That(SComp<StationAiVisionComponent>(_camera).Enabled, Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(80));

            var grid = SComp<TransformComponent>(_apc).GridUid!.Value;
            var maps = SEntMan.System<SharedMapSystem>();
            var mapGrid = SComp<MapGridComponent>(grid);
            var tile = maps.GetTileRef(grid, mapGrid, Vector2i.Zero).Tile;
            for (var x = 4; x <= 15; x++)
                maps.SetTile((grid, mapGrid), new Vector2i(x, 0), tile);
            distant = SEntMan.SpawnAttachedTo("SurveillanceCameraEngineering", _center.Offset(new Vector2(15, 0)));
            unpowered = SpawnAtCenter("SurveillanceCameraEngineering");
            power.SetNeedsPower(distant, false);
            power.SetNeedsPower(unpowered, false);
            for (var i = 0; i < 7; i++)
            {
                var camera = SpawnAtCenter("SurveillanceCameraEngineering");
                nearby.Add(camera);
                power.SetNeedsPower(camera, false);
            }
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            foreach (var camera in nearby.Append(distant).Append(unpowered))
            {
                Assert.That(emp.TryEmpEffects(camera, 0, duration), Is.True);
                Assert.That(SComp<SurveillanceCameraComponent>(camera).Active, Is.False);
            }
            power.SetPowerDisabled(unpowered, true);
            var window = _rule.Window!;
            var restore = new MalfAiAbilityMessage(MalfAiModule.Cameras, _netApc);
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Cameras, SEntMan.GetNetEntity(_core)));
            window.HandleMessage(new MalfAiAbilityMessage((MalfAiModule) 200, _netApc));
            Assert.That(_role.Cpu, Is.EqualTo(80));
            window.HandleMessage(restore);
            window.HandleMessage(restore);
            Assert.That(nearby.Count(c => SComp<SurveillanceCameraComponent>(c).Active), Is.EqualTo(6));
            Assert.That(nearby.Count(c => SEntMan.HasComponent<EmpDisabledComponent>(c)), Is.EqualTo(1));
            foreach (var excluded in new[] { _camera, distant, unpowered })
            {
                Assert.That(SEntMan.HasComponent<EmpDisabledComponent>(excluded), Is.True);
                Assert.That(SComp<SurveillanceCameraComponent>(excluded).Active, Is.False);
            }
            Assert.That(_role.Cpu, Is.EqualTo(65));
            var state = (MalfAiState) window.GetNewState();
            Assert.That(state.CamerasRemaining, Is.EqualTo(36));
            Assert.That(state.Sectors.Single().Apc, Is.EqualTo(_netApc));
        });
    }

    [Test]
    public async Task LockdownRequiresAiControlAndAccessBeforeClosingAndBolting()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Capture();
        });
        await RunSeconds(0.5f);
        EntityUid door = default;
        var doors = SEntMan.System<SharedDoorSystem>();
        var access = SEntMan.System<AccessReaderSystem>();
        await Server.WaitAssertion(() =>
        {
            door = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(2, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(door, false);
            _rule.IncomeInterval = 100;
        });
        await RunSeconds(0.3f);
        await Server.WaitAssertion(() =>
        {
            var engineer = SpawnAtCenter("MobHuman");
            var wire = SEntMan.System<WiresSystem>().TryGetWires<AiInteractWireAction>(door).Single();
            var lockdown = new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc);
            _role.Cpu = _rule.LockdownCost;
            OpenShop();
            Assert.That(wire.Action!.Cut(engineer, wire), Is.True);
            _rule.Window!.HandleMessage(lockdown);
            Assert.That(doors.IsBolted(door), Is.False);
            Assert.That(wire.Action!.Mend(engineer, wire), Is.True);
            var bolt = SComp<DoorBoltComponent>(door);
            doors.SetBoltWireCut((door, bolt), true);
            _rule.Window.HandleMessage(lockdown);
            Assert.That(doors.IsBolted(door), Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(_rule.LockdownCost));
            doors.SetBoltWireCut((door, bolt), false);
            Assert.That(doors.TryOpen(door), Is.True);
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(access.GetMainAccessReader(door, out var reader), Is.True);
            access.SetDenyTags(reader!.Value, ["Engineering"]);
            Assert.That(access.IsAllowed(_brain, door), Is.False);
            var lockdown = new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc);
            _rule.Window!.HandleMessage(lockdown);
            Assert.That(SComp<DoorComponent>(door).State, Is.EqualTo(DoorState.Open));
            Assert.That(_role.Cpu, Is.EqualTo(_rule.LockdownCost));
            Assert.That(_rule.Doors, Is.Empty);
            access.ClearDenyTags(reader.Value);
            _rule.Window.HandleMessage(lockdown);
            Assert.That(SComp<DoorComponent>(door).State, Is.EqualTo(DoorState.Closing));
            Assert.That(_role.Cpu, Is.Zero);
            access.SetDenyTags(reader.Value, ["Engineering"]);
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(doors.IsBolted(door), Is.False);
            Assert.That(_rule.Doors, Is.Empty);
            Assert.That(SEntMan.HasComponent<MalfAiLockdownComponent>(door), Is.False);
        });
    }

    [Test]
    public async Task CuttingAirlockWiresCancelsLockdownAndPreservesPinnedBolts()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Capture();
        });
        await RunSeconds(0.5f);
        EntityUid door = default, pinned = default;
        var doors = SEntMan.System<SharedDoorSystem>();
        await Server.WaitAssertion(() =>
        {
            door = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(1, 0)));
            pinned = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(2, 0)));
            var power = SEntMan.System<SharedPowerReceiverSystem>();
            power.SetNeedsPower(door, false);
            power.SetNeedsPower(pinned, false);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = _rule.LockdownCost;
            OpenShop();
            _rule.Window!.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc));
            Assert.That(doors.IsBolted(door), Is.True);
            Assert.That(doors.IsBolted(pinned), Is.True);
            var engineer = SpawnAtCenter("MobHuman");
            var clue = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-lockdown-examine"));
            Assert.That(SEntMan.System<ExamineSystemShared>().GetExamineText(door, engineer).ToString(),
                Does.Contain(clue));
            var wires = SEntMan.System<WiresSystem>();
            var control = wires.TryGetWires<AiInteractWireAction>(door).Single();
            var bolt = wires.TryGetWires<DoorBoltWireAction>(pinned).Single();
            Assert.That(control.Action!.Cut(engineer, control), Is.True);
            Assert.That(bolt.Action!.Cut(engineer, bolt), Is.True);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Doors, Is.Empty);
            Assert.That(doors.IsBolted(door), Is.False);
            Assert.That(doors.IsBolted(pinned), Is.True);
        });
    }

    [Test]
    public async Task OrdinaryAiCanCycleTheBreakerWithoutMalfEffects()
    {
        await StartStation();
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<AccessReaderSystem>().TryClearAccesses((_apc, SComp<AccessReaderComponent>(_apc)));
            void Toggle() => SEntMan.EventBus.RaiseLocalEvent(_apc, new ApcToggleMainBreakerMessage { Actor = _brain });
            Toggle();
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.False);
            Toggle();
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiSignalComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            AssertNoRole();
        });
    }

    [TestCase(false, TestName = nameof(RapidBreakerResetInterruptsCaptureAndFinaleOnlyAfterAccessIsGranted))]
    [TestCase(true)]
    public async Task RapidBreakerResetInterruptsCaptureAndFinaleOnlyAfterAccessIsGranted(bool paused)
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            var uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            var meta = SEntMan.System<MetaDataSystem>();
            meta.SetEntityPaused(uid, paused);
            var user = SpawnAtCenter("MobHuman");
            void Toggle() => SEntMan.EventBus.RaiseLocalEvent(_apc, new ApcToggleMainBreakerMessage { Actor = user });
            Toggle();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            SEntMan.System<AccessReaderSystem>().TryClearAccesses((_apc, SComp<AccessReaderComponent>(_apc)));
            Toggle();
            Toggle();
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            Assert.That(_rule.Target, Is.Null);
            meta.SetEntityPaused(uid, false);
        });
        await RunSeconds(0.6f);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            StartFinale();
            var uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            var meta = SEntMan.System<MetaDataSystem>();
            meta.SetEntityPaused(uid, paused);
            var user = SpawnAtCenter("MobHuman");
            for (var i = 0; i < 2; i++)
                SEntMan.EventBus.RaiseLocalEvent(_apc, new ApcToggleMainBreakerMessage { Actor = user });
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.Aborts, Is.EqualTo(1));
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.FinaleLinks, Is.Empty);
            Assert.That(_role.Completed, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            meta.SetEntityPaused(uid, false);
        });
    }

    [Test]
    public async Task SiegeCannotSpendCpuWhenAnotherKeyIsAlreadyOffline()
    {
        var (apcs, _) = await StartExtractionNetwork();
        EntityUid door = default;
        var doors = SEntMan.System<SharedDoorSystem>();
        await Server.WaitAssertion(() =>
        {
            door = SpawnInSector("Airlock", 1);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(door, false);
            _rule.TransmissionDuration = 9;
            _role.Cpu = MalfAiState.SiegeCost;
            StartFinale();
        });
        await RunSeconds(3.5f);
        await Server.WaitAssertion(() =>
        {
            var provider = SComp<ApcPowerReceiverComponent>(door).Provider!.Owner;
            var other = apcs.First(uid => uid != provider);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(other);
            var siege = new MalfAiAbilityMessage(MalfAiModule.Siege, SEntMan.GetNetEntity(provider));
            _rule.Window!.HandleMessage(siege);
            Assert.That(_role.Cpu, Is.EqualTo(MalfAiState.SiegeCost));
            Assert.That(_rule.SiegeUsed, Is.False);
            Assert.That(doors.IsBolted(door), Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(other);
            _rule.Window.HandleMessage(siege);
            Assert.That(_role.Cpu, Is.Zero);
            Assert.That(_rule.SiegeUsed, Is.True);
            Assert.That(doors.IsBolted(door), Is.True);
        });
    }

    [Test]
    public async Task SectorLightsSkipEmergencyFixturesAndReleaseConvertedLights()
    {
        await StartSabotage();
        EntityUid emergency = default, light = default;
        await Server.WaitAssertion(() =>
        {
            emergency = SpawnAtCenter("Poweredlight");
            light = SpawnInSector("Poweredlight");
            foreach (var uid in new[] { emergency, light })
                SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            SEntMan.AddComponent<EmergencyLightComponent>(emergency);
            UseDeception(MalfAiModule.Lights);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(emergency), Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.True);
            SEntMan.AddComponent<EmergencyLightComponent>(light);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            Assert.That(_rule.Lights, Is.Empty);
        });
    }

    [Test]
    public async Task SiegeNeedsAnActiveFinaleLiveEquipmentAndCpuAndCannotBeReplayed()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            _rule.IncomeInterval = 300;
            _rule.TransmissionDuration = 9;
            Capture();
        });
        await RunSeconds(0.5f);
        var siege = new MalfAiAbilityMessage(MalfAiModule.Siege, _netApc);
        EntityUid door = default;
        var doors = SEntMan.System<SharedDoorSystem>();
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = 60;
            OpenShop();
            _rule.Window!.HandleMessage(siege);
            Assert.That(_rule.SiegeUsed, Is.False);
            StartFinale();
            _rule.Window!.HandleMessage(siege);
            Assert.That(_role.Cpu, Is.EqualTo(60));
        });
        await RunSeconds(3.3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(((MalfAiState) _rule.Window!.GetNewState()).SiegeUnlocked, Is.True);
            _rule.Window.HandleMessage(siege);
            Assert.That(_role.Cpu, Is.EqualTo(60));
            door = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(2, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(door, false);
        });
        await RunSeconds(0.3f);
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = MalfAiState.SiegeCost - 1;
            _rule.Window!.HandleMessage(siege);
            Assert.That(doors.IsBolted(door), Is.False);
            _role.Cpu = 60;
            _rule.Window.HandleMessage(siege);
            Assert.That(doors.IsBolted(door), Is.True);
            Assert.That(((MalfAiState) _rule.Window.GetNewState()).SiegeUsed, Is.True);
            _rule.Window.HandleMessage(siege);
            Assert.That(_role.Cpu, Is.EqualTo(60 - MalfAiState.SiegeCost));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(doors.IsBolted(door), Is.False);
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.SiegeUsed, Is.True);
        });
    }

    [Test]
    public async Task OpenAirlockClosesBeforeBoltingAndTimesOutWithoutOpening()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Capture();
        });
        await RunSeconds(0.5f);
        EntityUid door = default;
        var doors = SEntMan.System<SharedDoorSystem>();
        await Server.WaitAssertion(() =>
        {
            door = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(2, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(door, false);
            _rule.IncomeInterval = 100;
            _rule.LockdownDuration = TimeSpan.FromSeconds(3);
            _rule.LockdownCooldown = TimeSpan.FromSeconds(4);
        });
        await RunSeconds(0.3f);
        await Server.WaitAssertion(() => Assert.That(doors.TryOpen(door), Is.True));
        await RunSeconds(1.2f);
        var lockdown = new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<DoorComponent>(door).State, Is.EqualTo(DoorState.Open));
            _role.Cpu = 40;
            OpenShop();
            _rule.Window!.HandleMessage(lockdown);
            Assert.That(_role.Cpu, Is.EqualTo(20));
            Assert.That(doors.IsBolted(door), Is.False);
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<DoorComponent>(door).State, Is.EqualTo(DoorState.Closed));
            Assert.That(doors.IsBolted(door), Is.True);
        });
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(doors.IsBolted(door), Is.False);
            Assert.That(SComp<DoorComponent>(door).State, Is.EqualTo(DoorState.Closed));
            _rule.Window!.HandleMessage(lockdown);
            Assert.That(_role.Cpu, Is.Zero);
            Assert.That(doors.IsBolted(door), Is.True);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            Assert.That(doors.IsBolted(door), Is.False);
            Assert.That(_rule.Window, Is.Null);
        });
    }

    [Test]
    public async Task SectorEffectsRespectEngineerBoltsAndEndOnRepair()
    {
        await StartNetwork();
        EntityUid light = default, lateLight = default, door = default, bolted = default, manual = default;
        var doors = SEntMan.System<SharedDoorSystem>();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            light = SpawnAtCenter("Poweredlight");
            door = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(1, 0)));
            manual = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(2, 0)));
            bolted = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(3, 0)));
            foreach (var uid in new[] { light, door, manual, bolted })
                SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
            _rule.IncomeInterval = 100;
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            StartFinale();
            Assert.That(doors.TrySetBoltDown((bolted, SComp<DoorBoltComponent>(bolted)), true), Is.True);
            var window = _rule.Window!;
            var blink = new MalfAiAbilityMessage(MalfAiModule.Lights, _netApc);
            var lockdown = new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc);
            window.HandleMessage(blink);
            window.HandleMessage(lockdown);
            Assert.That(_rule.Lights, Is.Empty);
            Assert.That(_rule.Doors, Is.Empty);
            _role.Cpu = 80;
            window.HandleMessage(blink);
            window.HandleMessage(blink);
            Assert.That(_role.Cpu, Is.EqualTo(80), "Do not charge twice for the same light already blinking due to the finale.");
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.True);
            lateLight = SpawnAtCenter("Poweredlight");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(lateLight, false);
        });
        await RunSeconds(0.3f);
        await Server.WaitAssertion(() =>
        {
            var window = _rule.Window!;
            var blink = new MalfAiAbilityMessage(MalfAiModule.Lights, _netApc);
            var lockdown = new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc);
            // A fixture installed after the finale's snapshot is still a valid independent target.
            window.HandleMessage(blink);
            window.HandleMessage(blink);
            Assert.That(_role.Cpu, Is.EqualTo(68));
            Assert.That(_rule.Lights.ContainsKey(lateLight), Is.True);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(lateLight), Is.True);
            window.HandleMessage(lockdown);
            window.HandleMessage(lockdown);
            Assert.That(_role.Cpu, Is.EqualTo(48));
            Assert.That(doors.IsBolted(door), Is.True);
            Assert.That(doors.IsBolted(manual), Is.True);
            Assert.That(doors.TrySetBoltDown((manual, SComp<DoorBoltComponent>(manual)), false), Is.True);
            Assert.That(doors.TrySetBoltDown((manual, SComp<DoorBoltComponent>(manual)), true), Is.True);
            BeginRepair();
        });
        await RunSeconds(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.Held, Is.Zero);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Doors, Is.Empty);
            Assert.That(_rule.Lights, Is.Empty);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(lateLight), Is.False);
            Assert.That(doors.IsBolted(door), Is.False);
            Assert.That(SComp<DoorComponent>(door).State, Is.EqualTo(DoorState.Closed));
            Assert.That(doors.IsBolted(bolted), Is.True);
            Assert.That(doors.IsBolted(manual), Is.True);
            var state = (MalfAiState) _rule.Window!.GetNewState();
            Assert.That(state.LightsRemaining, Is.InRange(22, 24));
            Assert.That(state.LockdownRemaining, Is.InRange(42, 44));
        });
    }

    [Test]
    public async Task DestroyedApcCannotFinishHoldOrPayOnDeletionTick()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            // Both deadlines fall on the first tick after the link is established.
            _rule.CaptureDuration = _rule.IncomeInterval = _rule.TransmissionDuration = 0.001f;
            Capture();
        });
        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.Keys.Single(), Is.EqualTo(_apc));
            Assert.That(_role.Cpu, Is.Zero);
            Assert.That(_role.Completed, Is.False);
            StartFinale();
            SEntMan.QueueDeleteEntity(_apc);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_apc), Is.True);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Held, Is.Zero);
            Assert.That(_role.Cpu, Is.Zero);
            Assert.That(_role.Completed, Is.False);
            _apc = SpawnAtCenter("APCBasic");
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            SEntMan.QueueDeleteEntity(_camera);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_camera), Is.True);
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Links, Is.Empty, "A removed camera cannot complete the pending capture.");
            Assert.That(_role.Cpu, Is.Zero);
        });
    }

    [Test]
    public async Task CameraLossAndApcRecovery()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            OpenShop();
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            Assert.That(SEntMan.System<SharedEmpSystem>().TryEmpEffects(_camera, 0, TimeSpan.FromSeconds(1)), Is.True);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Capture();
            Assert.That(_rule.Target, Is.Null);
        });
        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            var user = SpawnAtCenter("MobHuman");
            var wire = SEntMan.System<WiresSystem>().TryGetWires<AiVisionWireAction>(_camera).Single();
            Assert.That(wire.Action!.Cut(user, wire), Is.True);
            Capture();
            Assert.That(_rule.Target, Is.Null);
            Assert.That(wire.Action.Mend(user, wire), Is.True);
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
        });
        await RunSeconds(1.1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.Keys.Single(), Is.EqualTo(_apc));
            Assert.That(_rule.Held, Is.Zero);
            StartFinale();
            SEntMan.System<SharedBatterySystem>().SetCharge(_apc, 0);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<PowerNetworkBatteryComponent>(_apc).NetworkBattery.CurrentStorage, Is.Zero);
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Held, Is.Zero);
            Assert.That(_role.Cpu, Is.Zero);
            Capture();
            Assert.That(_rule.Target, Is.Null);
            SEntMan.System<SharedBatterySystem>().SetCharge(_apc, 1000);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.Keys.Single(), Is.EqualTo(_apc));
            Assert.That(_role.Cpu, Is.Zero, "A new link cannot inherit the previous partial interval.");
            Capture();
            Assert.That(_rule.Target, Is.Null);
        });
        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(1));
            Assert.That(_rule.Window, Is.Not.Null);
            Ticker.EndRound();
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(ActionCount(_brain), Is.Zero);
            Assert.That(_role.Cpu, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ExistingObjectivePreventsPartialAssignment()
    {
        await StartStation();
        await Server.WaitAssertion(() =>
        {
            var data = SComp<MindComponent>(_mind);
            Assert.That(SEntMan.System<SharedMindSystem>().TryAddObjective(_mind, data, "MalfAiHoldObjective"), Is.True);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _ruleId = gameRule!.Value.Owner;
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Has.Count.EqualTo(1));
            var summary = new ObjectivesTextGetInfoEvent([], string.Empty);
            SEntMan.EventBus.RaiseLocalEvent(_ruleId, ref summary);
            Assert.That(summary.Minds, Is.Empty, "A failed assignment must not register the AI as an antagonist.");
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LostRoleClearsAssignmentWithoutCancellingWonIncident(bool won)
    {
        await StartSabotage();
        if (won)
        {
            await Server.WaitAssertion(() =>
            {
                _rule.TransmissionDuration = 0.001f;
                StartFinale();
            });
            await RunTicksSync(3);
        }

        await Server.WaitAssertion(() =>
        {
            if (won)
            {
                AssertVictory(MalfAiRoute.Extraction);
                Assert.That(_rule.NextIncidentTick, Is.Not.Null);
                // Direct deletion bypasses RoleRemovedEvent and must be caught on the next tick.
                SEntMan.DeleteEntity(_rule.Role);
                Assert.That(SEntMan.Deleted(_rule.Role), Is.True);
            }
            else
                SEntMan.RemoveComponent<MalfAiRoleComponent>(_rule.Role);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Mind, Is.Null);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            Assert.That(Roles.MindIsAntagonist(_mind), Is.False);
            AssertNoRole();
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.EqualTo(won));
            EndRoundWithReport();
            Assert.That(_rule.NextIncidentTick, Is.Null);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => AssertReportedOutcome(
            won ? MalfAiOutcome.Won : MalfAiOutcome.Cancelled,
            won ? MalfAiRoute.Extraction : MalfAiRoute.Undecided));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DisablingPausedRuleEndsAssignmentAndPreservesResult(bool won)
    {
        await StartSabotage();
        if (won)
        {
            await Server.WaitAssertion(() =>
            {
                _rule.TransmissionDuration = 0.001f;
                StartFinale();
            });
            await RunTicksSync(3);
            await Server.WaitAssertion(() => AssertVictory(MalfAiRoute.Extraction));
        }

        var expected = won ? MalfAiOutcome.Won : MalfAiOutcome.Cancelled;
        await Server.WaitAssertion(() =>
        {
            var uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            var meta = SEntMan.System<MetaDataSystem>();
            meta.SetEntityPaused(uid, true);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            meta.SetEntityPaused(uid, false);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
            Assert.That(_rule.Outcome, Is.EqualTo(expected));
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Window, Is.Null);
            AssertNoRole();
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            EndRoundWithReport();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => AssertReportedOutcome(
            expected, won ? MalfAiRoute.Extraction : MalfAiRoute.Undecided));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PausedRuleReleasesControlOnDeathOrHeldRemoval(bool removeHeld)
    {
        await StartSabotage();
        await Server.WaitAssertion(() =>
        {
            var uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            var meta = SEntMan.System<MetaDataSystem>();
            meta.SetEntityPaused(uid, true);
            if (removeHeld)
                SEntMan.RemoveComponent<StationAiHeldComponent>(_brain);
            else
                SEntMan.System<MobStateSystem>().ChangeMobState(_brain, MobState.Dead);

            Assert.That(_rule.Brain, Is.Null);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(ActionCount(_brain), Is.Zero);
            meta.SetEntityPaused(uid, false);
        });
    }

    [Test]
    public async Task ReconnectingWhilePausedDoesNotRestoreControlUntilResume()
    {
        await StartSabotage();
        EntityUid uid = default;
        var cpu = 0;
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Accelerator));
            Assert.That(_role.Accelerator, Is.True);
            cpu = _role.Cpu;
            uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            SEntMan.System<MetaDataSystem>().SetEntityPaused(uid, true);
        });
        await CheckDisconnect(cpu, uid);
    }

    [Test]
    public async Task MissingOldMindContainerDoesNotLetCrewInheritTheAssignment()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            var body = SpawnAtCenter("MobHuman");
            SEntMan.RemoveComponent<MindContainerComponent>(_brain);
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.True);
            SEntMan.System<SharedMindSystem>().TransferTo(_mind, body);
            Assert.That(SComp<MindComponent>(_mind).OwnedEntity, Is.EqualTo(body));
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.False);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task VisitingCrewKeepsAssignmentOnlyIfTheBrainSurvives(bool deleteBrain)
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            var body = SpawnAtCenter("MobHuman");
            var minds = SEntMan.System<SharedMindSystem>();
            minds.Visit(_mind, body);
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(body));
            Assert.That(SComp<MindComponent>(_mind).OwnedEntity, Is.EqualTo(_brain));
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.True);
            Assert.That(ActionCount(_brain), Is.Zero);
            Assert.That(ActionCount(body), Is.Zero);
            if (!deleteBrain)
            {
                minds.UnVisit(_mind);
                Assert.That(ServerSession.AttachedEntity, Is.EqualTo(_brain));
                return;
            }

            SEntMan.DeleteEntity(_brain);
            Assert.That(SComp<MindComponent>(_mind).OwnedEntity, Is.EqualTo(body));
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.False);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            Assert.That(ActionCount(body), Is.Zero);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.EqualTo(!deleteBrain));
            if (deleteBrain)
                return;

            Assert.That(_rule.Brain, Is.EqualTo(_brain));
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind, out var role), Is.True);
            Assert.That(role!.Value.Owner, Is.EqualTo(_rule.Role));
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            AssertObjectiveProgress(0);
        });
    }

    [Test]
    public async Task WipedMindReleasesRule()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            SEntMan.System<SharedMindSystem>().WipeMind(_mind);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
            AssertNoRole();
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
        });
    }

    private async Task StartNetwork()
    {
        await StartStation();
        await Server.WaitAssertion(() =>
        {
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _rule = SComp<MalfAiRuleComponent>(gameRule!.Value.Owner);
            // Control scales capture; tune the base value so legacy tests keep 0.3s effective capture.
            _rule.CaptureDuration = 0.3f * 15f / 18f;
            _rule.IncomeInterval = 1;
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind, out var role), Is.True);
            _role = role!.Value.Comp2;
        });
    }

    [TestCase(MalfAiSpecialization.Stealth, 15, 9, 20, 4)]
    [TestCase(MalfAiSpecialization.Expansion, 12, 7, 15, 1)]
    public async Task SpecializationControlsTimingAndTelemetry(MalfAiSpecialization choice,
        int capture, int accelerated, int income, int threshold)
    {
        await StartNetwork();
        var targets = new List<EntityUid> { _apc };
        await Server.WaitAssertion(() =>
        {
            _rule.CaptureDuration = _rule.IncomeInterval = 15;
            OpenShop();
            var window = _rule.Window!;
            window.HandleMessage(new MalfAiSpecializeMessage((MalfAiSpecialization) 255));
            _role.Cpu = _rule.MonitorCost;
            window.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Capture();
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.None));
            Assert.That(_role.Monitor, Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(_rule.MonitorCost));
            Assert.That(_rule.Target, Is.Null);
            _role.Cpu = 0;
            window.HandleMessage(new MalfAiSpecializeMessage(choice));
            window.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
            var state = (MalfAiState) window.GetNewState();
            Assert.That(state.Specialization, Is.EqualTo(choice));
            Assert.That(state.IncomeInterval, Is.EqualTo(income));
            Assert.That(state.AcceleratedDuration, Is.EqualTo(accelerated));
            Capture();
            Assert.That(_rule.Remaining, Is.EqualTo(capture));
        });
        await RunSeconds(capture + income - 0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.Count, Is.EqualTo(1));
            Assert.That(_role.Cpu, Is.Zero);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(1));
            for (var x = 1; x <= 3; x++)
                targets.Add(SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(x, 0))));
            _rule.CaptureDuration = 0.1f;
        });
        await RunTicksSync(5);
        for (var i = 0; i < targets.Count; i++)
        {
            if (i > 0)
            {
                await Server.WaitAssertion(() => Capture(targets[i]));
                await RunSeconds(0.3f);
            }
            await Server.WaitAssertion(() =>
            {
                Assert.That(_rule.Links.Count, Is.EqualTo(i + 1));
                var ev = new PowerMonitoringDeviceLoadEvent(SComp<TransformComponent>(_apc).GridUid!.Value, _apc);
                SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
                Assert.That(ev.ExtraLoad, Is.EqualTo(i + 1 >= threshold ? 2500d : 0d));
            });
        }
    }

    [Test]
    public async Task UnlocksRequireLiveLinksEvenBeforeNextNetworkTick()
    {
        await StartNetwork();
        EntityUid second = default, third = default, door = default;
        await Server.WaitAssertion(() =>
        {
            _rule.Required = 3;
            _rule.IncomeInterval = 100;
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            third = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(3, 0)));
            door = SpawnAtCenter("Airlock");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(door, false);
            Specialize(MalfAiSpecialization.Control);
            OpenShop();
            Capture();
        });
        await RunSeconds(0.5f);
        var lockdown = new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc);
        var buy = new MalfAiPurchaseMessage(MalfAiModule.Accelerator);
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = _rule.AcceleratorCost + _rule.LockdownCost;
            _rule.Window!.HandleMessage(lockdown);
            Assert.That(_rule.Doors, Is.Empty);
            Capture(second);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.HandleMessage(buy);
            Assert.That(_role.Accelerator, Is.False);
            _rule.Window.HandleMessage(lockdown);
            Assert.That(_rule.Doors.ContainsKey(door), Is.True);
            Assert.That(_role.Cpu, Is.EqualTo(_rule.AcceleratorCost));
            Capture(third);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.Count, Is.EqualTo(3));
            var apcs = SEntMan.System<ApcSystem>();
            apcs.ApcToggleBreaker(third);
            _rule.Window!.HandleMessage(buy);
            Assert.That(_role.Accelerator, Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(_rule.AcceleratorCost));
            apcs.ApcToggleBreaker(third);
            _rule.Window.HandleMessage(buy);
            Assert.That(_role.Accelerator, Is.True);
            Assert.That(_role.Cpu, Is.Zero);
            apcs.ApcToggleBreaker(third);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() => Assert.That(_role.Accelerator, Is.True));
    }

    [Test]
    public async Task IncomeLimitAndActiveRoundRestart()
    {
        await StartStation();
        EntityUid second = default;
        await Server.WaitAssertion(() =>
        {
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _rule = SComp<MalfAiRuleComponent>(gameRule!.Value.Owner);
            _rule.CaptureDuration = 0.3f;
            _rule.IncomeInterval = 2;
            _rule.IncomeLimit = 1;
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind, out var role), Is.True);
            _role = role!.Value.Comp2;
            Specialize(MalfAiSpecialization.Control);
            Capture();
            Capture(second);
            Assert.That(_rule.Target, Is.EqualTo(_apc));
        });
        await RunSeconds(0.6f);
        await Server.WaitAssertion(() =>
        {
            Capture();
            Assert.That(_rule.Target, Is.Null, "Already linked.");
            Capture(second);
        });
        await RunSeconds(2.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(2));
            Assert.That(_role.Cpu, Is.EqualTo(1));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.Keys.Single(), Is.EqualTo(second));
            Assert.That(_role.Cpu, Is.EqualTo(1), "A standby APC cannot bank income.");
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Shop!.Value)!.Value, predicted: false), Is.True);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(2));
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(second), Is.False);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _rule = SComp<MalfAiRuleComponent>(gameRule!.Value.Owner);
            _rule.CaptureDuration = 0.3f;
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind, out var role), Is.True);
            _role = role!.Value.Comp2;
            Assert.That(_role.Cpu, Is.Zero);
            Specialize(MalfAiSpecialization.Control);
            Assert.That(_role.Cpu, Is.Zero, "Specialization selection must not grant CPU.");
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Shop!.Value)!.Value, predicted: false), Is.True);
            Capture(second);
        });
        await RunSeconds(0.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(1));
            Ticker.RestartRound();
            Ticker.PauseStart();
        });
        await RunTicksSync(15);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            Assert.That(SEntMan.EntityQuery<MalfAiRoleComponent>().Any(), Is.False);
        });
    }

    [Test]
    public async Task StationAiNetworkLifecycle()
    {
        await StartStation();
        await Server.WaitAssertion(() =>
        {
            var laws = SEntMan.System<SiliconLawSystem>();
            laws.SetLaws([new SiliconLaw { LawString = "Ordinary AI", Order = 1 }], _brain);
            Assert.That(Ticker.StartGameRule(Rule), Is.True);
            AssertNoRole();
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
            Assert.That(laws.GetLaws(_brain).Laws.Single().LawString, Is.EqualTo("Ordinary AI"));
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            Roles.MindAddJobRole(_mind, jobPrototype: "Passenger");
            Assert.That(Ticker.StartGameRule(Rule), Is.True);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            Roles.MindAddJobRole(_mind, jobPrototype: "StationAi");
        });
        await Pair.SetAntagPreference("MalfAi", false);
        await Server.WaitAssertion(() => Assert.That(Ticker.StartGameRule(Rule), Is.True));
        await RunTicksSync(3);
        await Server.WaitAssertion(AssertNoRole);
        await Pair.SetAntagPreference("MalfAi", true);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _ruleId = gameRule!.Value.Owner;
            _rule = SComp<MalfAiRuleComponent>(_ruleId);
            // Control scales capture durations; tune base values to preserve this harness's effective timings.
            _rule.CaptureDuration = 1f * 15f / 18f;
            _rule.AcceleratedDuration = 0.5f * 9f / 11f;
            _rule.IncomeInterval = 1;
            _rule.TransmissionDuration = 3;
            _rule.MonitorCost = 1;
            _rule.AcceleratorCost = 2;
            _rule.CpuCapacity = 4;
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Brain, Is.EqualTo(_brain));
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind, out var role), Is.True);
            _role = role!.Value.Comp2;
            Assert.That(_rule.Required, Is.EqualTo(1));
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(ActionCount(_borg), Is.Zero);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Has.Count.EqualTo(1));
            var foreign = new MalfAiShopEvent { Performer = _borg, Action = Actions.GetAction(_rule.Shop!.Value)!.Value };
            SEntMan.EventBus.RaiseLocalEvent(_brain, foreign);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Shop!.Value)!.Value, predicted: false), Is.True);
            Assert.That(_rule.Window, Is.Not.Null);
            _rule.Window!.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Assert.That(_role.Monitor, Is.False);
            var laws = SEntMan.System<SiliconLawSystem>();
            laws.SetLaws([new SiliconLaw { LawString = "Test upload", Order = 1 }], _brain);
            Assert.That(laws.GetLaws(_brain).Laws.Single().LawString, Is.EqualTo("Test upload"));
            var state = (MalfAiState) _rule.Window.GetNewState();
            Assert.That(state.Specialization, Is.EqualTo(MalfAiSpecialization.None));
            _rule.Window.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(((MalfAiState) _rule.Window.GetNewState()).Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(Ticker.StartGameRule(Rule), Is.True);
        });

        await CheckCaptureAndShop();
        await CheckRepair();
        await CheckTransfers();
        await CheckCorePower();
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.7f);
        await Server.WaitAssertion(StartFinale);
        await RunSeconds(3.2f);
        var balance = 0;
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.Links, Has.Count.EqualTo(1));
            Assert.That(DeceptionState().CrisisActive, Is.True);
            Assert.That(_role.Monitor, Is.True);
            Assert.That(_role.Accelerator, Is.True);
            Transmit();
            Assert.That(_rule.Finalizing, Is.False);
            balance = _role.Cpu;
            SEntMan.System<MobStateSystem>().ChangeMobState(_brain, MobState.Dead);
            Assert.That(_rule.Brain, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(ActionCount(_brain), Is.Zero);
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(balance));
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            Assert.That(SEntMan.EntityQuery<MalfAiRoleComponent>().Any(), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
            var laws = SEntMan.System<SiliconLawSystem>();
            Assert.That(laws.GetLaws(_brain).Laws.Single().LawString, Is.EqualTo("Test upload"));
            Ticker.RestartRound();
            Ticker.PauseStart();
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False));
    }

    [Test]
    public async Task WonTransmissionRejectsNewUpgradesCapturesAndSecondFinaleWhileCrisisActive()
    {
        var (apcs, _) = await StartExtractionNetwork();
        EntityUid spare = default;
        await Server.WaitAssertion(() =>
        {
            spare = SpawnInSector("APCBasic", 3);
            _rule.FragmentDuration = 1;
            _rule.TransmissionDuration = 1;
            _role.Cpu = 120;
        });
        await RunTicksSync(5);
        await CollectFragments(apcs);
        await Server.WaitAssertion(Transmit);
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(DeceptionState().CrisisActive, Is.True);
            Assert.That(_rule.Links.Keys, Is.EquivalentTo(apcs));
            Assert.That(_role.Monitor, Is.False);
            Assert.That(_role.Accelerator, Is.False);
            Assert.That(_role.Protocol, Is.False);
            var cpu = _role.Cpu;
            var spent = _rule.CpuSpent;
            var captures = _rule.Captures;
            var window = _rule.Window!;
            window.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            window.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Accelerator));
            window.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Protocol));
            Assert.That(_role.Monitor, Is.False);
            Assert.That(_role.Accelerator, Is.False);
            Assert.That(_role.Protocol, Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(cpu));
            Assert.That(_rule.CpuSpent, Is.EqualTo(spent));
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Capture!.Value)!.Value,
                new MalfAiCaptureEvent { Target = spare }, predicted: false), Is.False);
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Captures, Is.EqualTo(captures));
            Assert.That(_rule.Links.Keys, Is.EquivalentTo(apcs));
            Transmit();
            Assert.That(_rule.Finalizing, Is.False);
            AssertVictory(MalfAiRoute.Extraction);
        });
    }

    private async Task CheckCaptureAndShop()
    {
        var accessCount = 0;
        await Server.WaitAssertion(() =>
        {
            Assert.That(WireDetection(), Is.False);
            Assert.That(SComp<ApcComponent>(_apc).Net, Is.Not.Null);
            var cameras = SEntMan.System<SharedSurveillanceCameraSystem>();
            cameras.SetActive(_camera, false);
            Capture();
            Assert.That(_rule.Target, Is.Null, "The AI core alone cannot provide surveillance coverage.");
            cameras.SetActive(_camera, true);
            var wall = SEntMan.SpawnAttachedTo("WallSolid", _center.Offset(new Vector2(1, 0)));
            Capture();
            Assert.That(_rule.Target, Is.Null, "A machine behind an opaque wall is not visible to the camera.");
            SEntMan.DeleteEntity(wall);
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            Capture();
            Assert.That(_rule.Target, Is.Null);
            Capture();
            SEntMan.System<SharedPowerReceiverSystem>().SetPowerDisabled(_camera, true);
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            SEntMan.System<SharedPowerReceiverSystem>().SetPowerDisabled(_camera, false);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            SEntMan.System<AccessReaderSystem>().SetDenyTags((_apc, SComp<AccessReaderComponent>(_apc)), ["Engineering"]);
        });
        await RunSeconds(1.2f);
        NetEntity capture = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Links, Is.Empty, "Access was revoked before the timer expired.");
            SEntMan.System<AccessReaderSystem>().ClearDenyTags((_apc, SComp<AccessReaderComponent>(_apc)));
            capture = SEntMan.GetNetEntity(_rule.Capture!.Value);
        });
        await Client.WaitAssertion(() =>
        {
            var action = CEntMan.GetEntity(capture);
            var user = CEntMan.GetComponent<ActionComponent>(action).AttachedEntity!.Value;
            Assert.That(CEntMan.System<SharedActionsSystem>().ValidateEntityTarget(user, CEntMan.GetEntity(_netApc),
                (action, CComp<EntityTargetActionComponent>(action))), Is.True);
            CEntMan.RaisePredictiveEvent(new RequestPerformActionEvent(capture, _netApc));
        });
        await RunTicksSync(8);
        await Server.WaitAssertion(() => Assert.That(_rule.Target, Is.EqualTo(_apc)));
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.True);
            Assert.That(_role.Cpu, Is.Zero);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.1f);
        await Client.WaitAssertion(() => AssertDisplay(false));
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Held, Is.Zero);
            Assert.That(_role.Cpu, Is.Zero);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            accessCount = SComp<AccessReaderComponent>(_apc).AccessLog.Count;
            Capture();
        });
        await RunSeconds(1.3f);
        // Exercise the initial progression, not a second capture after a completed objective.
        await RunSeconds(4.2f);
        await Client.WaitAssertion(() =>
        {
            AssertDisplay(true);
            var window = Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();
            Assert.That(window.FindControl<Button>("Monitor").Disabled, Is.False);
            Assert.That(window.FindControl<Button>("ToggleLink").Visible, Is.True);
            Assert.That(window.FindControl<RichTextLabel>("Balance").Text, Does.Contain("4 / 4"));
            var culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            try
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, "en-US");
                Assert.That(window.Title, Is.EqualTo("Private diagnostics"));
                Client.CfgMan.SetCVar(CVars.LocCultureName, "ru-RU");
                Assert.That(window.Title, Is.EqualTo("Закрытая диагностика"));
                Assert.That(window.FindControl<RichTextLabel>("Balance").Text, Does.Contain("ЛКП"));
                var loc = Client.ResolveDependency<ILocalizationManager>();
                foreach (var id in new[] { "ActionMalfAiShop", "ActionMalfAiCapture", "MalfAiHoldObjective", "MindRoleMalfAi" })
                {
                    Assert.That(loc.GetEntityData(id).Name, Does.Match("[А-Яа-я]"), id);
                    if (id != "MindRoleMalfAi")
                        Assert.That(loc.GetEntityData(id).Desc, Does.Match("[А-Яа-я]"), id);
                }
            }
            finally
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
            }
        });
        EntityUid engineer = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<AccessReaderComponent>(_apc).AccessLog.Count, Is.LessThanOrEqualTo(accessCount + 2));
            Assert.That(_role.Cpu, Is.EqualTo(4));
            Assert.That(_role.Completed, Is.False);
            _rule.Window!.HandleMessage(new MalfAiTransmitMessage(DeceptionState().GetFinaleTargets()));
            Assert.That(_rule.Finalizing, Is.False);
            var mind = SComp<MindComponent>(_mind);
            Assert.That(SEntMan.System<SharedObjectivesSystem>().GetProgress(mind.Objectives.Single(), (_mind, mind)), Is.EqualTo(0));
            var summary = new ObjectivesTextGetInfoEvent([], string.Empty);
            SEntMan.EventBus.RaiseLocalEvent(_ruleId, ref summary);
            Assert.That(summary.Minds.Single().Item1, Is.EqualTo(_mind));
            Assert.That(summary.AgentName, Is.EqualTo(Loc.GetString("malf-ai-name")));
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            var stale = _rule.Window!;
            stale.Close();
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Shop!.Value)!.Value, predicted: false), Is.True);
            stale.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Assert.That(_role.Monitor, Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(4));
            var shop = _rule.Window!;
            shop.HandleMessage(new MalfAiPurchaseMessage((MalfAiModule) 99));
            shop.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            shop.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Assert.That(_role.Cpu, Is.EqualTo(3));
            Assert.That(_role.Monitor, Is.True);
            Assert.That(WireDetection(), Is.True);
            shop.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Accelerator));
            Assert.That(_role.Cpu, Is.EqualTo(1));
            engineer = SpawnAtCenter("MobHuman");
            var wire = SEntMan.System<WiresSystem>().TryGetWires<AiInteractWireAction>(_apc).Single();
            Assert.That(wire.Action!.Cut(engineer, wire), Is.True);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Is.Empty);
            Capture();
            Assert.That(_rule.Target, Is.Null);
            var wire = SEntMan.System<WiresSystem>().TryGetWires<AiInteractWireAction>(_apc).Single();
            Assert.That(wire.Action!.Mend(engineer, wire), Is.True);
            Capture();
            Assert.That(_rule.Remaining, Is.EqualTo(0.5f).Within(0.001f));
        });
        await RunSeconds(0.7f);
    }

    private void BeginRepair()
    {
        Assert.That(_rule.Links, Has.Count.EqualTo(1));
        var user = SpawnAtCenter("MobHuman");
        var tool = SpawnAtCenter("Multitool");
        Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, tool), Is.True);
        var verbs = SEntMan.System<SharedVerbSystem>();
        var label = Loc.GetString("malf-ai-repair");
        Assert.That(verbs.GetLocalVerbs(_apc, user, typeof(AlternativeVerb)).Any(v => v.Text == label), Is.False);
        Assert.That(SEntMan.System<SharedWiresSystem>().TogglePanel(_apc, SComp<WiresPanelComponent>(_apc), true), Is.True);
        var verb = verbs.GetLocalVerbs(_apc, user, typeof(AlternativeVerb)).Single(v => v.Text == label);
        verbs.ExecuteVerb(verb, user, _apc);
    }

    private async Task CheckRepair()
    {
        await Server.WaitAssertion(BeginRepair);
        await RunSeconds(5);
        await Client.WaitAssertion(() => AssertDisplay(false));
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(SComp<ApcComponent>(_apc).MainBreakerEnabled, Is.True);
            Assert.That(SComp<PowerNetworkBatteryComponent>(_apc).NetworkBattery.CurrentStorage, Is.Positive);
            Assert.That(_role.Completed, Is.False);
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(_role.Accelerator, Is.True, "The accelerator stays after links fall below its unlock.");
            _rule.CpuCapacity = 12;
            Capture();
            Assert.That(_rule.Target, Is.Null, "A repair must protect this APC against immediate recapture.");
        });
        await RunSeconds(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(4));
            Assert.That(_rule.ProtectedUntil, Is.Empty, "Expired repair protection must clear without another capture.");
            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
        });
        await RunSeconds(0.7f);
    }

    private async Task CheckTransfers()
    {
        EntityUid card = default;
        var cpu = 0;
        await Server.WaitAssertion(() =>
        {
            cpu = _role.Cpu;
            var shop = _rule.Window!;
            Assert.That(_rule.Links, Has.Count.EqualTo(1));
            card = SpawnAtCenter("Intellicard");
            Remove(_brain);
            Insert(card);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(ActionCount(_brain), Is.Zero);
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(_role.Accelerator, Is.True);
            shop.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Accelerator));
        });
        await RunSeconds(1.2f);
        await Client.WaitAssertion(() =>
            Assert.That(Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>(), Is.Empty));
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(cpu));
            Remove(_brain);
            Insert(_core);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(_rule.Links, Has.Count.EqualTo(1));
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(_role.Accelerator, Is.True);
            // Install a fresh shell on the same station, before physics can move it off the test tile.
            _borg = SpawnAtCenter("BorgChassisGeneric");
            var tracker = SEntMan.AddComponent<StationTrackerComponent>(_borg);
            SEntMan.System<ServerStationSystem>().SetStation((_borg, tracker), _rule.Station);
            SEntMan.System<LockSystem>().Unlock(_borg, null);
            Assert.That(SEntMan.System<SharedWiresSystem>().TogglePanel(_borg, SComp<WiresPanelComponent>(_borg), true), Is.True);
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(_borg, "cell_slot", SpawnAtCenter("PowerCellHigh"), user: null), Is.True);
            var board = SpawnAtCenter("AiRemoteBrain");
            var install = new BorgChassisInteractAfterEvent(_borg, SpawnAtCenter("MobHuman"));
            SEntMan.EventBus.RaiseLocalEvent(board, ref install);
            Assert.That(install.Handled, Is.True);
            Assert.That(SComp<StationAiCoreComponent>(_core).Remote, Is.True);
            Assert.That(SEntMan.System<MobStateSystem>().IsIncapacitated(_borg), Is.False);
            Assert.That(SEntMan.System<BorisSystem>().TryControl(_brain, _borg), Is.True);
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(ActionCount(_borg), Is.Zero);
            Assert.That(ActionCount(_brain), Is.Zero);
            Assert.That(_role.Cpu, Is.EqualTo(cpu));
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(_role.Accelerator, Is.True);
            Remove(board);
            Assert.That(ServerSession.AttachedEntity, Is.EqualTo(_brain));
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Cpu, Is.EqualTo(cpu));
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Shop!.Value)!.Value, predicted: false), Is.True);
            Assert.That(_rule.Window, Is.Not.Null);
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Expansion));
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control), "A returned AI cannot choose again.");
            Capture();
        });
        await RunSeconds(0.7f);
        await CheckDisconnect(cpu);
    }

    private async Task CheckDisconnect(int cpu, EntityUid? pausedRule = null)
    {
        var name = ServerSession!.Name;
        var net = Client.ResolveDependency<IClientNetManager>();
        await Client.WaitPost(() => net.ClientDisconnect("Malf AI network test"));
        await RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.PlayerMan.PlayerCount, Is.Zero);
            Assert.That(_rule.Brain, Is.Null);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_role.Cpu, Is.EqualTo(cpu));
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(_role.Accelerator, Is.True);
            Assert.That(ActionCount(_brain), Is.Zero);
        });
        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => net.ClientConnect(null!, 0, name));
        await RunTicksSync(20);
        await RunUntilSynced();
        if (pausedRule is { } uid)
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(_brain));
                Assert.That(ActionCount(_brain), Is.Zero);
                Assert.That(_rule.Window, Is.Null);
                SEntMan.System<MetaDataSystem>().SetEntityPaused(uid, false);
            });
            await RunTicksSync(3);
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            Assert.That(_role.Accelerator, Is.True);
        });
    }

    private async Task CheckCorePower()
    {
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.7f);
        var balance = 0;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(1));
            balance = _role.Cpu;
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(_core, true);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<Content.Shared.Power.Components.ApcPowerReceiverBatteryComponent>(_core).Enabled, Is.True);
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(_brain), Is.True);
            Assert.That(_role.Cpu, Is.EqualTo(balance));
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(ActionCount(_brain), Is.Zero);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(_core, false);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(ActionCount(_brain), Is.EqualTo(2)));
    }

    private void OpenShop()
    {
        if (_rule.Window == null)
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Shop!.Value)!.Value, predicted: false), Is.True);
    }

    private void Specialize(MalfAiSpecialization specialization)
    {
        OpenShop();
        var window = _rule.Window!;
        window.HandleMessage(new MalfAiSpecializeMessage(specialization));
        Assert.That(_role.Specialization, Is.EqualTo(specialization));
        window.Close();
    }

    // Tests of timers, races, repairs and recovery supply already prepared fragments.
    // MalfAiExtractionTest exercises the actual collection UI, vision and district validation.
    private void PrepareFinaleFragments()
    {
        _rule.RequiredFragmentCount = Math.Min(3, _rule.Required);
        _rule.PhysicalFragmentSources = true;
        _rule.Fragments.Clear();
        var system = SEntMan.System<MalfAiRuleSystem>();
        foreach (var source in _rule.FinaleLinks.Take(_rule.RequiredFragmentCount))
        {
            var area = system.GetFragmentSourceArea(_rule, source);
            Assert.That(area, Is.Not.Null);
            _rule.Fragments[source] = area!.Value.Id;
        }
    }

    private void StartFinale()
    {
        OpenShop();
        PrepareFinaleFragments();
        Transmit();
        Assert.That(_rule.Finalizing, Is.True);
    }

    private bool WireDetection()
    {
        var ev = new StationAiSystem.StationAiWireDetectionEvent();
        SEntMan.EventBus.RaiseLocalEvent(_brain, ref ev);
        return ev.Enabled;
    }

    private void AssertDisplay(bool linked, NetEntity? target = null, bool masked = false)
    {
        var apc = CEntMan.GetEntity(target ?? _netApc);
        var visible = linked && !masked;
        Assert.That(CEntMan.HasComponent<MalfAiLinkedComponent>(apc), Is.False);
        Assert.That(CEntMan.HasComponent<MalfAiMaskedComponent>(apc), Is.False);
        Assert.That(CEntMan.HasComponent<MalfAiDisplayComponent>(apc), Is.EqualTo(visible));
        var sprites = CEntMan.System<SpriteSystem>();
        Assert.That(sprites.TryGetLayer((apc, CComp<SpriteComponent>(apc)),
            "malf-ai-link", out var layer, false), Is.EqualTo(visible));
        if (visible)
        {
            Assert.That(layer!.Offset.Y, Is.Positive);
            Assert.That(layer.ShaderPrototype, Is.EqualTo(SpriteSystem.UnshadedId));
            Assert.That(layer.Visible, Is.True);
        }
    }

    private EntityUid SpawnAtCenter(string proto) => SEntMan.SpawnAttachedTo(proto, _center);

    private void Insert(EntityUid holder) =>
        Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(holder, StationAiCoreComponent.Container, _brain, user: null), Is.True);

    private void Remove(EntityUid item)
    {
        var containers = SEntMan.System<SharedContainerSystem>();
        Assert.That(containers.TryGetContainingContainer(item, out var slot), Is.True);
        Assert.That(containers.Remove(item, slot!), Is.True);
    }

    private void Capture() => Capture(_apc);

    private void Capture(EntityUid target) =>
        Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Capture!.Value)!.Value,
            new MalfAiCaptureEvent { Target = target }, predicted: false), Is.True);

    private int ActionCount(EntityUid user) =>
        Actions.GetActions(user).Count(action => SComp<MetaDataComponent>(action).EntityPrototype?.ID
            is "ActionMalfAiShop" or "ActionMalfAiCapture");

    private void AssertNoRole()
    {
        Assert.That(WireDetection(), Is.False);
        Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.False);
        Assert.That(ActionCount(_brain), Is.Zero);
        Assert.That(ActionCount(_borg), Is.Zero);
    }
}
