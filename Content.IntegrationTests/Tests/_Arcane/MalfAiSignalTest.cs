#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.RoundEnd;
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
    private async Task<EntityUid[]> WinExtractionAsync(float transmissionDuration = 1f, TimeSpan? signalDelay = null)
    {
        var (apcs, _) = await StartExtractionNetwork();
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1f;
            _rule.TransmissionDuration = transmissionDuration;
            if (signalDelay is { } delay)
                SEntMan.System<MalfAiRuleSystem>().SignalDelay = delay;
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
            Assert.That(targets, Is.SubsetOf(apcs));
        });
    }

    [Test]
    public async Task ExtractionVictorySignalsWavesAndCoreLossStopsOnlyFutureWaves()
    {
        var (apcs, _) = await StartExtractionNetwork();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1f;
            _rule.TransmissionDuration = 1f;
            _rule.SignalWaveInterval = TimeSpan.FromSeconds(4);
            sys.SignalDelay = TimeSpan.FromSeconds(4);
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;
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

        EntityUid source = default;
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            source = GetSignalSources().Single();
            // Idempotence: another initialization must not reset or stop this crisis.
            sys.StartSignal(_rule, [source], limit: 1);
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { source }));
            Assert.That(apcs, Does.Contain(source));
            var marker = SComp<MalfAiSignalComponent>(source);
            Assert.That((marker.ArrivalTime - SGameTiming.CurTime).TotalSeconds, Is.InRange(2d, 4d));
            var victory = opening.Messages.IndexOf(Loc.GetString("malf-ai-transmission-success"));
            Assert.That(victory, Is.GreaterThanOrEqualTo(0));
            Assert.That(opening.Messages.Skip(victory + 1).Any(m => m.Contains(marker.Sector)), Is.True);
            Assert.That(opening.Messages.All(m => !m.Contains("Network AI")), Is.True);
            var nearby = SEntMan.SpawnAtPosition("MobHuman", SComp<TransformComponent>(source).Coordinates);
            var examine = SEntMan.System<ExamineSystemShared>();
            Assert.That(examine.GetExamineText(source, nearby).ToString(),
                Does.Contain(Loc.GetString("malf-ai-signal-examine-details")));
            SEntMan.DeleteEntity(nearby);
            Assert.That(SEntMan.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
        });

        await RunSeconds(4f);
        List<EntityUid> spawned = null!;
        await Server.WaitAssertion(() =>
        {
            spawned = GetSignalDrones();
            Assert.That(spawned, Has.Count.EqualTo(2), "Open floor receives both the leader and its escort.");
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { source }));
            Assert.That(SComp<ApcComponent>(source).MainBreakerEnabled, Is.True);
            Assert.That(_rule.SignalWaves, Is.EqualTo(1));
            Assert.That(SEntMan.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
            Assert.That(spawned.Select(uid => SComp<MetaDataComponent>(uid).EntityPrototype?.ID),
                Is.EquivalentTo(new[] { MalfAiRuleSystem.SignalDroneProto.Id, MalfAiRuleSystem.SignalEscortProto.Id }));

            var stations = SEntMan.System<ServerStationSystem>();
            var maps = SEntMan.System<SharedMapSystem>();
            var turf = SEntMan.System<TurfSystem>();
            foreach (var drone in spawned)
            {
                Assert.That(stations.GetOwningStation(drone), Is.EqualTo(_rule.Station));
                Assert.That(SComp<HTNComponent>(drone).Blackboard.TryGetValue<bool>(
                    NPCBlackboard.NavSmash, out var smash, SEntMan), Is.True);
                Assert.That(smash, Is.False);
                var xform = SComp<TransformComponent>(drone);
                Assert.That(xform.GridUid, Is.EqualTo(_center.EntityId));
                var tile = maps.GetTileRef((xform.GridUid!.Value, SComp<MapGridComponent>(xform.GridUid.Value)), xform.Coordinates);
                Assert.That(tile.Tile.IsEmpty, Is.False);
                Assert.That(turf.IsSpace(tile), Is.False);
                Assert.That(turf.GetContentTileDefinition(tile).Sturdy, Is.True);
            }
        });

        // A live-cap-full cycle must not replace the first pair or create an extra pair.
        await RunSeconds(5f);
        await Server.WaitAssertion(() => Assert.That(GetSignalDrones(), Is.EquivalentTo(spawned)));
        await Server.WaitAssertion(() => SEntMan.DeleteEntity(spawned[0]));
        await RunSeconds(5f);
        EntityUid surviving = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalDrones(), Has.Count.EqualTo(2));
            Assert.That(GetSignalDrones(), Does.Contain(spawned[1]));
            Assert.That(GetSignalDrones().Any(uid => !spawned.Contains(uid)), Is.True, "An empty slot can be reinforced.");
            surviving = spawned[1];
            Remove(_brain);
            Insert(SpawnAtCenter("Intellicard"));
            SEntMan.QueueDeleteEntity(_core);
        });
        await RunSeconds(9f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(GetSignalDrones(), Does.Contain(surviving));
            Assert.That(SEntMan.Deleted(surviving), Is.False);
            AssertVictory(MalfAiRoute.Extraction);
            var wolves = GetSignalDrones().ToArray();
            Assert.That(wolves, Has.Length.EqualTo(2));
            EndRoundWithReport();
            Assert.That(GetSignalDrones(), Is.Empty);
        });
    }

    [Test]
    public async Task SignalCounterplayPermanentlyRemovesOneSourceWithoutStoppingOtherSource()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 5);
        var sys = SEntMan.System<MalfAiRuleSystem>();
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1;
            _rule.TransmissionDuration = 1;
            _rule.SignalWaveInterval = TimeSpan.FromSeconds(5);
            sys.SignalDelay = TimeSpan.FromSeconds(8);
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;
            for (var x = -4; x <= 8; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(grid, new Vector2i(x, y), tile);
        });
        await CollectFragments(apcs[0], apcs[1], apcs[2]);
        await Server.WaitAssertion(Transmit);
        await RunSeconds(1.5f);
        EntityUid removed = default, remaining = default;
        var apcSys = SEntMan.System<ApcSystem>();
        await Server.WaitAssertion(() =>
        {
            var sources = GetSignalSources();
            Assert.That(sources, Has.Count.EqualTo(2));
            removed = sources[0];
            remaining = sources[1];
            var engineer = SEntMan.SpawnAtPosition("MobHuman", SComp<TransformComponent>(removed).Coordinates);
            SEntMan.System<AccessReaderSystem>().TryClearAccesses((removed, SComp<AccessReaderComponent>(removed)));
            // Real authorized interaction, including the attempt to re-enable a now-off breaker.
            // ApcToggleBreaker directly only changes flags and bypasses the BUI events.
            SEntMan.EventBus.RaiseLocalEvent(removed, new ApcToggleMainBreakerMessage { Actor = engineer });
            Assert.That(SComp<ApcComponent>(removed).MainBreakerEnabled, Is.False);
            SEntMan.EventBus.RaiseLocalEvent(removed, new ApcToggleMainBreakerMessage { Actor = engineer });
            Assert.That(SComp<ApcComponent>(removed).MainBreakerEnabled, Is.True);
            SEntMan.DeleteEntity(engineer);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalSources(), Is.EquivalentTo(new[] { remaining }));
            Assert.That(SComp<ApcComponent>(removed).MainBreakerEnabled, Is.True);
        });
        await RunSeconds(8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalDrones(), Is.Not.Empty);
            Assert.That(GetSignalDrones().Select(uid => SComp<MalfAiSignalDroneComponent>(uid).Source).Distinct(),
                Is.EquivalentTo(new[] { remaining }));
            apcSys.ApcToggleBreaker(remaining);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Not.Empty, "A repair does not kill a wave that has already arrived.");
            Assert.That(_rule.NextIncidentTick, Is.Null);
            AssertVictory(MalfAiRoute.Extraction);
        });
    }

    [Test]
    public async Task SignalAllowsLocalResetWhileControllerIsOperational()
    {
        await WinExtractionAsync();
        EntityUid source = default;
        await Server.WaitAssertion(() =>
        {
            source = GetSignalSources().Single();
            StartRepairAt(source);
        });
        await RunSeconds(6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
            AssertVictory(MalfAiRoute.Extraction);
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
            _rule.Crisis = MalfAiCrisisOutcome.Pending;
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
    public async Task SignalCleanupNeverDeletesPlayersOrOtherNpcs(bool transferPlayer)
    {
        await WinExtractionAsync(signalDelay: TimeSpan.FromSeconds(4));
        // Real source from the winning transmission. Open additional floor for arrival.
        EntityUid bystander = default, crew = default;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;
            for (var x = -4; x <= 6; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(grid, new Vector2i(x, y), tile);
        });
        await RunSeconds(6f);
        EntityUid controlled = default, npc = default;
        await Server.WaitAssertion(() =>
        {
            bystander = SEntMan.SpawnAttachedTo(MalfAiRuleSystem.SignalDroneProto.Id, _center.Offset(new Vector2(5, 0)));
            crew = SEntMan.SpawnAttachedTo("MobHuman", _center.Offset(new Vector2(6, 0)));
            var drones = GetSignalDrones();
            Assert.That(drones, Has.Count.EqualTo(2));
            controlled = drones[0];
            npc = drones[1];
            if (transferPlayer)
                SEntMan.System<SharedMindSystem>().TransferTo(_mind, controlled);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(npc), Is.True);
            Assert.That(SEntMan.Deleted(controlled), Is.EqualTo(!transferPlayer));
            if (transferPlayer)
                Assert.That(SEntMan.HasComponent<MalfAiSignalDroneComponent>(controlled), Is.False);
            Assert.That(SEntMan.Deleted(bystander), Is.False);
            Assert.That(SEntMan.Deleted(crew), Is.False);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
        });
    }

    [Test]
    public async Task NoSafeLandingTilesDoNotTripTheSourceOrClaimAnArrival()
    {
        var (apcs, _) = await StartExtractionNetwork();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1;
            _rule.TransmissionDuration = 1;
            sys.SignalDelay = TimeSpan.FromSeconds(4);
        });
        await CollectFragments(apcs);
        await Server.WaitAssertion(Transmit);
        await RunSeconds(1.5f);
        EntityUid source = default;
        await Server.WaitAssertion(() =>
        {
            source = GetSignalSources().Single();
            var coords = SComp<TransformComponent>(source).Coordinates;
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
        });
        await RunSeconds(5f);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(GetSignalDrones(), Is.Empty);
            Assert.That(_rule.SignalWaves, Is.Zero);
            Assert.That(SComp<ApcComponent>(source).MainBreakerEnabled, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiTrippedFuseComponent>(source), Is.False);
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
        var (apcs, _) = await StartExtractionNetwork();
        var sys = SEntMan.System<MalfAiRuleSystem>();
        EntityUid gridUid = default, wingApc = default;

        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1;
            _rule.TransmissionDuration = 1;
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
        await Server.WaitAssertion(() => Capture(wingApc));
        await RunSeconds(0.5f);
        await CollectFragments(apcs);
        await Server.WaitAssertion(Transmit);
        await RunSeconds(1.5f);

        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.FinaleLinks, Does.Contain(wingApc));
            sys.ClearSignal(_rule);
            _rule.Crisis = MalfAiCrisisOutcome.Pending;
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
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Interrupted));
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
            EndRoundWithReport();
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Interrupted));
            AssertReportedOutcome(MalfAiOutcome.Won, MalfAiRoute.Extraction);
            Assert.That(SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText,
                Does.Contain(Loc.GetString("malf-ai-round-crisis-interrupted"))
                    .And.Not.Contain(Loc.GetString("malf-ai-round-crisis-contained")));
        });
    }
}
