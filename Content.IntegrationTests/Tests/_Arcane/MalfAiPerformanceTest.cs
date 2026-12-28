#nullable enable
using System.Diagnostics;
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.EUI;
using Content.Server.Pinpointer;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.GameTicking.Components;
using Content.Shared.Pinpointer;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Silicons.StationAi;
using Content.Shared.StationAi;
using Content.Shared.SurveillanceCamera;
using Content.Shared.SurveillanceCamera.Components;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task CaptureMatchesStationVisionAtWallsCornersAndRangeLimit()
    {
        await StartNetwork();
        var grid = _center.EntityId;
        var maps = SEntMan.System<SharedMapSystem>();
        EntityUid edge = default, outside = default, diagonal = default;
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            var map = SComp<MapGridComponent>(grid);
            var tile = maps.GetTileRef(grid, map, Vector2i.Zero).Tile;
            var radius = (int) MathF.Floor(SComp<StationAiVisionComponent>(_camera).Range);
            for (var x = 4; x <= 4 + radius; x++)
                maps.SetTile((grid, map), new Vector2i(x, 0), tile);
            for (var y = 1; y <= 2; y++)
            {
                for (var x = 1; x <= 3; x++)
                    maps.SetTile((grid, map), new Vector2i(x, y), tile);
            }

            edge = SpawnInSector("APCBasic", 3 + radius);
            outside = SpawnInSector("APCBasic", 4 + radius);
            diagonal = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2i(1, 2)));
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var map = SComp<MapGridComponent>(grid);
            var vision = SEntMan.System<StationAiVisionSystem>();
            var power = SEntMan.System<SharedPowerReceiverSystem>();
            var cameras = SEntMan.System<SharedSurveillanceCameraSystem>();
            var source = maps.LocalToTile(grid, map, SComp<TransformComponent>(_camera).Coordinates);

            void Check(EntityUid target, bool? expected = null)
            {
                var tile = maps.LocalToTile(grid, map, SComp<TransformComponent>(target).Coordinates);
                var visible = vision.IsAccessible((grid, SComp<BroadphaseComponent>(grid), map), tile,
                    sourceFilter: uid => uid == _camera && SComp<SurveillanceCameraComponent>(uid).Active &&
                        SEntMan.System<PowerNetSystem>().IsPoweredCalculate(SComp<ApcPowerReceiverComponent>(uid)) &&
                        (source - tile).Length <= SComp<StationAiVisionComponent>(uid).Range);
                if (expected != null)
                    Assert.That(visible, Is.EqualTo(expected.Value), $"Reference at {tile}");
                Capture(target);
                Assert.That(_rule.Target == target, Is.EqualTo(visible), $"Capture at {tile}");
                if (visible)
                    Capture(target);
                Assert.That(_rule.Target, Is.Null);
            }

            Check(edge, true);
            Check(outside, false);
            Check(diagonal, true);
            var wall = SpawnInSector("WallSolid", 2);
            Check(_apc, false);
            var corner = SEntMan.SpawnAttachedTo("WallSolid", _center.Offset(new Vector2i(3, 1)));
            Check(diagonal);
            SEntMan.DeleteEntity(corner);
            SEntMan.DeleteEntity(wall);
            Check(_apc, true);
            cameras.SetActive(_camera, false);
            Check(_apc, false);
            cameras.SetActive(_camera, true);
            power.SetPowerDisabled(_camera, true);
            Check(_apc, false);
            power.SetPowerDisabled(_camera, false);
            Check(_apc, true);
        });
    }

    [Test]
    public async Task QueuedShopUpdateReflectsRenameAndResumesSourceChecks()
    {
        var (_, beacon) = await StartExtractionNetwork();
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
            Assert.That(RouteWindow.FindControl<Button>("CollectFragmentButton").Disabled, Is.False));
        await Server.WaitAssertion(() =>
        {
            SelectKey(_apc, !_rule.FinaleLinks.Contains(_apc));
            RenameSourceBeacon(beacon);
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
            Assert.That(RouteWindow.FindControl<Button>("CollectFragmentButton").Disabled, Is.True));
        await Server.WaitAssertion(() =>
        {
            SEntMan.DeleteEntity(beacon);
            SpawnAtCenter("DefaultStationBeaconEngineering");
        });
        // No shop command or direct state read should be needed to restore the preview.
        await RunSeconds(1.25f);
        await Client.WaitAssertion(() =>
            Assert.That(RouteWindow.FindControl<Button>("CollectFragmentButton").Disabled, Is.False));
    }

    [Test]
    public async Task ExtractionRejectsDeletedAndForeignGridBeacons()
    {
        await StartExtractionNetwork(beacons: false);
        await Server.WaitAssertion(() =>
        {
            var beacon = SpawnAtCenter("DefaultStationBeaconEngineering");
            var medical = SpawnInSector("DefaultStationBeaconMedical", 1);
            var command = SpawnInSector("DefaultStationBeaconCommand", 2);
            Assert.That(DeceptionState().CanExtract, Is.True);
            SEntMan.DeleteEntity(beacon);
            Assert.That(DeceptionState().CanExtract, Is.False);

            var maps = SEntMan.System<SharedMapSystem>();
            var grid = maps.CreateGridEntity(SComp<TransformComponent>(_apc).MapID);
            maps.SetTile(grid, Vector2i.Zero, maps.GetTileRef(_center.EntityId,
                SComp<MapGridComponent>(_center.EntityId), Vector2i.Zero).Tile);
            var other = SEntMan.SpawnAttachedTo("DefaultStationBeaconEngineering",
                new EntityCoordinates(grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<NavMapSystem>().TryGetNearestBeacon(_apc, out var nearest, out _), Is.True);
            Assert.That(nearest!.Value.Owner, Is.EqualTo(other));
            Assert.That(SComp<TransformComponent>(other).GridUid, Is.Not.EqualTo(_center.EntityId));
            Assert.That(FragmentSector(_apc).Beacon, Is.EqualTo(Loc.GetString("station-beacon-medical")));
            Assert.That(DeceptionState().CanExtract, Is.False);
            Collect(_apc);
            Assert.That(_rule.Collecting, Is.Null);

            // With no station beacons left, the foreign grid must not supply a district to any APC.
            SEntMan.DeleteEntity(medical);
            SEntMan.DeleteEntity(command);
            var state = DeceptionState();
            Assert.That(state.Sectors.All(sector => string.IsNullOrEmpty(sector.Beacon) && !sector.CanCollect), Is.True);
            Assert.That(state.CanExtract, Is.False);
            Collect(_apc);
            Assert.That(_rule.Collecting, Is.Null);

            // Restore the three station districts while the foreign beacon is still present.
            SpawnAtCenter("DefaultStationBeaconEngineering");
            SpawnInSector("DefaultStationBeaconMedical", 1);
            SpawnInSector("DefaultStationBeaconCommand", 2);
            Assert.That(DeceptionState().CanExtract, Is.True);
            Assert.That(FragmentSector(_apc).Beacon, Is.EqualTo(Loc.GetString("station-beacon-engineering")));
            Assert.That(FragmentSector(_apc).CanCollect, Is.True);
            SEntMan.DeleteEntity(other);
        });
    }

    [TestCase(0f)]
    [TestCase(0.1f)]
    [TestCase(30f)]
    public async Task OpenShopTracksStockLabelsAcrossTransmission(float transmissionDuration)
    {
        await StartSabotage();
        var transmitting = transmissionDuration > 0;
        var completed = transmissionDuration == 0.1f;
        EntityUid beacon = default;
        var engineering = string.Empty;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(1));
            Assert.That(DeceptionState().CanTransmit, Is.False);
            if (transmitting)
            {
                _rule.TransmissionDuration = transmissionDuration;
                StartFinale();
            }
            engineering = Loc.GetString("station-beacon-engineering");
            beacon = SpawnAtCenter("DefaultStationBeaconEngineering");
        });
        await CheckLabel(engineering);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Route, Is.EqualTo(transmitting ? MalfAiRoute.Extraction : MalfAiRoute.Undecided));
            RenameSourceBeacon(beacon);
        });
        await CheckLabel(string.Empty);
        await Server.WaitAssertion(() =>
        {
            SEntMan.DeleteEntity(beacon);
            beacon = SpawnAtCenter("DefaultStationBeaconEngineering");
        });
        await CheckLabel(engineering);
        await Server.WaitAssertion(() => SEntMan.DeleteEntity(beacon));
        await CheckLabel(string.Empty);

        async Task CheckLabel(string area)
        {
            await RunSeconds(1.25f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(_rule.Finalizing, Is.EqualTo(transmitting && !completed));
                Assert.That(_role.Completed, Is.EqualTo(completed));
            });
            await Client.WaitAssertion(() =>
            {
                var sectors = RouteWindow.FindControl<OptionButton>("SectorSelection");
                var label = sectors.Children.SelectMany(child => child.Children).OfType<Label>().Single();
                var loc = Client.ResolveDependency<ILocalizationManager>();
                var expected = new MalfAiSector(_netApc, area).DisplayName();
                if (transmitting && !completed)
                    expected = loc.GetString("malf-ai-route-ui-sector-fragment", ("name", expected));
                // The selected key sustains the beacon even after the win.
                expected = loc.GetString("malf-ai-finale-key", ("name", expected));
                Assert.That(sectors.ToolTip, Is.EqualTo(expected));
                var shown = label.Text?.TrimStart(' ');
                Assert.That(shown, Does.Contain(loc.GetString("malf-ai-sector", ("number", _netApc.ToString()))));
                var keyPrefix = loc.GetString("malf-ai-finale-key", ("name", string.Empty));
                Assert.That(shown, Does.StartWith(keyPrefix));
                if (shown != expected)
                {
                    Assert.That(shown, Does.Contain("…"));
                    Assert.That(windowDetails().Text, Is.EqualTo(expected));
                }
                RichTextLabel windowDetails() => RouteWindow.FindControl<RichTextLabel>("SectorDetails");
                var spoof = RouteWindow.FindControl<Button>("Spoof");
                var reason = RouteWindow.FindControl<RichTextLabel>("SpoofReason");
                var missingBeacon = string.IsNullOrEmpty(area);
                Assert.That(spoof.Disabled, Is.EqualTo(completed || missingBeacon));
                Assert.That(reason.Visible, Is.EqualTo(missingBeacon));
                Assert.That(string.IsNullOrWhiteSpace(reason.Text), Is.EqualTo(!missingBeacon));
            });
        }
    }

    [Test]
    public async Task FullFragmentSetStillTracksUnusedBeacon()
    {
        var (apcs, beacon) = await StartExtractionNetwork(count: 4);
        await Server.WaitPost(() => _rule.FragmentDuration = 1);
        await CollectFragments(apcs[3], apcs[1], apcs[2]);
        await Server.WaitAssertion(() =>
        {
            Assert.That(FragmentSector(_apc).Beacon, Is.EqualTo(Loc.GetString("station-beacon-engineering")));
            RenameSourceBeacon(beacon);
        });
        await RunSeconds(1.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Fragments, Has.Count.EqualTo(3));
            Assert.That(_rule.Sectors[_apc].Beacon, Is.Empty);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MonitorUsesNumberOnRenameOrApcDeletion(bool deleteApc)
    {
        var (_, beacon) = await StartExtractionNetwork();
        await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = []);
        try
        {
            var expected = string.Empty;
            await Server.WaitAssertion(() =>
            {
                Assert.That(FragmentSector(_apc).Beacon, Is.EqualTo(Loc.GetString("station-beacon-engineering")));
                _role.Monitor = true;
                expected = Loc.GetString("malf-ai-lost", ("count", 2),
                    ("sector", new MalfAiSector(_netApc, string.Empty).DisplayName()));
                if (deleteApc)
                    SEntMan.DeleteEntity(_apc);
                else
                {
                    RenameSourceBeacon(beacon);
                    SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
                }
            });
            await RunTicksSync(8);
            await Client.WaitAssertion(() =>
                Assert.That(CEntMan.System<MalfAiLurePopupSystem>().Messages, Does.Contain(expected)));
        }
        finally
        {
            await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = null);
        }
    }

    private sealed record PerfTopology(
        EntityUid Grid,
        EntityUid[] Apcs,
        EntityUid[] ExtraDistrictBeacons);

    private async Task<PerfTopology> SetupPerformanceTopology()
    {
        await StartStation();
        EntityUid grid = default;
        var apcs = new EntityUid[12];
        var extraDistrictBeacons = new List<EntityUid>(6);

        await Server.WaitAssertion(() =>
        {
            grid = SComp<TransformComponent>(_apc).GridUid!.Value;
            var maps = SEntMan.System<SharedMapSystem>();
            var mapGrid = SComp<MapGridComponent>(grid);
            var tile = maps.GetTileRef(grid, mapGrid, Vector2i.Zero).Tile;
            var power = SEntMan.System<SharedPowerReceiverSystem>();

            for (var x = 0; x <= 16; x++)
            {
                for (var y = 0; y <= 6; y++)
                {
                    if (x <= 3 && y == 0)
                        continue;
                    maps.SetTile((grid, mapGrid), new Vector2i(x, y), tile);
                }
            }

            // Walls create realistic occluders inside camera view boxes without blocking same-row LOS.
            foreach (var wallPos in new[]
                     {
                         new Vector2i(1, 1), new Vector2i(5, 1), new Vector2i(9, 1), new Vector2i(13, 1),
                         new Vector2i(1, 4), new Vector2i(5, 4), new Vector2i(9, 4), new Vector2i(13, 4),
                     })
            {
                SEntMan.SpawnAttachedTo("WallSolid", _center.Offset(wallPos));
            }

            // Six additional cameras supplement the camera created by StartStation.
            foreach (var camPos in new[]
                     {
                         new Vector2i(2, 0), new Vector2i(10, 0),
                         new Vector2i(2, 3), new Vector2i(10, 3),
                         new Vector2i(2, 6), new Vector2i(10, 6),
                     })
            {
                var cam = SEntMan.SpawnAttachedTo("SurveillanceCameraEngineering", _center.Offset(camPos));
                power.SetNeedsPower(cam, false);
            }

            // 12 APCs across 4 distinct stock districts.
            (Vector2i Pos, string BeaconProto, bool ExtraDistrict)[] layout =
            [
                (new Vector2i(0, 0), "DefaultStationBeaconEngineering", false),
                (new Vector2i(4, 0), "DefaultStationBeaconEngineering", false),
                (new Vector2i(8, 0), "DefaultStationBeaconEngineering", false),
                (new Vector2i(12, 0), "DefaultStationBeaconEngineering", false),
                (new Vector2i(0, 3), "DefaultStationBeaconMedical", false),
                (new Vector2i(4, 3), "DefaultStationBeaconMedical", false),
                (new Vector2i(8, 3), "DefaultStationBeaconCommand", true),
                (new Vector2i(12, 3), "DefaultStationBeaconCommand", true),
                (new Vector2i(0, 6), "DefaultStationBeaconSecurity", true),
                (new Vector2i(4, 6), "DefaultStationBeaconSecurity", true),
                (new Vector2i(8, 6), "DefaultStationBeaconEngineering", false),
                (new Vector2i(12, 6), "DefaultStationBeaconEngineering", false),
            ];

            for (var i = 0; i < layout.Length; i++)
            {
                var (pos, beaconProto, extraDistrict) = layout[i];
                apcs[i] = i == 0 ? _apc : SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(pos));
                var beacon = SEntMan.SpawnAttachedTo(beaconProto, _center.Offset(pos));
                if (extraDistrict)
                    extraDistrictBeacons.Add(beacon);
            }

            // Extra general beacons to make nearest-beacon scans non-trivial.
            foreach (var pos in new[]
                     {
                         new Vector2i(15, 0), new Vector2i(15, 2), new Vector2i(15, 4), new Vector2i(15, 6),
                     })
            {
                SEntMan.SpawnAttachedTo("DefaultStationBeacon", _center.Offset(pos));
            }
        });

        await RunTicksSync(5);
        return new PerfTopology(grid, apcs, extraDistrictBeacons.ToArray());
    }

    private static (double ElapsedMs, long AllocBytes) MeasureWork(Action action)
    {
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        action();
        sw.Stop();
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        return (sw.Elapsed.TotalMilliseconds, allocAfter - allocBefore);
    }

    private (double ElapsedMs, long AllocBytes) MeasureMonitoringBatches(EntityUid grid, EntityUid[] apcs, int batches)
    {
        void RunOnce()
        {
            var anomaly = new PowerMonitoringGridAnomalyEvent(grid);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref anomaly);
            for (var i = 0; i < apcs.Length; i++)
            {
                var load = new PowerMonitoringDeviceLoadEvent(grid, apcs[i]);
                SEntMan.EventBus.RaiseEvent(EventSource.Local, ref load);
            }
        }

        // Warmup
        for (var i = 0; i < 10; i++)
            RunOnce();

        return MeasureWork(() =>
        {
            for (var i = 0; i < batches; i++)
                RunOnce();
        });
    }

    private (double ElapsedMs, long AllocBytes) MeasureRuleUpdatesAndEui(
        MalfAiRuleSystem ruleSys,
        EuiManager euiMan,
        int ticks,
        bool dirtyEverySecond)
    {
        const float dt = 1f / 30f;

        void Run(int count)
        {
            for (var i = 0; i < count; i++)
            {
                // Simulate a 1-second cooldown boundary via the real TickAbilities dirtying path.
                if (dirtyEverySecond && _rule != null && i % 30 == 0)
                    _rule.LastCooldown = -1;
                ruleSys.Update(dt);
                euiMan.SendUpdates();
            }
        }

        // Warmup
        Run(30);

        return MeasureWork(() => Run(ticks));
    }

    private void AssertCleanMalfState(EntityUid[] apcs)
    {
        var activeMalf = 0;
        var activeQuery = SEntMan.EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (activeQuery.MoveNext(out _, out _, out _))
            activeMalf++;
        Assert.That(activeMalf, Is.Zero, "Active MalfAi rules remained after cleanup.");
        Assert.That(SEntMan.Count<MalfAiRoleComponent>(), Is.Zero, "MalfAiRoleComponent leaked.");
        Assert.That(SEntMan.Count<MalfAiLinkedComponent>(), Is.Zero, "MalfAiLinkedComponent leaked.");
        Assert.That(SEntMan.Count<MalfAiMaskedComponent>(), Is.Zero, "MalfAiMaskedComponent leaked.");
        Assert.That(SEntMan.Count<MalfAiDecoyComponent>(), Is.Zero, "MalfAiDecoyComponent leaked.");
        Assert.That(SEntMan.Count<MalfAiSpoofComponent>(), Is.Zero, "MalfAiSpoofComponent leaked.");
        Assert.That(SEntMan.Count<MalfAiLockdownComponent>(), Is.Zero, "MalfAiLockdownComponent leaked.");
        Assert.That(SEntMan.Count<MalfAiInterferenceComponent>(), Is.Zero, "MalfAiInterferenceComponent leaked.");
        Assert.That(SEntMan.Count<MalfAiBorgLinkComponent>(), Is.Zero, "MalfAiBorgLinkComponent leaked.");
        Assert.That(ActionCount(_brain), Is.Zero, "MalfAi actions leaked on brain.");
        foreach (var apc in apcs)
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(apc), Is.False);
    }

    [Test]
    public async Task MalfAiPerformanceComparableScenariosAndCleanup()
    {
        var topo = await SetupPerformanceTopology();
        var ruleSys = SEntMan.System<MalfAiRuleSystem>();
        var euiMan = Server.ResolveDependency<EuiManager>();

        // --- Scenario 1: Disabled ---
        double disabledTicksMs = 0, disabledMonMs = 0, disabledSyncMs = 0;
        long disabledTicksBytes = 0, disabledMonBytes = 0;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Config.GetCVar(ArcaneCVars.MalfAiEnabled), Is.False);
            (disabledTicksMs, disabledTicksBytes) = MeasureRuleUpdatesAndEui(ruleSys, euiMan, 150, dirtyEverySecond: false);
            (disabledMonMs, disabledMonBytes) = MeasureMonitoringBatches(topo.Grid, topo.Apcs, 100);
            AssertCleanMalfState(topo.Apcs);
        });
        await RunTicksSync(10);
        var swSync = Stopwatch.StartNew();
        await RunTicksSync(60);
        swSync.Stop();
        disabledSyncMs = swSync.Elapsed.TotalMilliseconds;

        // --- Scenario 2: Active Links (12 APCs, 4 districts, extraction-eligible, shop EUI open) ---
        await Server.WaitAssertion(() =>
        {
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _ruleId = gameRule!.Value.Owner;
            _rule = SComp<MalfAiRuleComponent>(_ruleId);
            _rule.CaptureDuration = 0.05f;
            _rule.IncomeInterval = 300f;
            _rule.TransmissionDuration = 300f;
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            _role = SComp<MalfAiRoleComponent>(_rule.Role);
            Specialize(MalfAiSpecialization.Control);
            Assert.That(_rule.Required, Is.GreaterThanOrEqualTo(3));
            _rule.RequiredFragmentCount = 3;
            _rule.PhysicalFragmentSources = false;
        });
        foreach (var apc in topo.Apcs)
        {
            await Server.WaitAssertion(() => Capture(apc));
            await RunSeconds(0.15f);
        }

        MalfAiState activeSampleState = null!;
        double unchangedMs = 0;
        long unchangedBytes = 0;
        double activeTicksMs = 0, activeGetStateMs = 0, activeMonMs = 0, activeSyncMs = 0, activeClientUiMs = 0;
        long activeTicksBytes = 0, activeGetStateBytes = 0, activeMonBytes = 0, activeClientUiBytes = 0;

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(12));
            OpenShop();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var timing = Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>();
            _role.LightsReady = timing.CurTime + TimeSpan.FromSeconds(45);
            activeSampleState = (MalfAiState) _rule.Window!.GetNewState();
            Assert.That(activeSampleState.CanExtract, Is.True);
            Assert.That(activeSampleState.Sectors, Has.Count.EqualTo(12));

            // Warmup GetNewState
            for (var i = 0; i < 5; i++)
                _rule.Window.GetNewState();

            (activeGetStateMs, activeGetStateBytes) = MeasureWork(() =>
            {
                for (var i = 0; i < 20; i++)
                    _rule.Window.GetNewState();
            });

            (activeTicksMs, activeTicksBytes) = MeasureRuleUpdatesAndEui(ruleSys, euiMan, 150, dirtyEverySecond: true);
            (activeMonMs, activeMonBytes) = MeasureMonitoringBatches(topo.Grid, topo.Apcs, 100);
        });

        await Client.WaitAssertion(() =>
        {
            var window = Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();
            for (var i = 0; i < 10; i++)
                window.UpdateState(activeSampleState);

            (unchangedMs, unchangedBytes) = MeasureWork(() =>
            {
                for (var i = 0; i < 50; i++)
                    window.UpdateState(activeSampleState);
            });

            for (var i = 0; i < 10; i++)
            {
                activeSampleState.LightsRemaining = 55 - i;
                window.UpdateState(activeSampleState);
            }

            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < 50; i++)
            {
                activeSampleState.LightsRemaining = 45 - (i % 45);
                window.UpdateState(activeSampleState);
            }
            sw.Stop();
            activeClientUiMs = sw.Elapsed.TotalMilliseconds;
            activeClientUiBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

            var lights = window.FindControl<Button>("Lights");
            var loc = Client.ResolveDependency<ILocalizationManager>();
            Assert.That(lights.Text, Is.EqualTo(loc.GetString("malf-ai-lights-cooldown",
                ("seconds", activeSampleState.LightsRemaining))));
            activeSampleState.LightsRemaining = 0;
            activeSampleState.Cpu = activeSampleState.LightsCost;
            window.UpdateState(activeSampleState);
            Assert.That(lights.Disabled, Is.False);
            activeSampleState.LightsCost++;
            window.UpdateState(activeSampleState);
            Assert.That(lights.Disabled, Is.True);
            Assert.That(lights.Text, Is.EqualTo(loc.GetString("malf-ai-lights", ("cost", activeSampleState.LightsCost))));
        });

        await RunTicksSync(10);
        swSync.Restart();
        await RunTicksSync(60);
        swSync.Stop();
        activeSyncMs = swSync.Elapsed.TotalMilliseconds;

        // --- Scenario 3: Active Links (<3 visible districts, pinned fragment eligibility survives) ---
        double twoDistTicksMs = 0, twoDistGetStateMs = 0;
        long twoDistTicksBytes = 0, twoDistGetStateBytes = 0;
        await Server.WaitAssertion(() =>
        {
            var pinnedDistricts = _rule.FragmentDistricts.ToDictionary();
            Assert.That(pinnedDistricts.Values.Select(district => district.Id).Distinct().Count(),
                Is.GreaterThanOrEqualTo(3));
            foreach (var beacon in topo.ExtraDistrictBeacons)
            {
                var comp = SComp<NavMapBeaconComponent>(beacon);
                SEntMan.EventBus.RaiseLocalEvent(beacon,
                    new NavMapBeaconConfigureBuiMessage(comp.Text ?? string.Empty, false, comp.Color) { Actor = _brain });
            }

            var state = (MalfAiState) _rule.Window!.GetNewState();
            Assert.That(state.CanExtract, Is.True,
                "Crew must disconnect physical sources, not deny the only objective by hiding map labels.");
            Assert.That(_rule.FragmentDistricts, Is.EquivalentTo(pinnedDistricts));

            for (var i = 0; i < 5; i++)
                _rule.Window.GetNewState();

            (twoDistGetStateMs, twoDistGetStateBytes) = MeasureWork(() =>
            {
                for (var i = 0; i < 20; i++)
                    _rule.Window.GetNewState();
            });

            (twoDistTicksMs, twoDistTicksBytes) = MeasureRuleUpdatesAndEui(ruleSys, euiMan, 150, dirtyEverySecond: true);

            // Restore beacons for Finale scenario.
            foreach (var beacon in topo.ExtraDistrictBeacons)
            {
                var comp = SComp<NavMapBeaconComponent>(beacon);
                SEntMan.EventBus.RaiseLocalEvent(beacon,
                    new NavMapBeaconConfigureBuiMessage(comp.Text ?? string.Empty, true, comp.Color) { Actor = _brain });
            }
        });

        // --- Scenario 4: Finale (Transmission and blackout active, 12 links, shop EUI open) ---
        MalfAiState finaleSampleState = null!;
        double finaleTicksMs = 0, finaleGetStateMs = 0, finaleMonMs = 0, finaleSyncMs = 0, finaleClientUiMs = 0;
        long finaleTicksBytes = 0, finaleGetStateBytes = 0, finaleMonBytes = 0, finaleClientUiBytes = 0;

        await Server.WaitAssertion(() =>
        {
            StartFinale();
            Assert.That(_rule.Finalizing, Is.True);
            finaleSampleState = (MalfAiState) _rule.Window!.GetNewState();
            Assert.That(finaleSampleState.Finalizing, Is.True);

            for (var i = 0; i < 5; i++)
                _rule.Window.GetNewState();

            (finaleGetStateMs, finaleGetStateBytes) = MeasureWork(() =>
            {
                for (var i = 0; i < 20; i++)
                    _rule.Window.GetNewState();
            });

            (finaleTicksMs, finaleTicksBytes) = MeasureRuleUpdatesAndEui(ruleSys, euiMan, 150, dirtyEverySecond: false);
            (finaleMonMs, finaleMonBytes) = MeasureMonitoringBatches(topo.Grid, topo.Apcs, 100);
        });

        await Client.WaitAssertion(() =>
        {
            var window = Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();
            for (var i = 0; i < 10; i++)
                window.UpdateState(finaleSampleState);

            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < 50; i++)
            {
                finaleSampleState.HoldRemaining = 290 - i;
                window.UpdateState(finaleSampleState);
            }
            sw.Stop();
            finaleClientUiMs = sw.Elapsed.TotalMilliseconds;
            finaleClientUiBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        });

        await RunTicksSync(10);
        swSync.Restart();
        await RunTicksSync(60);
        swSync.Stop();
        finaleSyncMs = swSync.Elapsed.TotalMilliseconds;

        // --- Scenario 5: Cleanup across 5 repeated start/stop cycles ---
        double totalCleanupMs = 0;
        long totalCleanupBytes = 0;
        const int cleanupCycles = 5;

        for (var cycle = 0; cycle < cleanupCycles; cycle++)
        {
            if (cycle > 0)
            {
                await Server.WaitAssertion(() =>
                {
                    Config.SetCVar(ArcaneCVars.MalfAiEnabled, true);
                    Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
                    _ruleId = gameRule!.Value.Owner;
                    _rule = SComp<MalfAiRuleComponent>(_ruleId);
                    _rule.CaptureDuration = 0.05f;
                    _rule.IncomeInterval = 300f;
                    _rule.TransmissionDuration = 300f;
                });
                await RunTicksSync(4);
                await Server.WaitAssertion(() =>
                {
                    _role = SComp<MalfAiRoleComponent>(_rule.Role);
                    Specialize(MalfAiSpecialization.Control);
                });
                for (var i = 0; i < 6; i++)
                {
                    await Server.WaitAssertion(() => Capture(topo.Apcs[i]));
                    await RunSeconds(0.15f);
                }
                await Server.WaitAssertion(() =>
                {
                    OpenShop();
                    StartFinale();
                });
                await RunTicksSync(3);
            }

            await Server.WaitAssertion(() =>
            {
                var (ms, bytes) = MeasureWork(() => Config.SetCVar(ArcaneCVars.MalfAiEnabled, false));
                totalCleanupMs += ms;
                totalCleanupBytes += bytes;

                Assert.That(_rule.Links, Is.Empty);
                Assert.That(_rule.FinaleLinks, Is.Empty);
                Assert.That(_rule.Fragments, Is.Empty);
                Assert.That(_rule.Sectors, Is.Empty);
                Assert.That(_rule.Lights, Is.Empty);
                Assert.That(_rule.Doors, Is.Empty);
                Assert.That(_rule.Interference, Is.Empty);
                Assert.That(_rule.ProtectedUntil, Is.Empty);
                Assert.That(_rule.Window, Is.Null);
                AssertCleanMalfState(topo.Apcs);
            });
            await RunTicksSync(5);
            await Client.WaitAssertion(() =>
                Assert.That(Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>(), Is.Empty));
        }

        TestContext.Progress.WriteLine(
            $"[MalfAiPerf] Disabled:    150t={disabledTicksMs:F2}ms ({disabledTicksBytes:N0}B) | Mon100={disabledMonMs:F2}ms ({disabledMonBytes:N0}B) | Sync60={disabledSyncMs:F2}ms");
        TestContext.Progress.WriteLine(
            $"[MalfAiPerf] ActiveLinks: 150t={activeTicksMs:F2}ms ({activeTicksBytes:N0}B) | GetState20={activeGetStateMs:F2}ms ({activeGetStateBytes:N0}B) | ClientUI50={activeClientUiMs:F2}ms ({activeClientUiBytes:N0}B) | Unchanged50={unchangedMs:F2}ms ({unchangedBytes:N0}B) | Mon100={activeMonMs:F2}ms ({activeMonBytes:N0}B) | Sync60={activeSyncMs:F2}ms");
        TestContext.Progress.WriteLine(
            $"[MalfAiPerf] PinnedDst:   150t={twoDistTicksMs:F2}ms ({twoDistTicksBytes:N0}B) | GetState20={twoDistGetStateMs:F2}ms ({twoDistGetStateBytes:N0}B)");
        TestContext.Progress.WriteLine(
            $"[MalfAiPerf] Finale:      150t={finaleTicksMs:F2}ms ({finaleTicksBytes:N0}B) | GetState20={finaleGetStateMs:F2}ms ({finaleGetStateBytes:N0}B) | ClientUI50={finaleClientUiMs:F2}ms ({finaleClientUiBytes:N0}B) | Mon100={finaleMonMs:F2}ms ({finaleMonBytes:N0}B) | Sync60={finaleSyncMs:F2}ms");
        TestContext.Progress.WriteLine(
            $"[MalfAiPerf] Cleanup x{cleanupCycles}:  total={totalCleanupMs:F2}ms ({totalCleanupBytes:N0}B), avg={totalCleanupMs / cleanupCycles:F2}ms ({totalCleanupBytes / cleanupCycles:N0}B)");
    }
}
