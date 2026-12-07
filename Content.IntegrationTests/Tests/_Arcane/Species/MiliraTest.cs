using System.Linq;
using Content.Arcane.Shared.Flight;
using Content.Arcane.Shared.Sprinting;
using Content.Client.Actions;
using Content.Client.Inventory;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Actions;
using Content.Shared.Body;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Content.Shared.StatusEffectNew;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane.Species;

public sealed class MiliraTest : InteractionTest
{
    protected override string PlayerPrototype => "MobMilira";

    [TestCase("MiliraHalo", "nimbus_base", "ClothingHeadHatBeret")]
    [TestCase("MiliraHaloColor", "nimbus_color", "ClothingHeadHelmetBasic")]
    public async Task HaloRendersAboveHeadgear(string marking, string state, string headgear)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedVisualBodySystem>().ApplyMarkings(SPlayer, new()
            {
                ["Head"] = new() { [HumanoidVisualLayers.HeadTop] = [new Marking(marking, [Color.White])] },
            });
        });
        await RunUntilSynced();

        await PlaceInHands(headgear, enableToggleable: false);
        await UseInHand();
        await RunUntilSynced();

        await Client.WaitAssertion(() =>
        {
            var sprite = CEntMan.System<SpriteSystem>();
            var target = (CPlayer, CComp<SpriteComponent>(CPlayer));
            var haloKey = $"{marking}-{state}";
            Assert.That(sprite.LayerMapTryGet(target, haloKey, out var haloIndex, false), Is.True);
            Assert.That(target.Item2.LayerData[haloIndex].Visible, Is.True);
            var headLayers = CComp<InventorySlotsComponent>(CPlayer).VisualLayerKeys["head"];
            Assert.That(headLayers, Is.Not.Empty);
            foreach (var key in headLayers)
            {
                Assert.That(sprite.LayerMapTryGet(target, key, out var index, false), Is.True);
                Assert.That(haloIndex, Is.GreaterThan(index), key);
            }
        });
    }

    [Test]
    public async Task FlightActionOpensBothWingLayersAndLandingRestoresThem()
    {
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var flight = CComp<FlightComponent>(CPlayer);
            Assert.That(flight.StaminaDrainRate, Is.EqualTo(8.5f));
            Assert.That(flight.OpenWingsEffect?.Id, Is.EqualTo("StatusEffectMiliraWingsOpen"));
        });
        for (var i = 0; i < 2; i++)
        {
            await TriggerFlight();
            await AssertClientWingTransition("unfold");
            await AwaitDoAfters();
            await RunUntilSynced();
            await Server.WaitAssertion(() =>
            {
                Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True);
                Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains["flight"].DrainRate, Is.EqualTo(8.5f));
                AssertWingMarkings("MiliraWingsOpen");
                Assert.That(HandSys.EnumerateHeld(SPlayer), Is.Empty);
            });
            await AssertClientWingAnimation(true);
            await TriggerFlight();
            await RunUntilSynced();
            await AssertClientWingTransition("fold");
            await AssertLanded();
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task GroundWingsPrepareTakeoffWithoutASecondDelay(bool queueDuringOpening)
    {
        await TriggerGroundWings();
        var opening = ActiveDoAfters.Single();
        await AssertClientWingTransition("unfold");
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.False);
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains.ContainsKey("flight"), Is.False);
        });

        if (queueDuringOpening)
        {
            await TriggerFlight();
            Assert.That(ActiveDoAfters.Single().Id, Is.EqualTo(opening.Id));
            Assert.That(ActiveDoAfters.Single().StartTime, Is.EqualTo(opening.StartTime));
        }

        await AwaitDoAfters();
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.EqualTo(queueDuringOpening)));

        if (!queueDuringOpening)
        {
            await AssertClientGroundWings();
            await TriggerFlight();
            Assert.That(ActiveDoAfters, Is.Empty);
        }

        await Server.WaitAssertion(() => Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True));
        await AssertClientWingAnimation(true);
        await TriggerFlight();
        await AssertClientGroundWings();
        await TriggerGroundWings();
        await AssertLanded();
    }

    [Test]
    public async Task CancellingGroundOpeningClearsQueuedTakeoff()
    {
        await TriggerGroundWings();
        await TriggerFlight();
        await CancelDoAfters();
        await RunSeconds(1.25f);
        await RunUntilSynced();
        await AssertLanded();

        await TriggerFlight();
        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1));
        await AwaitDoAfters();
        await RunUntilSynced();
        await Server.WaitAssertion(() => Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True));
        await TriggerFlight();
        await AssertLanded();
    }

    [Test]
    public async Task ObserverSeesBothGroundWingsWithoutAFlightLoop()
    {
        EntityUid subject = default;
        var openingDuration = 0f;
        await Server.WaitAssertion(() =>
        {
            subject = SSpawnAtPosition("MobMilira", MapData.GridCoords.Offset(new Vector2(0.5f, 1.5f)));
            var component = SComp<FlightComponent>(subject);
            openingDuration = component.ActivationDelay;
            var actions = SEntMan.System<SharedActionsSystem>();
            Assert.That(actions.GetAction(component.ToggleMiliraWingsActionEntity), Is.Not.Null);
            Assert.That(actions.PerformAction(subject, actions.GetAction(component.ToggleMiliraWingsActionEntity)!.Value), Is.True);
        });
        await RunSeconds(openingDuration + 0.2f);
        await RunUntilSynced();

        await Server.WaitAssertion(() =>
        {
            var component = SComp<FlightComponent>(subject);
            Assert.That(component.MiliraWingPose, Is.EqualTo(MiliraWingPose.Open));
            Assert.That(component.On, Is.False);
        });
        await Client.WaitAssertion(() =>
        {
            var target = ToClient(subject);
            Assert.That(target, Is.Not.EqualTo(CPlayer));
            var wings = ClientWingLayers(target);
            Assert.That(wings.Select(layer => layer.State.Name),
                Is.EquivalentTo(new[] { "milira_wings_unfold", "milira_wings_unfold_behind" }));
            Assert.That(wings.Select(layer => layer.AutoAnimated), Is.All.False);
            Assert.That(wings.Select(layer => layer.AnimationFrame), Is.All.EqualTo(5));
        });
    }

    [Test]
    public async Task FlightKeepsHeldItemAndLeavesOtherHandFree()
    {
        var item = await PlaceInHands("FlashlightLantern", enableToggleable: false);
        await RunUntilSynced();
        await AssertWingsCoverHeldItems("MiliraWings");
        await TriggerFlight();
        await AwaitDoAfters();
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True);
            Assert.That(HandSys.EnumerateHeld(SPlayer), Is.EqualTo(new[] { ToServer(item) }));
            Assert.That(HandSys.GetEmptyHandCount(SPlayer), Is.EqualTo(1));
        });
        await Client.WaitAssertion(() =>
        {
            var hands = CEntMan.System<SharedHandsSystem>();
            Assert.That(hands.EnumerateHeld(CPlayer), Is.EqualTo(new[] { ToClient(item) }));
            Assert.That(hands.GetEmptyHandCount(CPlayer), Is.EqualTo(1));
        });

        await UseInHand();
        await Server.WaitAssertion(() => Assert.That(SComp<HandheldLightComponent>(ToServer(item)).Activated, Is.True));
        await SwapHands();
        var secondItem = await PlaceInHands("Crowbar");
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True);
            Assert.That(HandSys.EnumerateHeld(SPlayer),
                Is.EquivalentTo(new[] { ToServer(item), ToServer(secondItem) }));
        });
        await AssertWingsCoverHeldItems("MiliraWingsOpen");

        await TriggerFlight();
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.False);
            Assert.That(HandSys.EnumerateHeld(SPlayer),
                Is.EquivalentTo(new[] { ToServer(item), ToServer(secondItem) }));
        });
        await AssertWingsCoverHeldItems("MiliraWings");
    }

    [Test]
    public async Task PredictedFlightDoesNotStartWingTransitionBeforeConfirmation()
    {
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var flight = CComp<FlightComponent>(CPlayer);
            var system = CEntMan.System<SharedFlightSystem>();
            system.ToggleActive(CPlayer, true, flight);
            try
            {
                Assert.That(flight.On, Is.True);
                Assert.That(CEntMan.System<StatusEffectsSystem>()
                    .HasStatusEffect(CPlayer, "StatusEffectMiliraWingsOpen"), Is.False);
                Assert.That(ClientWingLayers().Select(layer => layer.State.Name),
                    Is.EquivalentTo(new[] { "milira_wings", "milira_wings_behind" }));
            }
            finally
            {
                system.ToggleActive(CPlayer, false, flight);
            }
        });
    }

    [Test]
    public async Task CancellingTakeoffDoesNotOpenWingsOrDrainStamina()
    {
        await TriggerFlight();
        await CancelDoAfters();
        await RunUntilSynced();
        await Server.WaitAssertion(() => Assert.That(SComp<FlightComponent>(SPlayer).ActivationPending, Is.False));
        await AssertLanded();
    }

    [Test]
    public async Task RemovingAndReinsertingWingsStopsFlightAndRestoresAction()
    {
        await TriggerFlight();
        await AwaitDoAfters();
        EntityUid wings = default;
        await Server.WaitAssertion(() =>
        {
            var body = SEntMan.System<BodySystem>();
            wings = body.GetOrgan(SPlayer, "Wings")!.Value;
            Assert.That(body.RemoveOrgan(SPlayer, wings), Is.True);
            Assert.That(SEntMan.HasComponent<FlightComponent>(SPlayer), Is.False);
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains.ContainsKey("flight"), Is.False);
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() => Assert.That(ClientWingLayers(), Is.Empty));
        await Server.WaitAssertion(() =>
        {
            Assert.That(HandSys.EnumerateHeld(SPlayer), Is.Empty);
            var markings = SComp<VisualOrganMarkingsComponent>(wings).Markings.Values.SelectMany(list => list);
            Assert.That(markings.Single(marking => !marking.IsChildMarking).MarkingId.Id, Is.EqualTo("MiliraWings"));
            Assert.That(SEntMan.System<BodySystem>().InsertOrgan(SPlayer, wings), Is.True);
            Assert.That(SComp<FlightComponent>(SPlayer).ToggleActionEntity, Is.Not.Null);
            AssertWingMarkings("MiliraWings");
        });
        await RunUntilSynced();
        await TriggerFlight();
        await AwaitDoAfters();
        await RunUntilSynced();
        await Server.WaitAssertion(() => Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True));
        await AssertClientWingAnimation(true);
    }

    [Test]
    public async Task ExhaustionLandsAndClearsFlightDrain()
    {
        await TriggerFlight();
        await AwaitDoAfters();
        await Server.WaitAssertion(() =>
        {
            var stamina = SComp<StaminaComponent>(SPlayer);
            SEntMan.System<SharedStaminaSystem>().TakeStaminaDamage(SPlayer, stamina.CritThreshold - 0.01f);
        });
        await RunSeconds(0.5f);
        await RunUntilSynced();
        await AssertLanded();
    }

    [Test]
    public async Task StaminaEffectScalesFlightDrainAndRemovalRestoresIt()
    {
        await TriggerFlight();
        await AwaitDoAfters();
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<StatusEffectsSystem>()
            .TrySetStatusEffectDuration(SPlayer, "StatusEffectCocaineStamina"), Is.True));
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains["flight"].DrainRate,
                Is.EqualTo(8.5f * 1.15f).Within(0.0001f));
            Assert.That(SEntMan.System<StatusEffectsSystem>().TryRemoveStatusEffect(SPlayer, "StatusEffectCocaineStamina"), Is.True);
        });
        await RunTicks(3);
        await Server.WaitAssertion(() => Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains["flight"].DrainRate, Is.EqualTo(8.5f)));
    }

    [Test]
    public async Task GroundedMiliraRemainsWeightlessWithoutGravity()
    {
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.False);
            Assert.That(SEntMan.System<SharedGravitySystem>().IsWeightless(SPlayer), Is.True);
        });

        await AddGravity();
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedGravitySystem>().IsWeightless(SPlayer), Is.False));

        await TriggerFlight();
        await AwaitDoAfters();
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedGravitySystem>().IsWeightless(SPlayer), Is.True));

        await TriggerFlight();
        await AssertLanded();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedGravitySystem>().IsWeightless(SPlayer), Is.False));
    }

    [Test]
    public async Task ArmorStaminaResistanceDoesNotReduceFlightDrain()
    {
        await PlaceInHands("ClothingOuterArmorBasic", enableToggleable: false);
        await UseInHand();
        await RunUntilSynced();

        await Server.WaitAssertion(() =>
        {
            var inv = SEntMan.System<InventorySystem>();
            Assert.That(inv.TryGetSlotEntity(SPlayer, "outerClothing", out _), Is.True);
        });

        await TriggerFlight();
        await AwaitDoAfters();
        await RunSeconds(2f);

        await Server.WaitAssertion(() =>
        {
            var stamina = SComp<StaminaComponent>(SPlayer);
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True);
            // 8.5/s * 2s = 17; if 0.5x armor StaminaResistance leaked in, damage would be ~8.5.
            Assert.That(stamina.StaminaDamage, Is.GreaterThan(15f));
        });

        await TriggerFlight();
        await AssertLanded();
    }

    private static readonly ProtoId<ReagentPrototype> StimulantsReagent = "Stimulants";
    private static readonly ProtoId<ReagentPrototype> AranespReagent = "Aranesp";

    [Test]
    public async Task StimulantsCannotSustainInfiniteFlight()
    {
        await Server.WaitAssertion(() =>
        {
            var bloodstream = SEntMan.System<BloodstreamSystem>();
            var solution = new Solution();
            solution.AddReagent(StimulantsReagent, 15);
            solution.AddReagent(AranespReagent, 15);
            Assert.That(bloodstream.TryAddToBloodstream(SPlayer, solution), Is.True);
        });

        await TriggerFlight();
        await AwaitDoAfters();
        await RunSeconds(4f);

        var midFlightStamina = 0f;
        await Server.WaitAssertion(() =>
        {
            var stamina = SComp<StaminaComponent>(SPlayer);
            midFlightStamina = stamina.StaminaDamage;
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True);
            Assert.That(midFlightStamina, Is.GreaterThan(20f));
        });

        await RunSeconds(24f);
        await RunUntilSynced();

        await Server.WaitAssertion(() =>
        {
            var flight = SComp<FlightComponent>(SPlayer);
            Assert.That(flight.On, Is.False);
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains.ContainsKey("flight"), Is.False);
        });
    }

    [Test]
    public async Task ForcedLandingFoldsPreOpenedWings()
    {
        await TriggerGroundWings();
        await AwaitDoAfters();
        await AssertClientGroundWings();

        await TriggerFlight();
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            var stamina = SComp<StaminaComponent>(SPlayer);
            SEntMan.System<SharedStaminaSystem>().TakeStaminaDamage(SPlayer, stamina.CritThreshold - 0.01f);
        });
        await RunSeconds(0.5f);
        await RunUntilSynced();
        await AssertLanded();
    }

    [Test]
    public async Task MiliraUsesArcanaSprintStatsAndTakeoffStopsSprint()
    {
        await AddGravity();
        await TriggerGroundWings();
        await AwaitDoAfters();
        await AssertClientGroundWings();

        await Server.WaitAssertion(() =>
        {
            var sprinter = SComp<SprinterComponent>(SPlayer);
            Assert.That(sprinter.StaminaDrainRate, Is.EqualTo(13f));
            Assert.That(sprinter.SprintSpeedMultiplier, Is.EqualTo(1.63f));
            SEntMan.System<SharedSprintingSystem>().ToggleSprint(SPlayer, sprinter, true);
            Assert.That(sprinter.IsSprinting, Is.True);
        });

        await TriggerFlight();
        await RunUntilSynced();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.True);
            Assert.That(SComp<SprinterComponent>(SPlayer).IsSprinting, Is.False);
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains.ContainsKey("sprint"), Is.False);
        });

        await TriggerFlight();
        await TriggerGroundWings();
        await AssertLanded();
    }

    [TestCase(Sex.Male, "torso_m", "head_m")]
    [TestCase(Sex.Female, "torso_f", "head_f")]
    public async Task ProfileKeepsSpeciesBodyPartsAndWingColor(Sex sex, string torso, string head)
    {
        await Server.WaitAssertion(() =>
        {
            var visuals = SEntMan.System<SharedVisualBodySystem>();
            var body = SEntMan.System<BodySystem>();
            visuals.ApplyProfile(SPlayer, new OrganProfileData { Sex = sex, SkinColor = Color.White });
            visuals.ApplyMarkings(SPlayer, new()
            {
                ["Wings"] = new() { [HumanoidVisualLayers.Wings] = [new Marking("MiliraWings", [Color.Blue])] },
            });
            Assert.That(SComp<VisualOrganComponent>(body.GetOrgan(SPlayer, "Torso")!.Value).Data.State, Is.EqualTo(torso));
            Assert.That(SComp<VisualOrganComponent>(body.GetOrgan(SPlayer, "Head")!.Value).Data.State, Is.EqualTo(head));
            AssertWingColor();
        });
        await TriggerFlight();
        await AwaitDoAfters();
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            AssertWingMarkings("MiliraWingsOpen");
            AssertWingColor();
        });
        await AssertClientWingAnimation(true);
    }

    private async Task TriggerGroundWings()
    {
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var actions = CEntMan.System<ActionsSystem>();
            var matches = actions.GetActions(CPlayer)
                .Where(action => CComp<MetaDataComponent>(action.Owner).EntityPrototype?.ID == "ActionToggleMiliraWings")
                .ToArray();
            Assert.That(matches, Has.Length.EqualTo(1), "Expected one ground wing action");
            actions.TriggerAction(matches[0]);
        });
        await RunUntilSynced();
    }

    private async Task AssertClientGroundWings()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.False);
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains.ContainsKey("flight"), Is.False);
            AssertWingMarkings("MiliraWingsOpen");
        });
        await AwaitClientWingPose(MiliraWingPose.Open);
        await Client.WaitAssertion(() =>
        {
            var wings = ClientWingLayers();
            Assert.That(wings.Select(layer => layer.State.Name),
                Is.EquivalentTo(new[] { "milira_wings_unfold", "milira_wings_unfold_behind" }));
            Assert.That(wings.Select(layer => layer.AutoAnimated), Is.All.False);
        });
    }

    private async Task TriggerFlight()
    {
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var flight = CComp<FlightComponent>(CPlayer);
            Assert.That(flight.ToggleActionEntity, Is.Not.Null);
            var actions = CEntMan.System<ActionsSystem>();
            actions.TriggerAction(actions.GetAction(flight.ToggleActionEntity!.Value)!.Value);
        });
        await RunUntilSynced();
    }

    private async Task AssertLanded()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.False);
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains.ContainsKey("flight"), Is.False);
            Assert.That(HandSys.EnumerateHeld(SPlayer), Is.Empty);
            AssertWingMarkings("MiliraWings");
        });
        await AwaitClientWingPose(MiliraWingPose.Folded);
        await AssertClientWingAnimation(false);
    }

    private void AssertWingMarkings(string expected)
    {
        var wings = SEntMan.System<BodySystem>().GetOrgan(SPlayer, "Wings")!.Value;
        var markings = SComp<VisualOrganMarkingsComponent>(wings).Markings.Values.SelectMany(list => list).ToArray();
        Assert.That(markings.Single(marking => !marking.IsChildMarking).MarkingId.Id, Is.EqualTo(expected));
        Assert.That(markings.Single(marking => marking.IsChildMarking).MarkingId.Id, Is.EqualTo(expected + "Behind"));
    }

    private void AssertWingColor()
    {
        var wings = SEntMan.System<BodySystem>().GetOrgan(SPlayer, "Wings")!.Value;
        var markings = SComp<VisualOrganMarkingsComponent>(wings).Markings.Values.SelectMany(list => list).ToArray();
        Assert.That(markings.Single(marking => !marking.IsChildMarking).MarkingColors[0], Is.EqualTo(Color.Blue));
        Assert.That(markings.Single(marking => marking.IsChildMarking).MarkingColors[0], Is.EqualTo(Color.Blue));
    }

    private SpriteComponent.Layer[] ClientWingLayers(EntityUid? uid = null) =>
        CComp<SpriteComponent>(uid ?? CPlayer).LayerData
            .Where(layer => layer.State.Name?.StartsWith("milira_wings", System.StringComparison.Ordinal) == true)
            .ToArray();

    private async Task AssertWingsCoverHeldItems(string marking)
    {
        await Client.WaitAssertion(() =>
        {
            var sprite = CEntMan.System<SpriteSystem>();
            var target = (CPlayer, CComp<SpriteComponent>(CPlayer));
            Assert.That(sprite.LayerMapTryGet(target, $"{marking}-milira_wings", out var wings, false), Is.True);
            var heldLayers = CComp<HandsComponent>(CPlayer).RevealedLayers.Values.SelectMany(keys => keys).ToArray();
            Assert.That(heldLayers, Is.Not.Empty);
            foreach (var key in heldLayers)
            {
                Assert.That(sprite.LayerMapTryGet(target, key, out var index, false), Is.True);
                Assert.That(wings, Is.GreaterThan(index), key);
            }
        });
    }

    private async Task AwaitClientWingPose(MiliraWingPose expectedPose)
    {
        // Action processing and the next PVS snapshot need not share a tick.
        for (var i = 0; i < 12; i++)
        {
            var pose = MiliraWingPose.Folded;
            await Client.WaitPost(() => pose = CComp<FlightComponent>(CPlayer).MiliraWingPose);
            if (pose == expectedPose)
                break;
            await RunTicks(1);
        }

        await RunUntilSynced();
        await Client.WaitAssertion(() =>
            Assert.That(CComp<FlightComponent>(CPlayer).MiliraWingPose, Is.EqualTo(expectedPose)));
    }

    private async Task AssertClientWingTransition(string transition)
    {
        await AwaitClientWingPose(transition == "fold" ? MiliraWingPose.Folded : MiliraWingPose.Opening);
        await Client.WaitAssertion(() =>
        {
            var wings = ClientWingLayers();
            TestContext.Out.WriteLine($"Expected {transition}, got {string.Join(", ", wings.Select(layer => layer.State.Name))}");
            Assert.That(wings.Select(layer => layer.State.Name), Is.EquivalentTo(new[]
            {
                $"milira_wings_{transition}",
                $"milira_wings_{transition}_behind",
            }));
            Assert.That(wings.Select(layer => layer.ActualState?.DelayCount), Is.All.EqualTo(6));
        });
    }

    private async Task AssertClientWingAnimation(bool flying)
    {
        await AwaitClientWingPose(flying ? MiliraWingPose.Flying : MiliraWingPose.Folded);
        await Client.WaitAssertion(() =>
        {
            CEntMan.System<AnimationPlayerSystem>().FrameUpdate(0.31f);
            var wings = ClientWingLayers();
            Assert.That(wings.Select(layer => layer.State.Name),
                Is.EquivalentTo(new[] { "milira_wings", "milira_wings_behind" }));
            Assert.That(wings.Select(layer => layer.ActualState?.DelayCount), Is.All.EqualTo(flying ? 14 : 1));
            Assert.That(wings.Select(layer => layer.Shader), Is.All.Null);
        });
    }
}
