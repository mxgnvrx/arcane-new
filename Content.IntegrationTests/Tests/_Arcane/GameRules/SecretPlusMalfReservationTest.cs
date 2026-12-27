#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.GameRules.SecretPlus;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Goobstation.Common.CCVar;
using Content.Server._Arcane.GameTicking;
using Content.Server.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Server.Station.Systems;
using Content.Shared.Antag.Components;
using Content.Shared.Antag.Selectors;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Preferences;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Station.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Arcane.GameRules;

[Category("GameRuleTests")]
public sealed class SecretPlusMalfReservationTest : GameTest
{
    private static readonly EntProtoId SingleSlotScheduler = "SecretPlusReservationSingleScheduler";
    private static readonly EntProtoId MultiSlotScheduler = "SecretPlusReservationMultiScheduler";
    private static readonly EntProtoId PairScheduler = "SecretPlusReservationPairScheduler";
    private static readonly EntProtoId ReservationTraitor = "SecretPlusReservationTraitor";
    private static readonly EntProtoId ReservationSecondary = "SecretPlusReservationSecondary";
    private static readonly EntProtoId IndependentAntag = "SecretPlusReservationIndependentAntag";

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private ServerGameTicker Ticker => SEntMan.System<ServerGameTicker>();
    private IConfigurationManager Config => Server.ResolveDependency<IConfigurationManager>();

    [TestPrototypes]
    private const string Prototypes = """
        - type: gameMap
          id: SecretPlusMalfReservationMap
          mapName: SecretPlusMalfReservationMap
          mapPath: /Maps/Test/empty.yml
          minPlayers: 0
          stations:
            Empty:
              stationProto: StandardNanotrasenStation
              components:
              - type: StationNameSetup
                mapNameTemplate: "SecretPlus reservation test"
              - type: StationTraits
                rolls: 0
                groups: {}
              - type: StationJobs
                availableJobs:
                  Passenger: [-1, -1]

        - type: entity
          parent: Traitor
          id: SecretPlusReservationTraitor
          components:
          - type: GameRule
            minPlayers: 2

        - type: entity
          parent: BaseGameRule
          id: SecretPlusReservationSecondary
          components:
          - type: GameRule
            minPlayers: 0

        - type: entity
          parent: SecretPlusReservationSecondary
          id: SecretPlusReservationIndependentAntag
          components:
          - type: AntagSelection
            selectionTime: Never
            antags: []

        - type: weightedRandom
          id: SecretPlusReservationPrimary
          weights:
            SecretPlusReservationTraitor: 1

        - type: weightedRandom
          id: SecretPlusReservationAdditionalSingle
          weights:
            SecretPlusReservationTraitor: 1

        - type: weightedRandom
          id: SecretPlusReservationAdditionalPair
          weights:
            SecretPlusReservationSecondary: 1

        - type: secretPlusChaos
          id: SecretPlusReservationChaos
          ruleScores:
            SecretPlusReservationSecondary: 150
          antagScores:
            SecretPlusReservationTraitor:
              Traitor: 150

        - type: entity
          parent: SecretPlusLow
          id: SecretPlusReservationSingleScheduler
          components:
          - type: SecretPlus
            primaryAntagsWeightTable: SecretPlusReservationPrimary
            roundStartAntagsWeightTable: SecretPlusReservationAdditionalSingle
            chaosProfile: SecretPlusReservationChaos
            minStartingChaos: 75
            maxStartingChaos: 75

        - type: entity
          parent: SecretPlusLow
          id: SecretPlusReservationMultiScheduler
          components:
          - type: SecretPlus
            primaryAntagsWeightTable: SecretPlusReservationPrimary
            roundStartAntagsWeightTable: SecretPlusReservationAdditionalSingle
            chaosProfile: SecretPlusReservationChaos
            minStartingChaos: 14
            maxStartingChaos: 14

        - type: entity
          parent: SecretPlusLow
          id: SecretPlusReservationPairScheduler
          components:
          - type: SecretPlus
            primaryAntagsWeightTable: SecretPlusReservationPrimary
            roundStartAntagsWeightTable: SecretPlusReservationAdditionalPair
            chaosProfile: SecretPlusReservationChaos
            minStartingChaos: 150
            maxStartingChaos: 150
        """;

    private async Task PrepareLobby(bool malfEnabled, bool secretEnabled)
    {
        await Server.WaitPost(() =>
        {
            Config.SetCVar(CCVars.GameLobbyEnabled, true);
            Config.SetCVar(CCVars.GameMap, "SecretPlusMalfReservationMap");
            Config.SetCVar(CCVars.GameRoleTimers, false);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, malfEnabled);
            Config.SetCVar(ArcaneCVars.MalfAiSecretPlusEnabled, secretEnabled);
            Ticker.RestartRound();
            Ticker.PauseStart();
            Ticker.SetGamePreset("sandbox");
        });
    }

    private void SetupStationAi()
    {
        var stations = SEntMan.System<ServerStationSystem>();
        var jobs = SEntMan.System<ServerStationJobsSystem>();
        var station = stations.GetStations().Single(s =>
            SEntMan.HasComponent<StationJobsComponent>(s) &&
            jobs.TryGetJobSlot(s, "Passenger", out var slots) && slots != 0);
        Assert.That(jobs.TrySetJobSlot(station, "StationAi", 1, createSlot: true), Is.True);
        var grid = stations.GetStationMainGrid(station)!.Value;
        var maps = SEntMan.System<SharedMapSystem>();
        var tile = maps.GetTileRef(grid.Owner, grid.Comp, new Vector2i(-1, -1)).Tile;
        for (var x = 0; x <= 2; x++)
            maps.SetTile(grid, new Vector2i(x, -1), tile);

        var center = new EntityCoordinates(grid.Owner, new Vector2(0.5f, -0.5f));
        var core = SEntMan.SpawnAttachedTo("PlayerStationAi", center);
        SEntMan.SpawnAttachedTo("APCBasic", center);
        var camera = SEntMan.SpawnAttachedTo("SurveillanceCameraEngineering", center.Offset(new Vector2(1, 0)));
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        power.SetNeedsPower(core, false);
        power.SetNeedsPower(camera, false);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SingleTraitorSlotReplacesOnlyWithMalfVolunteer(bool volunteer)
    {
        await PrepareLobby(malfEnabled: true, secretEnabled: true);
        var passenger = (await Server.AddDummySessions(1)).Single();
        await RunTicksSync(5);

        EntityUid primary = default;
        await Server.WaitAssertion(() =>
        {
            var prefs = Server.ResolveDependency<IServerPreferencesManager>();
            var human = HumanoidCharacterProfile.DefaultWithSpecies().WithJobPriorities([]);
            prefs.SetProfile(ServerSession!.UserId, 0, human.WithAntagPreference("MalfAi", volunteer)
                .WithAntagPreference("Traitor", false).WithJobPriority("StationAi", JobPriority.High)).Wait();
            prefs.SetProfile(passenger.UserId, 0, human.WithAntagPreference("Traitor", true)
                .WithAntagPreference("MalfAi", false).WithJobPriority("Passenger", JobPriority.High)).Wait();
            Ticker.ToggleReadyAll(true);

            var scheduler = Ticker.AddGameRule(SingleSlotScheduler);
            Assert.That(scheduler, Is.Not.Null);
            primary = Ticker.GetAddedGameRules(ReservationTraitor).Single();

            var schedulerComp = SComp<SecretPlusComponent>(scheduler!.Value.Owner);
            Assert.That(schedulerComp.ChaosScore, Is.EqualTo(0f).Within(0.01f));
            Assert.That(schedulerComp.ReservedPrimary, Is.EqualTo(primary));
            Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).MinimumPlayers, Is.EqualTo(2));
            var slots = SComp<AntagSelectionComponent>(primary).Antags;
            Assert.That(slots, Has.Length.EqualTo(1));
            Assert.That(slots[0], Is.TypeOf<FixedAntagCount>());
            Assert.That(((FixedAntagCount) slots[0]).Count, Is.EqualTo(1));

            var probe = SEntMan.System<RoundstartReservationSelectionProbe>();
            var probeSeen = false;
            probe.OnSelecting = _ =>
            {
                probeSeen = true;
                Assert.That(Ticker.IsGameRuleActive(primary), Is.False);
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
                SetupStationAi();
            };
            try
            {
                Ticker.StartRound(force: true);
                Assert.That(probeSeen, Is.True);
                Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
                Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.True);
                Assert.That(Ticker.IsGameRuleActive(primary), Is.False);
                Assert.That(SComp<AntagSelectionComponent>(primary).PreSelectedSessions["Traitor"], Does.Contain(passenger));
            }
            finally
            {
                probe.OnSelecting = null;
            }
        });

        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.Not.Null);
            Assert.That(SEntMan.HasComponent<StationAiHeldComponent>(ServerSession.AttachedEntity!.Value), Is.True);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.EqualTo(volunteer));
            if (volunteer)
            {
                var malf = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single();
                Assert.That(malf.Comp.User, Is.EqualTo(ServerSession.UserId));
                Assert.That(Ticker.GetAddedGameRules(ReservationTraitor), Is.Empty);
            }
            else
            {
                Assert.That(Ticker.GetActiveGameRules(ReservationTraitor).Single(), Is.EqualTo(primary));
                Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).PendingRoundstart, Is.False);
                Assert.That(SComp<AntagSelectionComponent>(primary).AssignedMinds["Traitor"], Has.Count.EqualTo(1));
            }
        });
    }

    [Test]
    public async Task MultipleTraitorSlotsKeepStandardAssignmentPaymentAndConstraints()
    {
        await PrepareLobby(malfEnabled: true, secretEnabled: true);
        var passengers = await Server.AddDummySessions(2);
        await RunTicksSync(5);

        EntityUid primary = default;
        await Server.WaitAssertion(() =>
        {
            var prefs = Server.ResolveDependency<IServerPreferencesManager>();
            var human = HumanoidCharacterProfile.DefaultWithSpecies().WithJobPriorities([]);
            prefs.SetProfile(ServerSession!.UserId, 0, human.WithAntagPreference("MalfAi", true)
                .WithAntagPreference("Traitor", false).WithJobPriority("StationAi", JobPriority.High)).Wait();
            foreach (var passenger in passengers)
            {
                prefs.SetProfile(passenger.UserId, 0, human.WithAntagPreference("Traitor", true)
                    .WithAntagPreference("MalfAi", false).WithJobPriority("Passenger", JobPriority.High)).Wait();
            }

            Ticker.ToggleReadyAll(true);
            // 3 connected players + 17 bias = 20 effective players -> 2 real LinearAntagCount traitor slots.
            Config.SetCVar(GoobCVars.StationEventPlayerBias, 17);

            var scheduler = Ticker.AddGameRule(MultiSlotScheduler);
            Assert.That(scheduler, Is.Not.Null);
            primary = Ticker.GetAddedGameRules(ReservationTraitor).Single();

            var schedulerComp = SComp<SecretPlusComponent>(scheduler!.Value.Owner);
            // Starting chaos is -14 * 20 = -280; two traitor slots pay 2 * 150 = 300 -> +20.
            Assert.That(schedulerComp.ChaosScore, Is.EqualTo(20f).Within(0.01f));
            Assert.That(schedulerComp.ReservedPrimary, Is.Null);
            Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).MinimumPlayers, Is.EqualTo(2));
            var slots = SComp<AntagSelectionComponent>(primary).Antags;
            Assert.That(slots, Has.Length.EqualTo(1));
            Assert.That(slots[0], Is.TypeOf<FixedAntagCount>());
            Assert.That(((FixedAntagCount) slots[0]).Count, Is.EqualTo(2));

            var probe = SEntMan.System<RoundstartReservationSelectionProbe>();
            var probeSeen = false;
            probe.OnSelecting = _ =>
            {
                probeSeen = true;
                Assert.That(Ticker.IsGameRuleActive(primary), Is.True);
                Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).MinimumPlayers, Is.EqualTo(2));
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
                SetupStationAi();
            };
            try
            {
                Ticker.StartRound(force: true);
                Assert.That(probeSeen, Is.True);
                Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
                Assert.That(Ticker.IsGameRuleActive(primary), Is.True);
            }
            finally
            {
                probe.OnSelecting = null;
            }
        });

        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.Not.Null);
            Assert.That(SEntMan.HasComponent<StationAiHeldComponent>(ServerSession.AttachedEntity!.Value), Is.True);
            Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            Assert.That(Ticker.GetActiveGameRules(ReservationTraitor).Single(), Is.EqualTo(primary));
            Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).PendingRoundstart, Is.False);
            Assert.That(SComp<AntagSelectionComponent>(primary).AssignedMinds["Traitor"], Has.Count.EqualTo(2));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SingleTraitorSlotWithSecondRuleKeepsBothRulesUnreserved(bool independentAntag)
    {
        await PrepareLobby(malfEnabled: true, secretEnabled: true);
        var passenger = (await Server.AddDummySessions(1)).Single();
        await RunTicksSync(5);

        EntityUid primary = default;
        EntityUid secondary = default;
        await Server.WaitAssertion(() =>
        {
            var prefs = Server.ResolveDependency<IServerPreferencesManager>();
            var human = HumanoidCharacterProfile.DefaultWithSpecies().WithJobPriorities([]);
            prefs.SetProfile(ServerSession!.UserId, 0, human.WithAntagPreference("MalfAi", true)
                .WithAntagPreference("Traitor", false).WithJobPriority("StationAi", JobPriority.High)).Wait();
            prefs.SetProfile(passenger.UserId, 0, human.WithAntagPreference("Traitor", true)
                .WithAntagPreference("MalfAi", false).WithJobPriority("Passenger", JobPriority.High)).Wait();
            Ticker.ToggleReadyAll(true);

            var scheduler = Ticker.AddGameRule(independentAntag ? SingleSlotScheduler : PairScheduler);
            Assert.That(scheduler, Is.Not.Null);
            primary = Ticker.GetAddedGameRules(ReservationTraitor).Single();
            var schedulerComp = SComp<SecretPlusComponent>(scheduler!.Value.Owner);
            if (independentAntag)
            {
                secondary = Ticker.AddGameRule(IndependentAntag)!.Value.Owner;
                Assert.That(Ticker.StartGameRule(secondary), Is.True);
                Assert.That(schedulerComp.PreparedRules, Is.EqualTo(new[] { primary }));
                Assert.That(schedulerComp.ReservedPrimary, Is.EqualTo(primary));
                Assert.That(Ticker.GetAddedGameRules<AntagSelectionComponent>().Any(e => e.Owner == secondary), Is.True);
            }
            else
                secondary = Ticker.GetAddedGameRules(ReservationSecondary).Single();

            Assert.That(schedulerComp.ChaosScore, Is.EqualTo(0f).Within(0.01f));
            var slots = SComp<AntagSelectionComponent>(primary).Antags;
            Assert.That(slots, Has.Length.EqualTo(1));
            Assert.That(slots[0], Is.TypeOf<FixedAntagCount>());
            Assert.That(((FixedAntagCount) slots[0]).Count, Is.EqualTo(1));

            var probe = SEntMan.System<RoundstartReservationSelectionProbe>();
            var probeSeen = false;
            probe.OnSelecting = _ =>
            {
                probeSeen = true;
                Assert.That(Ticker.IsGameRuleActive(primary), Is.True);
                Assert.That(Ticker.IsGameRuleActive(secondary), Is.True);
                Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).MinimumPlayers, Is.EqualTo(2));
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
                SetupStationAi();
            };
            try
            {
                Ticker.StartRound(force: true);
                Assert.That(probeSeen, Is.True);
                Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            }
            finally
            {
                probe.OnSelecting = null;
            }
        });

        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.Not.Null);
            Assert.That(SEntMan.HasComponent<StationAiHeldComponent>(ServerSession.AttachedEntity!.Value), Is.True);
            Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            Assert.That(Ticker.GetActiveGameRules(ReservationTraitor).Single(), Is.EqualTo(primary));
            Assert.That(Ticker.GetActiveGameRules(independentAntag ? IndependentAntag : ReservationSecondary).Single(),
                Is.EqualTo(secondary));
            Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).PendingRoundstart, Is.False);
            Assert.That(SComp<AntagSelectionComponent>(primary).AssignedMinds["Traitor"], Has.Count.EqualTo(1));
        });
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task DisabledFlagsKeepSingleTraitorSlotUnreservedWithWillingStationAi(bool malfEnabled, bool secretEnabled)
    {
        await PrepareLobby(malfEnabled, secretEnabled);
        var passenger = (await Server.AddDummySessions(1)).Single();
        await RunTicksSync(5);

        EntityUid primary = default;
        await Server.WaitAssertion(() =>
        {
            var prefs = Server.ResolveDependency<IServerPreferencesManager>();
            var human = HumanoidCharacterProfile.DefaultWithSpecies().WithJobPriorities([]);
            prefs.SetProfile(ServerSession!.UserId, 0, human.WithAntagPreference("MalfAi", true)
                .WithAntagPreference("Traitor", false).WithJobPriority("StationAi", JobPriority.High)).Wait();
            prefs.SetProfile(passenger.UserId, 0, human.WithAntagPreference("Traitor", true)
                .WithAntagPreference("MalfAi", false).WithJobPriority("Passenger", JobPriority.High)).Wait();
            Ticker.ToggleReadyAll(true);

            var scheduler = Ticker.AddGameRule(SingleSlotScheduler);
            Assert.That(scheduler, Is.Not.Null);
            primary = Ticker.GetAddedGameRules(ReservationTraitor).Single();

            var schedulerComp = SComp<SecretPlusComponent>(scheduler!.Value.Owner);
            Assert.That(schedulerComp.ChaosScore, Is.EqualTo(0f).Within(0.01f));
            Assert.That(schedulerComp.ReservedPrimary, Is.Null);
            Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).MinimumPlayers, Is.EqualTo(2));

            var probe = SEntMan.System<RoundstartReservationSelectionProbe>();
            var probeSeen = false;
            probe.OnSelecting = _ =>
            {
                probeSeen = true;
                Assert.That(Ticker.IsGameRuleActive(primary), Is.True);
                Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).MinimumPlayers, Is.EqualTo(2));
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
                SetupStationAi();
            };
            try
            {
                Ticker.StartRound(force: true);
                Assert.That(probeSeen, Is.True);
                Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            }
            finally
            {
                probe.OnSelecting = null;
            }
        });

        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.Not.Null);
            Assert.That(SEntMan.HasComponent<StationAiHeldComponent>(ServerSession.AttachedEntity!.Value), Is.True);
            Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            Assert.That(Ticker.GetActiveGameRules(ReservationTraitor).Single(), Is.EqualTo(primary));
            Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).PendingRoundstart, Is.False);
            Assert.That(SComp<AntagSelectionComponent>(primary).AssignedMinds["Traitor"], Has.Count.EqualTo(1));
        });
    }
}
