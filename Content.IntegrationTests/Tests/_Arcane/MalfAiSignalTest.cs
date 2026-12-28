#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Station.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.APC;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.Maps;
using Content.Shared.Mind;
using Content.Shared.Station.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private async Task<EntityUid[]> WinExtractionAsync(float transmissionDuration = 1f)
    {
        var (apcs, _) = await StartExtractionNetwork();
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1f;
            _rule.TransmissionDuration = transmissionDuration;
        });
        await CollectFragments(apcs);
        await Server.WaitAssertion(Transmit);
        await RunSeconds(transmissionDuration + 0.5f);
        await Server.WaitAssertion(() => AssertVictory(MalfAiRoute.Extraction));
        return apcs;
    }

    private List<EntityUid> GetSignalSources()
    {
        var list = new List<EntityUid>();
        var query = SEntMan.EntityQueryEnumerator<MalfAiSignalComponent>();
        while (query.MoveNext(out var uid, out _))
            list.Add(uid);
        return list;
    }

    private List<EntityUid> GetSignalDrones()
    {
        var list = new List<EntityUid>();
        var query = SEntMan.EntityQueryEnumerator<MalfAiSignalDroneComponent>();
        while (query.MoveNext(out var uid, out _))
            list.Add(uid);
        return list;
    }

    [Test]
    public async Task TransmissionWithBothReservesAddsASecondInterceptableSignal()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 5);
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1f;
            _rule.TransmissionDuration = 1f;
        });
        await CollectFragments(apcs[0], apcs[1], apcs[2]);
        await Server.WaitAssertion(Transmit);
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            var targets = GetSignalSources();
            Assert.That(targets, Has.Count.EqualTo(2));
            Assert.That(targets, Is.SubsetOf(new[] { apcs[0], apcs[1], apcs[2] }));
        });
    }

    [Test]
    public async Task ExtractionVictoryStartsNeutralSignalAndSurvivesCoreLoss()
    {
        var (apcs, _) = await StartExtractionNetwork();
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1f;
            _rule.TransmissionDuration = 1f;
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;
            // Give the mobile NPC a connected floor to walk on after arrival.
            for (var x = -6; x <= 8; x++)
            for (var y = -6; y <= 6; y++)
                maps.SetTile(grid, new Vector2i(x, y), tile);
        });
        await CollectFragments(apcs);
        await RunUntilSynced();
        var cursor = await GetChatCursorAsync();

        await Server.WaitAssertion(Transmit);
        await RunSeconds(1.5f);
        await RunUntilSynced();
        var opening = await ReadRadioMessagesAsync(cursor);
        cursor = opening.NextCursor;

        List<EntityUid> lockedSources = null!;
        EntityUid observer = default;
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            lockedSources = GetSignalSources();
            Assert.That(lockedSources, Has.Count.EqualTo(1), "Small crews must intercept one landing site.");
            Assert.That(lockedSources, Is.SubsetOf(apcs));

            var lockedApc = lockedSources[0];
            var marker = SComp<MalfAiSignalComponent>(lockedApc);
            var remaining = (marker.ArrivalTime - SGameTiming.CurTime).TotalSeconds;
            Assert.That(remaining, Is.InRange(55d, 61d));

            var expectedSectors = string.Join(", ", lockedSources.Select(uid => SComp<MalfAiSignalComponent>(uid).Sector));
            var victory = opening.Messages.IndexOf(Loc.GetString("malf-ai-transmission-success"));
            Assert.That(victory, Is.GreaterThanOrEqualTo(0));
            Assert.That(opening.Messages.Skip(victory + 1).Any(m => m.Contains(expectedSectors, StringComparison.Ordinal)), Is.True);
            foreach (var message in opening.Messages)
            {
                Assert.That(message, Does.Not.Contain("Network AI"));
                Assert.That(message, Does.Not.Contain("Malfunctioning AI"));
            }

            var nearby = SEntMan.SpawnAtPosition("MobHuman", SComp<TransformComponent>(lockedApc).Coordinates);
            observer = SEntMan.SpawnAtPosition("MobHuman", _center.Offset(new Vector2(6, 0)));
            var examine = SEntMan.System<ExamineSystemShared>();
            var details = Loc.GetString("malf-ai-signal-examine-details");
            var warningPrefix = FormattedMessage.RemoveMarkupOrThrow(
                Loc.GetString("malf-ai-signal-examine", ("seconds", 60))).Split('(')[0];
            Assert.That(examine.GetExamineText(lockedApc, nearby).ToString(),
                Does.Contain(warningPrefix).And.Contain(details));
            Assert.That(examine.GetExamineText(lockedApc, observer).ToString(),
                Does.Contain(warningPrefix).And.Not.Contain(details));
            SEntMan.DeleteEntity(nearby);

            // Losing the AI core after victory must not stop the return signal countdown.
            Remove(_brain);
            Insert(SpawnAtCenter("Intellicard"));
            SEntMan.QueueDeleteEntity(_core);
        });

        await RunSeconds(31f);
        await RunUntilSynced();
        var mid = await ReadRadioMessagesAsync(cursor);
        cursor = mid.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(GetSignalSources(), Has.Count.EqualTo(lockedSources.Count));
            var apc = lockedSources.Single();
            var nearby = SEntMan.SpawnAtPosition("MobHuman", SComp<TransformComponent>(apc).Coordinates);
            var text = SEntMan.System<ExamineSystemShared>().GetExamineText(apc, nearby).ToString();
            Assert.That(text, Does.Contain(Loc.GetString("malf-ai-signal-examine-breaker"))
                .And.Not.Contain(Loc.GetString("malf-ai-signal-examine-details")));
            SEntMan.DeleteEntity(nearby);
            Assert.That(GetSignalDrones(), Is.Empty);
            Assert.That(mid.Messages, Has.Count.GreaterThanOrEqualTo(1));
            foreach (var message in mid.Messages)
                Assert.That(message, Does.Not.Contain("Network AI"));
        });

        await RunSeconds(29.5f);
        await RunUntilSynced();
        var arrived = await ReadRadioMessagesAsync(cursor);
        List<EntityUid> spawned = null!;
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalSources(), Is.Empty);
            spawned = GetSignalDrones();
            Assert.That(spawned, Has.Count.EqualTo(2), "Open floor receives both the leader and its escort.");
            Assert.That(spawned.Select(uid => SComp<MetaDataComponent>(uid).EntityPrototype?.ID),
                Is.EquivalentTo(new[] { MalfAiRuleSystem.SignalDroneProto.Id, MalfAiRuleSystem.SignalEscortProto.Id }));
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Breached));
            Assert.That(_rule.FailedCircuits, Is.EqualTo(lockedSources.Count));

            var stations = SEntMan.System<ServerStationSystem>();
            var maps = SEntMan.System<SharedMapSystem>();
            var turf = SEntMan.System<TurfSystem>();
            var examine = SEntMan.System<ExamineSystemShared>();
            var droneClue = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-signal-drone-examine"));

            foreach (var drone in spawned)
            {
                Assert.That(stations.GetOwningStation(drone), Is.EqualTo(_rule.Station));
                Assert.That(SComp<HTNComponent>(drone).Blackboard.TryGetValue<bool>(
                    NPCBlackboard.NavSmash, out var smash, SEntMan), Is.True);
                Assert.That(smash, Is.False);

                var xform = SComp<TransformComponent>(drone);
                Assert.That(xform.GridUid, Is.Not.Null);
                var mapGrid = SComp<MapGridComponent>(xform.GridUid!.Value);
                var tile = maps.GetTileRef((xform.GridUid.Value, mapGrid), xform.Coordinates);
                Assert.That(tile.Tile.IsEmpty, Is.False);
                Assert.That(turf.IsSpace(tile), Is.False);
                Assert.That(turf.GetContentTileDefinition(tile).Sturdy, Is.True);

                var inspector = SEntMan.SpawnAtPosition("MobHuman", xform.Coordinates);
                Assert.That(examine.GetExamineText(drone, inspector).ToString(), Does.Contain(droneClue));
                SEntMan.DeleteEntity(inspector);
            }

            Assert.That(arrived.Messages, Has.Count.GreaterThanOrEqualTo(1));
            foreach (var message in arrived.Messages)
                Assert.That(message, Does.Not.Contain("Network AI"));

            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
        });

        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            foreach (var drone in spawned)
                Assert.That(SEntMan.Deleted(drone), Is.True);
            Assert.That(SEntMan.Deleted(observer), Is.False);
        });
    }

    [Test]
    public async Task SignalCounterplayWeakensAndCancelsPerSourceAndRespectsLimit()
    {
        var apcs = await WinExtractionAsync();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        var apcSys = SEntMan.System<ApcSystem>();

        await Server.WaitAssertion(() =>
        {
            sys.ClearSignal(_rule);
            sys.SignalDelay = TimeSpan.FromSeconds(8);
            sys.SignalDuration = TimeSpan.FromSeconds(60);
            sys.StartSignal(_rule, [.. apcs], limit: 3);
            Assert.That(GetSignalSources(), Is.EquivalentTo(apcs));

            // Starting a second time while active must be ignored.
            sys.StartSignal(_rule, [apcs[0]], limit: 1);
            Assert.That(GetSignalSources(), Is.EquivalentTo(apcs));
        });

        await RunUntilSynced();
        var cursor = await GetChatCursorAsync();
        await Server.WaitAssertion(() => apcSys.ApcToggleBreaker(apcs[1]));
        await RunSeconds(1.5f);
        await RunUntilSynced();
        var disrupted = await ReadRadioMessagesAsync(cursor);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiSignalComponent>(apcs[1]), Is.False);
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { apcs[0], apcs[2] }));
            Assert.That(disrupted.Messages.Any(m =>
                m.Contains(Loc.GetString("station-beacon-medical"), StringComparison.Ordinal)), Is.True);
        });

        await RunSeconds(7.5f);
        await Server.WaitAssertion(() =>
        {
            var drones = GetSignalDrones();
            Assert.That(drones.Count, Is.InRange(2, 4));
            Assert.That(drones.Select(uid => SComp<MalfAiSignalDroneComponent>(uid).Source).Distinct(),
                Is.EquivalentTo(new[] { apcs[0], apcs[2] }));

            sys.ClearSignal(_rule);
            // Begin the independent interception case on restored circuits.
            foreach (var apc in apcs)
            {
                if (!SComp<ApcComponent>(apc).MainBreakerEnabled)
                    apcSys.ApcToggleBreaker(apc);
            }
        });
        await RunTicksSync(5);

        await RunUntilSynced();
        cursor = await GetChatCursorAsync();
        List<EntityUid> limitedSources = null!;
        await Server.WaitAssertion(() =>
        {
            sys.StartSignal(_rule, [.. apcs], limit: 2);
            limitedSources = GetSignalSources();
            Assert.That(limitedSources, Has.Count.EqualTo(2));
            Assert.That(limitedSources, Is.SubsetOf(apcs));

            foreach (var source in limitedSources)
                apcSys.ApcToggleBreaker(source);
        });

        await RunSeconds(1.5f);
        await RunUntilSynced();
        var cancelled = await ReadRadioMessagesAsync(cursor);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(cancelled.Messages, Has.Count.GreaterThanOrEqualTo(1));
        });

        await RunSeconds(8f);
        await Server.WaitAssertion(() => Assert.That(GetSignalDrones(), Is.Empty));
    }

    [Test]
    public async Task SignalAllowsLocalResetAfterCoreLossWithoutBreakerAccess()
    {
        await WinExtractionAsync();
        EntityUid source = default;
        await Server.WaitAssertion(() => source = GetSignalSources().Single());
        await CheckLocalResetAfterCoreLoss(source);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
        });
    }

    [Test]
    public async Task SignalLosesRepairedAndBrieflyDisconnectedSources()
    {
        var apcs = await WinExtractionAsync();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        await Server.WaitAssertion(() =>
        {
            sys.ClearSignal(_rule);
            sys.SignalDelay = TimeSpan.FromSeconds(8);
            sys.StartSignal(_rule, [.. apcs], limit: 3);
            Assert.That(GetSignalSources(), Is.EquivalentTo(apcs));
            StartRepairAt(apcs[0]);

            var user = SEntMan.SpawnAtPosition("MobHuman", SComp<TransformComponent>(apcs[1]).Coordinates);
            void Toggle() => SEntMan.EventBus.RaiseLocalEvent(apcs[1], new ApcToggleMainBreakerMessage { Actor = user });

            // A rejected attempt must not disrupt the signal.
            Toggle();
            Assert.That(SComp<ApcComponent>(apcs[1]).MainBreakerEnabled, Is.True);
            Assert.That(GetSignalSources(), Is.EquivalentTo(apcs));

            SEntMan.System<AccessReaderSystem>().TryClearAccesses((apcs[1], SComp<AccessReaderComponent>(apcs[1])));
            Toggle();
            Assert.That(SComp<ApcComponent>(apcs[1]).MainBreakerEnabled, Is.False);
            Toggle();
            Assert.That(SComp<ApcComponent>(apcs[1]).MainBreakerEnabled, Is.True);

            var pulse = new EmpPulseEvent(0, false, false, TimeSpan.Zero, user);
            SEntMan.EventBus.RaiseLocalEvent(apcs[2], ref pulse);
            Assert.That(SComp<ApcComponent>(apcs[2]).MainBreakerEnabled, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(apcs[2]);
            Assert.That(SComp<ApcComponent>(apcs[2]).MainBreakerEnabled, Is.True);
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { apcs[0] }));
        });

        await RunSeconds(6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Repairs, Is.EqualTo(1));
            Assert.That(GetSignalSources(), Is.Empty);
            AssertVictory(MalfAiRoute.Extraction);
        });
        await RunSeconds(3f);
        await Server.WaitAssertion(() => Assert.That(GetSignalDrones(), Is.Empty));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SignalRespectsSafeSpawnBoundsDurationExpiryAndNeverDeletesPlayersOrOtherNpcs(bool occupied)
    {
        var apcs = await WinExtractionAsync();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        EntityUid walledApc = default, bystander = default, crew = default;

        await Server.WaitAssertion(() =>
        {
            sys.ClearSignal(_rule);
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;

            for (var x = 0; x <= 2; x++)
                maps.SetTile(grid, new Vector2i(x, 1), tile);

            // Keep the blocked source on the station grid so the island splitter cannot detach it.
            for (var x = 3; x <= 12; x++)
            {
                maps.SetTile(grid, new Vector2i(x, 0), tile);
                if (x >= 5 && x <= 11 && x != 8)
                    SEntMan.SpawnAttachedTo("WallSolid", _center.Offset(new Vector2(x, 0)));
            }
            var isolated = _center.Offset(new Vector2(8, 0));
            SEntMan.SpawnAttachedTo(occupied ? "MobHuman" : "WallSolid", isolated);
            walledApc = SEntMan.SpawnAttachedTo("APCBasic", isolated);

            bystander = SEntMan.SpawnAtPosition(MalfAiRuleSystem.SignalDroneProto.Id, _center.Offset(new Vector2(3, 0)));
            crew = SEntMan.SpawnAtPosition("MobHuman", _center.Offset(new Vector2(12, 0)));
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            sys.SignalDelay = TimeSpan.FromSeconds(3);
            sys.SignalDuration = TimeSpan.FromSeconds(5);
            sys.StartSignal(_rule, [apcs[0], apcs[1], walledApc], limit: 3);
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { apcs[0], apcs[1], walledApc }));
        });

        await RunSeconds(4f);
        EntityUid playerDrone = default, npcDrone = default;
        await Server.WaitAssertion(() =>
        {
            var drones = GetSignalDrones();
            Assert.That(drones.Count, Is.InRange(2, 6));
            Assert.That(drones.Select(uid => SComp<MalfAiSignalDroneComponent>(uid).Source).Distinct(),
                Is.EquivalentTo(new[] { apcs[0], apcs[1] }));
            Assert.That(SComp<ApcComponent>(walledApc).MainBreakerEnabled, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiTrippedFuseComponent>(walledApc), Is.True,
                "No floor / no ghost cannot immunize a sector against the return signal.");

            playerDrone = drones[0];
            npcDrone = drones[1];
            SEntMan.System<SharedMindSystem>().TransferTo(_mind, playerDrone);
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(playerDrone));
        });

        await RunSeconds(6f);
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(npcDrone), Is.True);
            Assert.That(SEntMan.Deleted(playerDrone), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiSignalDroneComponent>(playerDrone), Is.False);
            Assert.That(SEntMan.Deleted(bystander), Is.False);
            Assert.That(SEntMan.Deleted(crew), Is.False);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
        });
    }

    [Test]
    public async Task NoSafeLandingTilesStillCostTheStationItsCircuit()
    {
        var apcs = await WinExtractionAsync();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        await Server.WaitAssertion(() =>
        {
            sys.ClearSignal(_rule);
            var coords = SComp<TransformComponent>(apcs[1]).Coordinates;
            var grid = _center.EntityId;
            var maps = SEntMan.System<SharedMapSystem>();
            var mapGrid = SComp<MapGridComponent>(grid);
            var origin = maps.LocalToTile(grid, mapGrid, coords);
            var turf = SEntMan.System<TurfSystem>();
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
            {
                if (maps.TryGetTileRef(grid, mapGrid, origin + new Vector2i(x, y), out var tile) && !tile.Tile.IsEmpty)
                    SEntMan.SpawnAttachedTo("WallSolid", turf.GetTileCenter(tile));
            }
            sys.SignalDelay = TimeSpan.FromSeconds(2);
            sys.StartSignal(_rule, [apcs[1]], 1);
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { apcs[1] }));
        });
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(GetSignalDrones(), Is.Empty);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Breached));
            Assert.That(_rule.FailedCircuits, Is.EqualTo(1));
            Assert.That(SComp<ApcComponent>(apcs[1]).MainBreakerEnabled, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiTrippedFuseComponent>(apcs[1]), Is.True);
        });
    }

    [Test]
    public async Task SignalCleanupRunsOnPostRoundAndRoundRestart()
    {
        var (apcs, _) = await StartExtractionNetwork();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1f;
            _rule.TransmissionDuration = 1f;
            sys.SignalDelay = TimeSpan.FromSeconds(3);
            sys.SignalDuration = TimeSpan.FromSeconds(120);
        });
        await CollectFragments(apcs);
        await Server.WaitAssertion(Transmit);
        await RunSeconds(5.5f);

        List<EntityUid> spawned = null!;
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            spawned = GetSignalDrones();
            Assert.That(spawned, Is.Not.Empty);
            EndRoundWithReport();
        });

        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            AssertReportedOutcome(MalfAiOutcome.Won, MalfAiRoute.Extraction);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
            foreach (var drone in spawned)
                Assert.That(SEntMan.Deleted(drone), Is.True);

            Ticker.RestartRound();
            Ticker.PauseStart();
        });

        await RunTicksSync(15);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
            Assert.That(sys.SignalDelay, Is.EqualTo(MalfAiRuleSystem.DefaultSignalDelay));
            Assert.That(sys.SignalDuration, Is.EqualTo(MalfAiRuleSystem.DefaultSignalDuration));
        });
    }

    [Test]
    public async Task SignalCancelsDetachedSplitGridBeaconAndAbortsWhenStationGridDisappears()
    {
        var apcs = await WinExtractionAsync();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        EntityUid gridUid = default, wingApc = default;

        await Server.WaitAssertion(() =>
        {
            sys.ClearSignal(_rule);
            gridUid = _center.EntityId;
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (gridUid, SComp<MapGridComponent>(gridUid));
            var floor = maps.GetTileRef(grid, _center).Tile;

            for (var x = -2; x <= 0; x++)
            for (var y = -1; y <= 1; y++)
                maps.SetTile(grid, new Vector2i(x, y), floor);

            maps.SetTile(grid, new Vector2i(4, 0), floor);
            maps.SetTile(grid, new Vector2i(5, 0), floor);
            maps.SetTile(grid, new Vector2i(6, 0), floor);
            wingApc = SpawnInSector("APCBasic", 5);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            sys.SignalDelay = TimeSpan.FromSeconds(15);
            sys.StartSignal(_rule, [apcs[0], wingApc], limit: 2);
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { apcs[0], wingApc }));

            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (gridUid, SComp<MapGridComponent>(gridUid));
            maps.SetTile(grid, new Vector2i(4, 0), Tile.Empty);
        });
        await RunSeconds(1.5f);

        var shuttle = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var stations = SEntMan.System<ServerStationSystem>();
            var wingGrid = SComp<TransformComponent>(wingApc).GridUid;
            Assert.That(wingGrid, Is.Not.Null.And.Not.EqualTo(gridUid));
            Assert.That(stations.GetOwningStation(wingApc), Is.EqualTo(_rule.Station));
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { apcs[0] }));
            Assert.That(SEntMan.HasComponent<MalfAiSignalComponent>(wingApc), Is.False);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));

            // Keep a non-owned cargo shuttle and split debris attached while deleting the station's owned grid:
            // the station entity survives in nullspace, and the signal must abort without false containment.
            stations.AddGridToStation(_rule.Station, shuttle.Grid);
            SEntMan.QueueDeleteEntity(gridUid);
        });
        await RunSeconds(1.5f);

        await Server.WaitAssertion(() =>
        {
            var stations = SEntMan.System<ServerStationSystem>();
            Assert.That(SEntMan.Deleted(gridUid), Is.True);
            Assert.That(SEntMan.Deleted(_rule.Station), Is.False);
            Assert.That(SEntMan.Deleted(shuttle.Grid), Is.False);
            Assert.That(stations.GetOwningStation(shuttle.Grid), Is.EqualTo(_rule.Station));
            Assert.That(SComp<StationDataComponent>(_rule.Station).OwnedGrids, Is.Empty);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
            EndRoundWithReport();
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
            AssertReportedOutcome(MalfAiOutcome.Won, MalfAiRoute.Extraction);
            Assert.That(SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText,
                Does.Not.Contain(Loc.GetString("malf-ai-round-crisis-contained")));
        });
    }
}
