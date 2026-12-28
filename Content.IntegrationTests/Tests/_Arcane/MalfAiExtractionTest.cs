#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Pinpointer;
using Content.Server.Power.EntitySystems;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Pinpointer;
using Content.Shared.Power.EntitySystems;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private async Task<(EntityUid[] Apcs, EntityUid FirstBeacon)> StartExtractionNetwork(
        int count = 3,
        int required = 3,
        bool beacons = true)
    {
        await StartNetwork();
        var apcs = new EntityUid[count];
        EntityUid firstBeacon = default;
        await Server.WaitAssertion(() =>
        {
            _rule.Required = required;
            _rule.RequiredFragmentCount = 3;
            _rule.PhysicalFragmentSources = false;
            _rule.IncomeInterval = 300;
            OpenShop();
            _rule.Window!.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));

            // A second engineering APC can replace the first, but cannot supply another district.
            string[] areas =
            [
                "DefaultStationBeaconEngineering",
                "DefaultStationBeaconMedical",
                "DefaultStationBeaconCommand",
                "DefaultStationBeaconEngineering",
                "DefaultStationBeaconSecurity",
            ];
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;
            for (var i = 0; i < count; i++)
            {
                if (i > 3)
                    maps.SetTile(grid, new Vector2i(i, 0), tile);
                apcs[i] = i == 0 ? _apc : SpawnInSector("APCBasic", i);
                if (!beacons)
                    continue;

                var beacon = SpawnInSector(areas[i], i);
                if (i == 0)
                    firstBeacon = beacon;
            }
        });
        await RunTicksSync(5);
        foreach (var apc in apcs)
        {
            await Server.WaitAssertion(() => Capture(apc));
            await RunSeconds(0.5f);
        }
        await Server.WaitAssertion(() => Assert.That(_rule.Links.Keys, Is.EquivalentTo(apcs)));
        return (apcs, firstBeacon);
    }

    private MalfAiSector FragmentSector(EntityUid apc) =>
        DeceptionState().Sectors.Single(s => s.Apc == SEntMan.GetNetEntity(apc));

    private void Collect(EntityUid apc) =>
        _rule.Window!.HandleMessage(new MalfAiCollectMessage(SEntMan.GetNetEntity(apc)));

    private void SelectKey(EntityUid apc, bool selected) =>
        _rule.Window!.HandleMessage(new MalfAiSelectMessage(SEntMan.GetNetEntity(apc), selected));

    private void Transmit() => _rule.Window!.HandleMessage(new MalfAiTransmitMessage(DeceptionState().GetFinaleTargets()));

    private MalfAiWindow RouteWindow =>
        Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();

    private void AssertRetryButtons(MalfAiRoute route)
    {
        var window = RouteWindow;
        SelectShopTab(window, ShopTab.Finale);
        var transmit = window.FindControl<Button>("StartTransmissionButton");
        Assert.That(transmit.Visible, Is.True);
        Assert.That(window.FindControl<Button>("CollectFragmentButton").Visible, Is.True);
    }

    [Test]
    public async Task RouteWindowCancelsOriginalSectorAfterReselectionAndSendsTransmission()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 4);
        MalfAiSector source = default;
        await Server.WaitAssertion(() => source = DeceptionState().Sectors[1]);
        OptionButton sectors = null!;
        Button collect = null!, transmit = null!;
        await Client.WaitAssertion(() =>
        {
            var window = RouteWindow;
            SelectShopTab(window, ShopTab.Finale);
            sectors = window.FindControl<OptionButton>("SectorSelection");
            collect = window.FindControl<Button>("CollectFragmentButton");
            transmit = window.FindControl<Button>("StartTransmissionButton");
            Assert.That(sectors.SelectedId, Is.Zero);
            Assert.That(transmit.Disabled, Is.True);
        });
        await PickSector(1);
        await ClickButton(collect);
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(DeceptionState().Collecting, Is.EqualTo(source.Apc)));
        await PickSector(2);
        await Client.WaitAssertion(() =>
        {
            var loc = Client.ResolveDependency<ILocalizationManager>();
            var culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            var hint = RouteWindow.FindControl<RichTextLabel>("CollectHint");
            string? previous = null;
            try
            {
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(sectors.SelectedId, Is.EqualTo(2));
                    Assert.That(RouteWindow.FindControl<TabContainer>("SectionTabs").CurrentTab, Is.EqualTo(2));
                    CheckShopLayout(RouteWindow, collect);
                    Assert.That(collect.Text,
                        Is.EqualTo(loc.GetString("malf-ai-route-ui-collect-cancel-other", ("seconds", 10))));
                    Assert.That(hint.Text, Is.EqualTo(loc.GetString("malf-ai-route-ui-collect-hint-active-other",
                        ("sector", source.DisplayName()), ("seconds", 10), ("count", 0), ("requiredFragments", 3))));
                    Assert.That(hint.Text, Is.Not.EqualTo(previous));
                    previous = hint.Text;
                }
            }
            finally
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
            }
        });
        await ClickButton(collect);
        await RunTicksSync(5);
        EntityUid extra = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Collecting, Is.Null);
            Assert.That(DeceptionState().Fragments, Is.Zero);
            _rule.FragmentDuration = 1;
            SelectKey(_apc, false);

            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            maps.SetTile(grid, new Vector2i(4, 0), maps.GetTileRef(grid, _center).Tile);
            extra = SpawnInSector("APCBasic", 4);
        });
        await CollectFragments(_apc, apcs[1], apcs[2]);
        var remaining = 0;
        await Server.WaitAssertion(() =>
        {
            _rule.CaptureDuration = 15;
            Capture(extra);
            var state = DeceptionState();
            Assert.That(_rule.Target, Is.EqualTo(extra));
            Assert.That(state.Fragments, Is.EqualTo(3));
            Assert.That(state.FinaleCount, Is.EqualTo(state.Required));
            Assert.That(FragmentSector(_apc).Selected, Is.False);
            remaining = state.CaptureRemaining;
            Assert.That(remaining, Is.Positive);
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var loc = Client.ResolveDependency<ILocalizationManager>();
            Assert.That(RouteWindow.FindControl<RichTextLabel>("Capture").Text,
                Is.EqualTo(loc.GetString("malf-ai-capturing", ("seconds", remaining))));
            Assert.That(transmit.Disabled, Is.True);
            Assert.That(RouteWindow.FindControl<RichTextLabel>("RouteHint").Text,
                Is.EqualTo(loc.GetString("malf-ai-route-ui-reason-fragment-keys", ("count", 2), ("requiredFragments", 3))));
        });
        await Server.WaitAssertion(() =>
        {
            Capture(extra);
            Assert.That(_rule.Target, Is.Null);
            Assert.That(DeceptionState().CanTransmit, Is.False);
            SEntMan.System<SharedPowerReceiverSystem>().SetPowerDisabled(_camera, true);
            SelectKey(_apc, true);
            Assert.That(DeceptionState().CanTransmit, Is.True);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(DeceptionState().CanExtract, Is.False));
        await Client.WaitAssertion(() =>
        {
            Assert.That((transmit.Visible, transmit.Disabled), Is.EqualTo((true, false)));
            var loc = Client.ResolveDependency<ILocalizationManager>();
            Assert.That(RouteWindow.FindControl<RichTextLabel>("RouteHint").Text,
                Is.EqualTo(loc.GetString("malf-ai-route-ui-ready-extraction", ("seconds", 150))));
        });
        await ClickButton(transmit);
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Route, Is.EqualTo(MalfAiRoute.Undecided));
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(DeceptionState().Fragments, Is.EqualTo(3));
        });
        Button launch = null!, cancel = null!;
        await Client.WaitAssertion(() =>
        {
            launch = RouteWindow.FindControl<Button>("ConfirmLaunch");
            cancel = RouteWindow.FindControl<Button>("CancelLaunch");
            CheckShopLayout(RouteWindow, launch);
            Assert.That(transmit.VisibleInTree, Is.False);
            Assert.That(launch.Text, Is.EqualTo(Client.ResolveDependency<ILocalizationManager>()
                .GetString("malf-ai-ui-launch-transmission")));
        });
        await ClickButton(cancel);
        await ClickButton(transmit);
        await ClickButton(launch);
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Route, Is.EqualTo(MalfAiRoute.Extraction));
            Assert.That(_rule.Finalizing, Is.True);
        });

        async Task PickSector(int index)
        {
            Button item = null!;
            await Client.WaitAssertion(() =>
                item = Descendants(sectors.OptionsScroll).OfType<Button>().ElementAt(index));
            await ClickButton(sectors);
            await ClickButton(item);
            await Client.WaitAssertion(() =>
            {
                Assert.That(sectors.SelectedId, Is.EqualTo(index));
                Assert.That(collect.Disabled, Is.False);
            });
        }

        static IEnumerable<Control> Descendants(Control root) =>
            root.Children.SelectMany(child => Descendants(child).Prepend(child));
    }

    private async Task CollectFragments(params EntityUid[] sources)
    {
        foreach (var source in sources)
        {
            var before = 0;
            await Server.WaitAssertion(() =>
            {
                before = DeceptionState().Fragments;
                Assert.That(FragmentSector(source).CanCollect, Is.True);
                Collect(source);
                Assert.That(DeceptionState().Collecting, Is.EqualTo(SEntMan.GetNetEntity(source)));
            });
            await RunSeconds(_rule.FragmentDuration + 0.25f);
            await Server.WaitAssertion(() =>
            {
                var state = DeceptionState();
                Assert.That(state.Collecting, Is.Null);
                Assert.That(state.Fragments, Is.EqualTo(before + 1));
                Assert.That(FragmentSector(source).Fragment, Is.True);
                Assert.That(FragmentSector(source).CanCollect, Is.False);
            });
        }
    }

    private void RenameSourceBeacon(EntityUid beacon)
    {
        const string label = "Custom district";
        var message = new NavMapBeaconConfigureBuiMessage(label, true, Color.White) { Actor = _brain };
        SEntMan.EventBus.RaiseLocalEvent(beacon, message);
        Assert.That(SComp<NavMapBeaconComponent>(beacon).Text, Is.EqualTo(label));
    }

    [Test]
    public async Task AssignedDistrictsRemainCollectibleAfterBeaconRenameAndRemoval()
    {
        await StartStation();
        EntityUid second = default, third = default, removable = default, renamed = default;
        await Server.WaitAssertion(() =>
        {
            renamed = SpawnAtCenter("DefaultStationBeaconEngineering");
            second = SpawnInSector("APCBasic", 1);
            removable = SpawnInSector("DefaultStationBeaconMedical", 1);
            third = SpawnInSector("APCBasic", 2);
            SpawnInSector("DefaultStationBeaconCommand", 2);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Config.SetCVar(Content.Arcane.Common.CCVar.ArcaneCVars.MalfAiEnabled, true);
            Assert.That(Ticker.StartGameRule(Rule, out var gameRule), Is.True);
            _rule = SComp<MalfAiRuleComponent>(gameRule!.Value.Owner);
            _rule.CaptureDuration = 0.1f;
            _rule.FragmentDuration = 1;
            _rule.TransmissionDuration = 1;
        });
        await RunTicksSync(5);
        var apcs = new[] { _apc, second, third };
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Required, Is.EqualTo(3));
            Assert.That(_rule.RequiredFragmentCount, Is.EqualTo(3));
            Assert.That(_rule.PhysicalFragmentSources, Is.False);
            Assert.That(_rule.FragmentDistricts.Keys, Is.EquivalentTo(apcs));
            Assert.That(_rule.FragmentDistricts.Values.Select(district => district.Id).Distinct().Count(), Is.EqualTo(3));
            _role = SComp<MalfAiRoleComponent>(_rule.Role);
            Specialize(MalfAiSpecialization.Control);
            OpenShop();
        });
        foreach (var apc in apcs)
        {
            await Server.WaitAssertion(() => Capture(apc));
            await RunSeconds(0.5f);
        }
        await Server.WaitAssertion(() =>
        {
            RenameSourceBeacon(renamed);
            SEntMan.DeleteEntity(removable);
            Assert.That(DeceptionState().CanExtract, Is.True);
            Assert.That(FragmentSector(_apc).Beacon, Is.EqualTo(_rule.FragmentDistricts[_apc].Name));
        });
        await CollectFragments(apcs);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().CanTransmit, Is.True);
            Assert.That(DeceptionState().RequiredFragmentCount, Is.EqualTo(3));
            Transmit();
            Assert.That(_rule.Finalizing, Is.True);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => AssertVictory(MalfAiRoute.Extraction));
    }

    [TestCase(2, true)]
    [TestCase(3, false)]
    [TestCase(3, true)]
    public async Task ExtractionRequiresQuotaAndThreeStockDistricts(int required, bool beacons)
    {
        var (apcs, firstBeacon) = await StartExtractionNetwork(required: required, beacons: beacons);
        if (!beacons)
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(DeceptionState().CanExtract, Is.False);
                Collect(_apc);
                Assert.That(DeceptionState().Collecting, Is.Null);
                SpawnAtCenter("DefaultStationBeaconEngineering");
                SpawnInSector("DefaultStationBeaconMedical", 1);
                SpawnInSector("DefaultStationBeaconEngineering", 2);
            });
            await RunTicksSync(3);
        }
        await Server.WaitAssertion(() =>
        {
            if (required == 3 && beacons)
            {
                Assert.That(DeceptionState().CanExtract, Is.True);
                RenameSourceBeacon(firstBeacon);
            }
            Assert.That(DeceptionState().CanExtract, Is.False);
            Assert.That(DeceptionState().Sectors.Any(s => s.CanCollect), Is.False);
            Collect(apcs[1]);
            Transmit();
            var state = DeceptionState();
            Assert.That(state.Collecting, Is.Null);
            Assert.That(state.Finalizing, Is.False);
            Assert.That(state.Route, Is.EqualTo(MalfAiRoute.Undecided));
            _rule.Window!.HandleMessage(new MalfAiStartMessage(state.GetFinaleTargets()));
            Assert.That(DeceptionState().Route, Is.EqualTo(MalfAiRoute.Undecided));
            Assert.That(_rule.Finalizing, Is.False, "The removed takeover route cannot bypass collection.");
        });
    }

    [Test]
    public async Task CollectionNeedsContinuousVisionAccessAndAnIdleCaptureChannel()
    {
        var (apcs, _) = await StartExtractionNetwork();
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        var access = SEntMan.System<AccessReaderSystem>();
        EntityUid extra = default;
        await Server.WaitAssertion(() =>
        {
            extra = SpawnInSector("APCBasic", 3);
            Assert.That(DeceptionState().FragmentDuration, Is.EqualTo(10));
            Collect(_apc);
            Assert.That(DeceptionState().Collecting, Is.EqualTo(_netApc));
            Assert.That(DeceptionState().FragmentRemaining, Is.EqualTo(10));
        });
        await RunSeconds(2.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().FragmentRemaining, Is.EqualTo(8));
            Capture(extra);
            Assert.That(_rule.Target, Is.Null);
            Collect(apcs[1]);
            Assert.That(DeceptionState().Collecting, Is.EqualTo(_netApc));
            Collect(_apc);
            AssertIdle();
            Capture(extra);
            Assert.That(_rule.Target, Is.EqualTo(extra));
            Collect(_apc);
            AssertIdle();
            Assert.That(_rule.Target, Is.EqualTo(extra));
            Capture(extra);
            Assert.That(_rule.Target, Is.Null);
            Collect(_apc);
            Assert.That(DeceptionState().FragmentRemaining, Is.EqualTo(10));
        });
        await RunSeconds(3);
        await Server.WaitAssertion(() => power.SetPowerDisabled(_camera, true));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertIdle();
            Collect(_apc);
            AssertIdle();
            power.SetPowerDisabled(_camera, false);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Collect(_apc);
            Assert.That(DeceptionState().Collecting, Is.EqualTo(_netApc));
            access.SetDenyTags((_apc, SComp<AccessReaderComponent>(_apc)), ["Engineering"]);
        });
        await RunSeconds(10.25f);
        await Server.WaitAssertion(() =>
        {
            AssertIdle();
            Collect(_apc);
            AssertIdle();
            access.ClearDenyTags((_apc, SComp<AccessReaderComponent>(_apc)));
            Collect(_apc);
        });
        await RunSeconds(9.75f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Fragments, Is.Zero);
            Assert.That(DeceptionState().Collecting, Is.EqualTo(_netApc));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Fragments, Is.EqualTo(1));
            Assert.That(FragmentSector(_apc).Fragment, Is.True);
        });

        void AssertIdle()
        {
            var state = DeceptionState();
            Assert.That(state.Collecting, Is.Null);
            Assert.That(state.Fragments, Is.Zero);
            Assert.That(state.Route, Is.EqualTo(MalfAiRoute.Undecided));
        }
    }

    [Test]
    public async Task PassingShuttleBeaconCannotInvalidateStationFragments()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 4, beacons: false);
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1;
            SpawnInSector("DefaultStationBeaconEngineering", 1);
            SpawnInSector("DefaultStationBeaconMedical", 2);
            SpawnInSector("DefaultStationBeaconCommand", 3);
        });
        await CollectFragments(_apc, apcs[2], apcs[3]);

        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().CanTransmit, Is.True);
            var xform = SComp<TransformComponent>(_apc);
            var maps = SEntMan.System<SharedMapSystem>();
            var transforms = SEntMan.System<SharedTransformSystem>();
            var grid = xform.GridUid!.Value;
            var tile = maps.GetTileRef(grid, SComp<MapGridComponent>(grid), Vector2i.Zero).Tile;
            var shuttle = maps.CreateGridEntity(xform.MapID);
            transforms.SetWorldPosition(shuttle.Owner, transforms.GetWorldPosition(_apc) - new Vector2(1.25f, 0.5f));
            maps.SetTile(shuttle, Vector2i.Zero, tile);
            var visitor = SEntMan.SpawnAttachedTo("DefaultStationBeaconSecurity",
                new EntityCoordinates(shuttle.Owner, new Vector2(0.5f, 0.5f)));

            // Other callers intentionally still see the nearest beacon on the whole map.
            Assert.That(SEntMan.System<NavMapSystem>().TryGetNearestBeacon(_apc, out var nearest, out _), Is.True);
            Assert.That(nearest!.Value.Owner, Is.EqualTo(visitor));
            Assert.That(DeceptionState().CanTransmit, Is.True);
        });
        await RunSeconds(1.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Fragments, Is.EqualTo(3));
            Transmit();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.Route, Is.EqualTo(MalfAiRoute.Extraction));
        });
    }

    [Test]
    public async Task LosingOneSourceOnlyInvalidatesItsDistrictAndAllowsReplacement()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 4);
        await Server.WaitAssertion(() => _rule.FragmentDuration = 1);
        await CollectFragments(_apc, apcs[1]);
        await Server.WaitAssertion(() =>
        {
            Assert.That(FragmentSector(apcs[3]).CanCollect, Is.False);
            Collect(apcs[3]);
            Assert.That(DeceptionState().Collecting, Is.Null);
            Collect(_apc);
            Assert.That(DeceptionState().Collecting, Is.Null);
            Transmit();
            Assert.That(_rule.Finalizing, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Fragments, Is.EqualTo(1));
            Assert.That(FragmentSector(apcs[1]).Fragment, Is.True);
            Collect(apcs[3]);
            Assert.That(DeceptionState().Collecting, Is.EqualTo(SEntMan.GetNetEntity(apcs[3])));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(apcs[3]);
        });
        await RunSeconds(1.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Collecting, Is.Null);
            Assert.That(DeceptionState().CanExtract, Is.False);
            Assert.That(DeceptionState().Fragments, Is.EqualTo(1));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(apcs[3]);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() => Capture(apcs[3]));
        await RunSeconds(0.5f);
        await CollectFragments(apcs[3], apcs[2]);
        await Server.WaitAssertion(() => Assert.That(DeceptionState().CanTransmit, Is.True));
    }

    [Test]
    public async Task StaleFinaleTargetsDoNotCommitTransmission()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 5);
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1;
            SelectKey(apcs[4], false);
        });
        await CollectFragments(_apc, apcs[1], apcs[2]);
        NetEntity[] confirmed = [];
        await Server.WaitAssertion(() =>
        {
            confirmed = DeceptionState().GetFinaleTargets();
            Assert.That(confirmed, Has.Length.EqualTo(4));
            SelectKey(apcs[3], false);
            SelectKey(apcs[4], true);
            Assert.That(DeceptionState().FinaleCount, Is.EqualTo(4));
            RejectStaleLaunch();
            SelectKey(apcs[4], false);
            SelectKey(apcs[3], true);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(apcs[3]);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().FinaleCount, Is.EqualTo(3));
            RejectStaleLaunch();
            Transmit();
            Assert.That(_rule.Route, Is.EqualTo(MalfAiRoute.Extraction));
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.Fragments, Has.Count.EqualTo(3));
        });

        void RejectStaleLaunch()
        {
            var before = DeceptionState();
            Assert.That(before.CanTransmit, Is.True);
            _rule.Window!.HandleMessage(new MalfAiStartMessage(confirmed));
            _rule.Window.HandleMessage(new MalfAiTransmitMessage(confirmed));
            var after = DeceptionState();
            Assert.That(after.Route, Is.EqualTo(MalfAiRoute.Undecided));
            Assert.That(after.Finalizing, Is.False);
            Assert.That(after.Fragments, Is.EqualTo(3));
            Assert.That(after.Cpu, Is.EqualTo(before.Cpu));
            Assert.That(after.GetFinaleTargets(), Is.EquivalentTo(before.GetFinaleTargets()));
        }
    }

    [Test]
    public async Task LegacyTakeoverCannotDiscardPreparationAndTransmissionResetsOnTransfer()
    {
        var (apcs, _) = await StartExtractionNetwork();
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1;
            _rule.FinaleRetry = TimeSpan.Zero;
        });
        await CollectFragments(_apc);
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.HandleMessage(new MalfAiStartMessage(DeceptionState().GetFinaleTargets()));
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(DeceptionState().Fragments, Is.EqualTo(1));
            Assert.That(DeceptionState().Route, Is.EqualTo(MalfAiRoute.Undecided));
        });
        await CollectFragments(apcs[1], apcs[2]);
        await Server.WaitAssertion(() =>
        {
            Transmit();
            Assert.That(DeceptionState().Route, Is.EqualTo(MalfAiRoute.Extraction));
            Assert.That(_rule.Finalizing, Is.True);
            Remove(_brain);
            Insert(SpawnAtCenter("Intellicard"));
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Aborts, Is.EqualTo(1));
            Assert.That(_rule.Route, Is.EqualTo(MalfAiRoute.Extraction));
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Remove(_brain);
            Insert(_core);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(OpenShop);
        foreach (var apc in apcs)
        {
            await Server.WaitAssertion(() => Capture(apc));
            await RunSeconds(0.5f);
        }
        await Client.WaitAssertion(() => AssertRetryButtons(MalfAiRoute.Extraction));
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().Route, Is.EqualTo(MalfAiRoute.Extraction));
            _rule.Window!.HandleMessage(new MalfAiStartMessage(DeceptionState().GetFinaleTargets()));
            Assert.That(_rule.Finalizing, Is.False);
            Transmit();
            Assert.That(_rule.Finalizing, Is.False, "Carding lost the prepared fragments.");
        });
        await CollectFragments(apcs);
        await Server.WaitAssertion(() =>
        {
            Transmit();
            Assert.That(_rule.Finalizing, Is.True);
        });
    }

    [Test]
    public async Task TransmissionNeedsAllThreeSourcesAtLaunchAndSurvivesTwoKeyLosses()
    {
        var (apcs, beacon) = await StartExtractionNetwork(count: 5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().TransmissionDuration, Is.EqualTo(150));
            _rule.FragmentDuration = 1;
        });
        await CollectFragments(_apc, apcs[1], apcs[2]);
        await Server.WaitAssertion(() =>
        {
            SelectKey(_apc, false);
            Assert.That(DeceptionState().FinaleCount, Is.EqualTo(4));
            Assert.That(DeceptionState().CanTransmit, Is.False);
            Transmit();
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(DeceptionState().Route, Is.EqualTo(MalfAiRoute.Undecided));
            Assert.That(DeceptionState().Fragments, Is.EqualTo(3));
            SelectKey(_apc, true);
            Assert.That(DeceptionState().CanTransmit, Is.True);
        });
        await RunUntilSynced();
        var cursor = await GetChatCursorAsync();
        await Server.WaitAssertion(() =>
        {
            Transmit();
            var state = DeceptionState();
            Assert.That(state.Route, Is.EqualTo(MalfAiRoute.Extraction));
            Assert.That(state.Finalizing, Is.True);
            Assert.That(state.FinaleCount, Is.EqualTo(5));
            Assert.That(state.HoldRemaining, Is.EqualTo(150));
            RenameSourceBeacon(beacon);
        });
        await RunUntilSynced();
        var start = await ReadRadioMessagesAsync(cursor);
        await RunSeconds(1.25f);
        await Server.WaitAssertion(() =>
        {
            var opening = Loc.GetString("malf-ai-transmission-start", ("seconds", 150f), ("needed", 3));
            Assert.That(start.Messages.Single(), Does.Contain(opening)
                .And.Contain(Loc.GetString("station-beacon-engineering"))
                .And.Contain(Loc.GetString("station-beacon-medical"))
                .And.Contain(Loc.GetString("station-beacon-command")));
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.Held, Is.GreaterThan(1f));
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(5));
            var power = SEntMan.System<ApcSystem>();
            power.ApcToggleBreaker(_apc);
            power.ApcToggleBreaker(apcs[1]);
        });
        await RunSeconds(46.75f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(3));
            Assert.That(_rule.FinaleStage, Is.Zero);
            Assert.That(_rule.Held, Is.GreaterThan(47f));
            var held = _rule.Held;
            Transmit();
            _rule.Window!.HandleMessage(new MalfAiStartMessage(DeceptionState().GetFinaleTargets()));
            Assert.That(_rule.Held, Is.EqualTo(held));
            Assert.That(_rule.Route, Is.EqualTo(MalfAiRoute.Extraction));
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() => Assert.That(_rule.FinaleStage, Is.EqualTo(1)));
        await RunSeconds(46);
        await Server.WaitAssertion(() => Assert.That(_rule.FinaleStage, Is.EqualTo(1)));
        await RunSeconds(4);
        await Server.WaitAssertion(() => Assert.That(_rule.FinaleStage, Is.EqualTo(2)));
        await RunSeconds(46);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Assert.That(_role.Completed, Is.False);
            Assert.That(DeceptionState().HoldRemaining, Is.EqualTo((int) MathF.Ceiling(150f - _rule.Held)));
        });
        await RunSeconds(3);
        await RunUntilSynced();
        var updates = await ReadRadioMessagesAsync(start.NextCursor);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Aborts, Is.Zero);
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(DeceptionState().HoldRemaining, Is.Zero);
            foreach (var seconds in new[] { 100, 50 })
            {
                var hint = Loc.GetString("malf-ai-transmission-update", ("needed", 1), ("seconds", seconds));
                Assert.That(updates.Messages.Count(m => m.Contains(hint)), Is.EqualTo(1));
            }
            Assert.That(updates.Messages, Does.Contain(Loc.GetString("malf-ai-transmission-success")));
            EndRoundWithReport();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            AssertReportedOutcome(MalfAiOutcome.Won, MalfAiRoute.Extraction);
            Ticker.RestartRound();
            Ticker.PauseStart();
        });
        await RunTicksSync(15);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.IsGameRuleAdded<MalfAiRuleComponent>(), Is.False);
            Assert.That(SEntMan.EntityQuery<MalfAiRoleComponent>().Any(), Is.False);
        });
    }

    [Test]
    public async Task TransmissionWithoutReservesMustReplaceSourceAndRestartFullCountdown()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 4);
        await Server.WaitAssertion(() =>
        {
            _rule.FragmentDuration = 1;
            _rule.TransmissionDuration = 4;
            _rule.FinaleRetry = TimeSpan.FromSeconds(3);
            SelectKey(apcs[3], false);
        });
        await CollectFragments(_apc, apcs[1], apcs[2]);
        await Server.WaitAssertion(() =>
        {
            Transmit();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(3));
        });
        await RunSeconds(2.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Held, Is.GreaterThan(2f));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var state = DeceptionState();
            Assert.That(state.Route, Is.EqualTo(MalfAiRoute.Extraction));
            Assert.That(state.Finalizing, Is.False);
            Assert.That(state.Fragments, Is.EqualTo(2));
            Assert.That(state.HoldRemaining, Is.EqualTo(4));
            Assert.That(_rule.Aborts, Is.EqualTo(1));
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            SelectKey(apcs[3], true);
        });
        await CollectFragments(apcs[3]);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().RetryRemaining, Is.Positive);
            Transmit();
            Assert.That(_rule.Finalizing, Is.False);
        });
        await RunSeconds(2);
        await Client.WaitAssertion(() => AssertRetryButtons(MalfAiRoute.Extraction));
        await Server.WaitAssertion(() =>
        {
            Assert.That(DeceptionState().CanTransmit, Is.True);
            _rule.Window!.HandleMessage(new MalfAiStartMessage(DeceptionState().GetFinaleTargets()));
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(DeceptionState().Fragments, Is.EqualTo(3));
            Transmit();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.Held, Is.Zero);
        });
        await RunSeconds(3.75f);
        await Server.WaitAssertion(() => Assert.That(_role.Completed, Is.False));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Aborts, Is.EqualTo(1));
            AssertVictory(MalfAiRoute.Extraction);
        });
    }
}
