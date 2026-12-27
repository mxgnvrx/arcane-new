#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Server._Arcane.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Server.Station.Systems;
using Content.Shared.Antag.Components;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Preferences;
using Content.Shared.Station.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private static readonly EntProtoId SecretScheduler = "MalfTestSecretPlus";
    private static readonly EntProtoId SecretPrimary = "MalfTestTraitor";

    // Keep the real Traitor selectors and assignment path, with a one-player test population.
    [TestPrototypes]
    private const string SecretPlusPrototypes = """
        - type: entity
          parent: Traitor
          id: MalfTestTraitor
          components:
          - type: GameRule
            minPlayers: 0

        - type: weightedRandom
          id: MalfTestPrimary
          weights:
            MalfTestTraitor: 1

        - type: secretPlusChaos
          id: MalfTestChaos
          ruleScores:
            MalfTestTraitor: 100

        - type: entity
          parent: SecretPlusLow
          id: MalfTestSecretPlus
          components:
          - type: SecretPlus
            primaryAntagsWeightTable: MalfTestPrimary
            chaosProfile: MalfTestChaos
            minStartingChaos: 80
            maxStartingChaos: 90
        """;

    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task SecretPlusKeepsPrimaryWithoutStationAi(bool enabled, bool secret)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(Config.GetCVar(ArcaneCVars.MalfAiSecretPlusEnabled), Is.False);
            Config.SetCVar(CCVars.GameLobbyEnabled, true);
            Config.SetCVar(CCVars.GameMap, "MalfAiTestMap");
            Config.SetCVar(CCVars.GameRoleTimers, false);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, enabled);
            Config.SetCVar(ArcaneCVars.MalfAiSecretPlusEnabled, secret);
            Ticker.RestartRound();
            Ticker.PauseStart();
            Ticker.SetGamePreset("sandbox");
            var player = ServerSession!;
            var profile = HumanoidCharacterProfile.DefaultWithSpecies()
                .WithAntagPreference("Traitor", true)
                .WithJobPriority("Passenger", JobPriority.High);
            Server.ResolveDependency<IServerPreferencesManager>().SetProfile(player.UserId, 0, profile).Wait();
            Ticker.ToggleReady(player, true);
            Assert.That(Ticker.AddGameRule(SecretScheduler), Is.Not.Null);
            var primary = Ticker.GetAddedGameRules(SecretPrimary).Single();
            var probe = SEntMan.System<RoundstartReservationSelectionProbe>();
            probe.OnSelecting = _ =>
            {
                Assert.That(Ticker.IsGameRuleActive(primary), Is.EqualTo(!(enabled && secret)));
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            };
            try
            {
                Ticker.StartRound(force: true);
                Assert.That(probe.Seen, Is.True);
                Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
                Assert.That(Ticker.GetActiveGameRules(SecretPrimary).Single(), Is.EqualTo(primary));
                Assert.That(SComp<SecretPlusRulePopulationComponent>(primary).PendingRoundstart, Is.False);
                Assert.That(SComp<AntagSelectionComponent>(primary).AssignedMinds["Traitor"], Has.Count.EqualTo(1));
                Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            }
            finally
            {
                probe.OnSelecting = null;
            }
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SecretPlusCommitsOnlyAfterMalfSelection(bool volunteer)
    {
        await Server.WaitPost(() =>
        {
            Config.SetCVar(CCVars.GameLobbyEnabled, true);
            Config.SetCVar(CCVars.GameMap, "MalfAiTestMap");
            Config.SetCVar(CCVars.GameRoleTimers, false);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            Config.SetCVar(ArcaneCVars.MalfAiSecretPlusEnabled, true);
            Ticker.RestartRound();
            Ticker.PauseStart();
            Ticker.SetGamePreset("sandbox");
        });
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
                .WithJobPriority("Passenger", JobPriority.High)).Wait();
            Ticker.ToggleReadyAll(true);
            Assert.That(Ticker.AddGameRule(SecretScheduler), Is.Not.Null);
            primary = Ticker.GetAddedGameRules(SecretPrimary).Single();
            var probe = SEntMan.System<RoundstartReservationSelectionProbe>();
            probe.OnSelecting = _ =>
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
                _center = new EntityCoordinates(grid.Owner, new Vector2(0.5f, -0.5f));
                var core = SpawnAtCenter("PlayerStationAi");
                SpawnAtCenter("APCBasic");
                var camera = SEntMan.SpawnAttachedTo("SurveillanceCameraEngineering", _center.Offset(new Vector2(1, 0)));
                var power = SEntMan.System<SharedPowerReceiverSystem>();
                power.SetNeedsPower(core, false);
                power.SetNeedsPower(camera, false);
            };
            try
            {
                Ticker.StartRound(force: true);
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
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.EqualTo(volunteer));
            if (volunteer)
            {
                var malf = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single();
                Assert.That(malf.Comp.User, Is.EqualTo(ServerSession!.UserId));
                Assert.That(Ticker.GetAddedGameRules(SecretPrimary), Is.Empty);
            }
            else
            {
                Assert.That(Ticker.GetActiveGameRules(SecretPrimary).Single(), Is.EqualTo(primary));
                Assert.That(SComp<AntagSelectionComponent>(primary).AssignedMinds["Traitor"], Has.Count.EqualTo(1));
            }
        });
    }
}
