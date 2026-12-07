using System.Linq;
using Content.Arcane.Shared.Flight;
using Content.Client.Actions;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Body.Systems;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Components;
using Content.Shared.Inventory;
using Content.Shared.Movement.Components;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.VendingMachines;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane.Species;

public sealed class MiliraClothingTest : InteractionTest
{
    protected override string PlayerPrototype => "MobMilira";

    private static readonly ProtoId<ReagentPrototype> StimulantsReagent = "Stimulants";
    private static readonly ProtoId<ReagentPrototype> AranespReagent = "Aranesp";
    private static readonly ProtoId<VendingMachineInventoryPrototype> DressMateId = "DressMateInventory";
    private static readonly ProtoId<VendingMachineInventoryPrototype> ClothesMateId = "ClothesMateInventory";
    private static readonly ProtoId<VendingMachineInventoryPrototype> SecDrobeId = "SecDrobeInventory";
    private static readonly ProtoId<LoadoutGroupPrototype> PassengerJumpsuitGroupId = "PassengerJumpsuit";
    private static readonly ProtoId<LoadoutGroupPrototype> SecurityOuterClothingGroupId = "SecurityOuterClothing";
    private static readonly ProtoId<CargoProductPrototype> ServiceMiliraGearId = "ServiceMiliraGear";

    [TestCase("ClothingUniformJumpskirtMiliraLayeredDress", "jumpsuit")]
    [TestCase("ClothingUniformJumpsuitMiliraLight", "jumpsuit")]
    [TestCase("ClothingUniformJumpsuitMiliraDark", "jumpsuit")]
    [TestCase("ClothingOuterArmorMiliraSecShort", "outerClothing")]
    [TestCase("ClothingOuterArmorMiliraSecLong", "outerClothing")]
    public async Task AllSpeciesCanEquipMiliraClothing(string itemProto, string slot)
    {
        await Server.WaitAssertion(() =>
        {
            var inv = SEntMan.System<InventorySystem>();
            var human = SSpawnAtPosition("MobHuman", MapData.GridCoords.Offset(new Vector2(1f, 0f)));

            var miliraItem = SSpawnAtPosition(itemProto, MapData.GridCoords);
            Assert.That(inv.TryEquip(SPlayer, miliraItem, slot, force: false), Is.True, $"Milira failed to equip {itemProto}");

            var humanItem = SSpawnAtPosition(itemProto, MapData.GridCoords);
            Assert.That(inv.TryEquip(human, humanItem, slot, force: false), Is.True, $"Human failed to equip {itemProto}");
        });
    }

    [Test]
    public async Task MiliraClothingBuffsFlightDrainAndAccelerationAndUpdatesOnUnequip()
    {
        await TriggerFlight();
        await AwaitDoAfters();
        await RunUntilSynced();

        var baseAccel = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains["flight"].DrainRate, Is.EqualTo(8.5f).Within(0.001f));
            baseAccel = SComp<MovementSpeedModifierComponent>(SPlayer).WeightlessAcceleration;
        });

        await Server.WaitAssertion(() =>
        {
            var inv = SEntMan.System<InventorySystem>();
            var jumpsuit = SSpawnAtPosition("ClothingUniformJumpsuitMiliraLight", MapData.GridCoords);
            Assert.That(inv.TryEquip(SPlayer, jumpsuit, "jumpsuit", force: false), Is.True);
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains["flight"].DrainRate,
                Is.EqualTo(8.5f * 0.9f).Within(0.001f));
            Assert.That(SComp<MovementSpeedModifierComponent>(SPlayer).WeightlessAcceleration,
                Is.EqualTo(baseAccel * 1.05f).Within(0.001f));
        });

        await Server.WaitAssertion(() =>
        {
            var inv = SEntMan.System<InventorySystem>();
            var armor = SSpawnAtPosition("ClothingOuterArmorMiliraSecLong", MapData.GridCoords);
            Assert.That(inv.TryEquip(SPlayer, armor, "outerClothing", force: false), Is.True);
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains["flight"].DrainRate,
                Is.EqualTo(8.5f * 0.9f * 0.9f).Within(0.001f));
            Assert.That(SComp<MovementSpeedModifierComponent>(SPlayer).WeightlessAcceleration,
                Is.EqualTo(baseAccel * 1.05f).Within(0.001f));
        });

        await Server.WaitAssertion(() =>
        {
            var inv = SEntMan.System<InventorySystem>();
            Assert.That(inv.TryUnequip(SPlayer, "jumpsuit", out _), Is.True);
            Assert.That(inv.TryUnequip(SPlayer, "outerClothing", out _), Is.True);
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains["flight"].DrainRate,
                Is.EqualTo(8.5f).Within(0.001f));
            Assert.That(SComp<MovementSpeedModifierComponent>(SPlayer).WeightlessAcceleration,
                Is.EqualTo(baseAccel).Within(0.001f));
        });

        await TriggerFlight();
        await RunUntilSynced();
    }

    [Test]
    public async Task FullMiliraOutfitWithStimulantsCannotSustainInfiniteFlight()
    {
        await Server.WaitAssertion(() =>
        {
            var inv = SEntMan.System<InventorySystem>();
            Assert.That(inv.TryEquip(SPlayer, SSpawnAtPosition("ClothingUniformJumpsuitMiliraDark", MapData.GridCoords), "jumpsuit"), Is.True);
            Assert.That(inv.TryEquip(SPlayer, SSpawnAtPosition("ClothingOuterArmorMiliraSecShort", MapData.GridCoords), "outerClothing"), Is.True);

            var bloodstream = SEntMan.System<BloodstreamSystem>();
            var solution = new Solution();
            solution.AddReagent(StimulantsReagent, 15);
            solution.AddReagent(AranespReagent, 15);
            Assert.That(bloodstream.TryAddToBloodstream(SPlayer, solution), Is.True);
        });

        await TriggerFlight();
        await AwaitDoAfters();
        await RunSeconds(30f);
        await RunUntilSynced();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlightComponent>(SPlayer).On, Is.False);
            Assert.That(SComp<StaminaComponent>(SPlayer).ActiveDrains.ContainsKey("flight"), Is.False);
        });
    }

    [Test]
    public async Task MiliraClothingIsAvailableInGameSpawns()
    {
        await Server.WaitAssertion(() =>
        {
            var dressMate = ProtoMan.Index(DressMateId);
            Assert.That(dressMate.StartingInventory.ContainsKey("ClothingUniformJumpskirtMiliraLayeredDress"), Is.True);
            Assert.That(dressMate.StartingInventory.ContainsKey("ClothingUniformJumpsuitMiliraLight"), Is.True);
            Assert.That(dressMate.StartingInventory.ContainsKey("ClothingUniformJumpsuitMiliraDark"), Is.True);

            var clothesMate = ProtoMan.Index(ClothesMateId);
            Assert.That(clothesMate.StartingInventory.ContainsKey("ClothingUniformJumpskirtMiliraLayeredDress"), Is.True);
            Assert.That(clothesMate.StartingInventory.ContainsKey("ClothingUniformJumpsuitMiliraLight"), Is.True);
            Assert.That(clothesMate.StartingInventory.ContainsKey("ClothingUniformJumpsuitMiliraDark"), Is.True);

            var secDrobe = ProtoMan.Index(SecDrobeId);
            Assert.That(secDrobe.StartingInventory.ContainsKey("ClothingOuterArmorMiliraSecShort"), Is.True);
            Assert.That(secDrobe.StartingInventory.ContainsKey("ClothingOuterArmorMiliraSecLong"), Is.True);

            var passengerGroup = ProtoMan.Index(PassengerJumpsuitGroupId);
            Assert.That(passengerGroup.Loadouts.Select(x => x.Id), Does.Contain("MiliraLayeredDress"));
            Assert.That(passengerGroup.Loadouts.Select(x => x.Id), Does.Contain("MiliraLightJumpsuit"));
            Assert.That(passengerGroup.Loadouts.Select(x => x.Id), Does.Contain("MiliraDarkJumpsuit"));

            var secGroup = ProtoMan.Index(SecurityOuterClothingGroupId);
            Assert.That(secGroup.Loadouts.Select(x => x.Id), Does.Contain("MiliraSecArmorShort"));
            Assert.That(secGroup.Loadouts.Select(x => x.Id), Does.Contain("MiliraSecArmorLong"));

            var cargo = ProtoMan.Index(ServiceMiliraGearId);
            Assert.That(cargo.Product.Id, Is.EqualTo("CrateServiceMiliraGear"));
            SSpawnAtPosition(cargo.Product.Id, MapData.GridCoords);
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
}
