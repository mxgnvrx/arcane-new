#nullable enable
using System.Linq;
using Content.Arcane.Shared.MouseSwarm;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Common.Targeting;
using Content.Medical.Common.Traumas;
using Content.Medical.Shared.Traumas;
using Content.Medical.Shared.Wounds;
using Content.Server.NPC.HTN;
using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class MouseSwarmPortTest : InteractionTest
{
    protected override string PlayerPrototype => "MobMouse";
    private static readonly ProtoId<ReagentPrototype> Water = "Water";
    private static readonly ProtoId<OrganCategoryPrototype> Kidneys = "Kidneys";

    [TestPrototypes]
    private const string Prototypes = """
- type: entity
  parent: MobMouse
  id: TestArcaneSwarmGhostMouse
  components:
  - type: GhostRole
    prob: 1
""";

    [Test]
    public async Task StoppedGhostRoleCannotReturnWhenItsMindLeaves()
    {
        await Server.WaitAssertion(() =>
        {
            var mouse = SpawnMouse("TestArcaneSwarmGhostMouse");
            var roles = SEntMan.System<GhostRoleSystem>();
            var minds = SEntMan.System<SharedMindSystem>();
            var role = SEntMan.GetComponent<GhostRoleComponent>(mouse);
            var available = roles.GetGhostRoleCount();
            var mind = minds.CreateMind(null, "swarm role lifecycle");
            minds.TransferTo(mind, mouse);
            Assert.That(roles.GetGhostRoleCount(), Is.EqualTo(available - 1));
            minds.TransferTo(mind, null, createGhost: false);
            Assert.That(roles.GetGhostRoleCount(), Is.EqualTo(available),
                "A running, available body still becomes a ghost role when its mind leaves.");
            minds.TransferTo(mind, mouse);

            SEntMan.RemoveComponentDeferred<GhostRoleComponent>(mouse);
            Assert.That(role.LifeStage, Is.GreaterThan(ComponentLifeStage.Running));
            minds.TransferTo(mind, null, createGhost: false);
            Assert.That(roles.GetGhostRoleCount(), Is.EqualTo(available - 1),
                "A stopped role must not re-enter the registry before deferred removal completes.");
            SEntMan.DeleteEntity(mouse);
            Assert.That(roles.GetGhostRoleCount(), Is.EqualTo(available - 1));
        });
    }

    [Test]
    public async Task QueuedAbsorbedSwarmCannotDuplicateMembersAndRemovalRestoresOwnedDamage()
    {
        EntityUid host = default;
        NetEntity netHost = NetEntity.Invalid;
        DamageSpecifier expected = default!;
        var originalCount = 0;
        await Server.WaitAssertion(() =>
        {
            originalCount = CountMice();
            host = SpawnMouse();
            netHost = SEntMan.GetNetEntity(host);
            var middle = SpawnMouse();
            var member = SpawnMouse("MobMouse2");
            var speed = SEntMan.GetComponent<MovementSpeedModifierComponent>(host);
            var walk = speed.CurrentWalkSpeed;
            var sprint = speed.CurrentSprintSpeed;
            var satiation = SEntMan.System<SatiationSystem>();
            var food = new Entity<SatiationComponent>(host, SEntMan.GetComponent<SatiationComponent>(host));
            satiation.SetValue(food, SatiationSystem.Hunger, 9f);
            satiation.SetValue(food, SatiationSystem.Thirst, 9f);
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(walk));
            Assert.That(speed.CurrentSprintSpeed, Is.EqualTo(sprint));
            var melee = SEntMan.GetComponent<MeleeWeaponComponent>(host);
            expected = new DamageSpecifier(melee.Damage) + Blunt(7);
            Assert.That(Join(middle, member), Is.True);
            Assert.That(Join(host, middle), Is.True);
            Assert.That(Join(host, middle), Is.False);
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(walk));
            Assert.That(speed.CurrentSprintSpeed, Is.EqualTo(sprint));

            // Action and damage are deliberately in one simulation batch, before queued deletion.
            HurtChest(middle, 100);
            Assert.That(SEntMan.GetComponent<MouseSwarmComponent>(host).Members, Has.Count.EqualTo(2));
            melee.Damage += Blunt(7); // An unrelated modifier must survive component cleanup.
            var move = new SpriteMoveEvent(true);
            SEntMan.EventBus.RaiseLocalEvent(host, ref move);
        });
        await RunTicks(3);
        await RunUntilSynced();
        await Server.WaitAssertion(() => Assert.That(CountMice(), Is.EqualTo(originalCount + 1)));
        await Client.WaitAssertion(() =>
        {
            var uid = ToClient(netHost);
            Assert.That(CEntMan.GetComponent<MouseSwarmComponent>(uid).Members, Has.Count.EqualTo(2));
            var sprites = CEntMan.System<Robust.Client.GameObjects.SpriteSystem>();
            Assert.That(sprites.TryGetLayer(uid, "mouse-swarm-0", out var first, false), Is.True);
            Assert.That(sprites.TryGetLayer(uid, "mouse-swarm-1", out var second, false), Is.True);
            Assert.That(sprites.TryGetLayer(uid, "movement", out var body, false), Is.True);
            Assert.That(body!.State.Name, Is.EqualTo("mouse-moving-0"));
            Assert.That(first!.State.Name, Is.EqualTo("mouse-moving-0"));
            Assert.That(second!.State.Name, Is.EqualTo("mouse-moving-2"));
        });

        await Server.WaitAssertion(() =>
        {
            var move = new SpriteMoveEvent(false);
            SEntMan.EventBus.RaiseLocalEvent(host, ref move);
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var uid = ToClient(netHost);
            var sprites = CEntMan.System<Robust.Client.GameObjects.SpriteSystem>();
            Assert.That(sprites.TryGetLayer(uid, "mouse-swarm-0", out var first, false), Is.True);
            Assert.That(sprites.TryGetLayer(uid, "mouse-swarm-1", out var second, false), Is.True);
            Assert.That(sprites.TryGetLayer(uid, "movement", out var body, false), Is.True);
            Assert.That(body!.State.Name, Is.EqualTo("mouse-0"));
            Assert.That(first!.State.Name, Is.EqualTo("mouse-0"));
            Assert.That(second!.State.Name, Is.EqualTo("mouse-2"));
        });

        await Server.WaitAssertion(() =>
        {
            SEntMan.RemoveComponent<MouseSwarmComponent>(host);
            Assert.That(SEntMan.GetComponent<MeleeWeaponComponent>(host).Damage.DamageDict.Where(pair => pair.Value != 0),
                Is.EquivalentTo(expected.DamageDict.Where(pair => pair.Value != 0)));
            SEntMan.EnsureComponent<MouseSwarmComponent>(host);
            Assert.That(Join(host, SpawnMouse()), Is.True);
            SEntMan.RemoveComponent<MouseSwarmComponent>(host);
            Assert.That(SEntMan.GetComponent<MeleeWeaponComponent>(host).Damage.DamageDict.Where(pair => pair.Value != 0),
                Is.EquivalentTo(expected.DamageDict.Where(pair => pair.Value != 0)));
        });
        await RunUntilSynced();
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<Robust.Client.GameObjects.SpriteSystem>()
            .LayerMapTryGet(ToClient(netHost), "mouse-swarm-0", out _, false), Is.False));
    }

    [Test]
    public async Task MemberLossReplacesOnlyTheOutgoingMouseInjuries()
    {
        EntityUid host = default;
        var originalCount = 0;
        await Server.WaitAssertion(() =>
        {
            originalCount = CountMice();
            host = SpawnMouse();
            var damage = SEntMan.System<DamageableSystem>();
            var wounds = SEntMan.System<WoundSystem>();
            var bloodstream = SEntMan.System<BloodstreamSystem>();
            var blood = SEntMan.GetComponent<BloodstreamComponent>(host);
            var swarm = SEntMan.GetComponent<MouseSwarmComponent>(host);
            var strike = new DamageSpecifier { DamageDict = new() { ["Slash"] = 5 }, PartDamageVariation = 0 };

            HurtChest(host, strike);
            Assert.That(damage.GetTotalDamage(host), Is.EqualTo((FixedPoint2) 5));
            Assert.That(wounds.TryGetBodyWounds(host, out var firstWounds), Is.True);
            var firstWound = firstWounds.Single();
            var oldWound = firstWound.Owner;
            Assert.That(blood.BleedAmount, Is.GreaterThan(0f));

            // Seed specific injuries without relying on random trauma from the hit.
            var trauma = SEntMan.System<TraumaSystem>();
            var torso = firstWound.Comp.HoldingWoundable;
            var bone = SEntMan.GetComponent<BoneComponent>(torso);
            var inflicter = SEntMan.GetComponent<TraumaInflicterComponent>(oldWound);
            Assert.That(trauma.ApplyBoneTrauma((torso, bone), (oldWound, inflicter), 3), Is.True);
            var kidneys = SEntMan.System<BodySystem>().GetOrgan(host, Kidneys)!.Value;
            var organ = SEntMan.GetComponent<InternalChildOrganComponent>(kidneys);
            ProtoId<OrganCategoryPrototype>? traumaSource = null;
            var injury = trauma.AddTrauma(kidneys, torso, (oldWound, inflicter), TraumaType.OrganDamage, 1, traumaSource);
            Assert.That(injury, Is.Not.EqualTo(EntityUid.Invalid));
            const string woundEffect = "test-swarm-wound";
            const string unrelatedEffect = "test-swarm-unrelated";
            Assert.That(trauma.TryCreateOrganDamageModifier((kidneys, organ), 1, injury, woundEffect), Is.True);
            Assert.That(trauma.TryCreateOrganDamageModifier((kidneys, organ), 1, host, unrelatedEffect), Is.True);
            Assert.That(bloodstream.TryModifyBloodLevel((host, blood), -10), Is.True);
            Assert.That(bloodstream.TryAddToBloodstream((host, blood), new Solution(Water.Id, 1)), Is.True);
            var injuredBloodLevel = bloodstream.GetBloodLevel((host, blood));
            Assert.That(injuredBloodLevel, Is.LessThan(1f));

            var middle = SpawnMouse();
            Assert.That(Join(middle, SpawnMouse()), Is.True);
            Assert.That(Join(host, middle), Is.True);
            Assert.That(swarm.Members, Has.Count.EqualTo(2));
            Assert.That(wounds.TryGetBodyWounds(host, out var joinedWounds), Is.True);
            Assert.That(joinedWounds.Single().Owner, Is.EqualTo(oldWound));
            Assert.That(damage.GetTotalDamage(host), Is.EqualTo((FixedPoint2) 5));
            Assert.That(bloodstream.GetBloodLevel((host, blood)), Is.EqualTo(injuredBloodLevel));

            // The threshold strike and the next hit execute in the same simulation batch.
            HurtChest(host, strike);
            Assert.That(swarm.Members, Has.Count.EqualTo(1));
            Assert.That(damage.GetTotalDamage(host), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(wounds.TryGetBodyWounds(host, out _), Is.False);
            Assert.That(bone.BoneIntegrity, Is.EqualTo(bone.IntegrityCap));
            Assert.That(organ.IntegrityModifiers.ContainsKey((woundEffect, injury)), Is.False);
            Assert.That(organ.IntegrityModifiers.ContainsKey((unrelatedEffect, host)), Is.True);
            Assert.That(blood.BleedAmount, Is.Zero);
            Assert.That(bloodstream.GetBloodLevel((host, blood)), Is.EqualTo(1f));
            Assert.That(blood.BloodSolution!.Value.Comp.Solution.GetTotalPrototypeQuantity(Water), Is.EqualTo((FixedPoint2) 1));
            Assert.That(strike.Flags, Is.EqualTo(DamageSpecifier.DamageFlags.None));

            HurtChest(host, strike);
            Assert.That(swarm.Members, Has.Count.EqualTo(1));
            Assert.That(damage.GetTotalDamage(host), Is.EqualTo((FixedPoint2) 5));
            Assert.That(wounds.TryGetBodyWounds(host, out var replacementWounds), Is.True);
            Assert.That(replacementWounds.Single().Owner, Is.Not.EqualTo(oldWound));
            Assert.That(blood.BleedAmount, Is.GreaterThan(0f));
        });

        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<WoundSystem>().TryGetBodyWounds(host, out _), Is.True);
            Assert.That(SEntMan.GetComponent<MouseSwarmComponent>(host).Members, Has.Count.EqualTo(1));
            Assert.That(CountMice(), Is.EqualTo(originalCount + 2), "The lost member must still drop on a live map.");

            // Leave this last corpse queued while the fixture deletes the map during teardown.
            HurtChest(host, 25);
            Assert.That(SEntMan.GetComponent<MouseSwarmComponent>(host).Members, Is.Empty);
            Assert.That(SEntMan.System<DamageableSystem>().GetTotalDamage(host), Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(host), Is.False);
        });
    }

    private EntityUid SpawnMouse(string prototype = "MobMouse")
    {
        var uid = SEntMan.SpawnAtPosition(prototype, SEntMan.GetCoordinates(TargetCoords));
        SEntMan.RemoveComponent<HTNComponent>(uid);
        return uid;
    }

    private bool Join(EntityUid host, EntityUid target)
    {
        var actions = SEntMan.System<SharedActionsSystem>();
        var action = actions.GetActions(host).Single(value =>
            SEntMan.GetComponent<MetaDataComponent>(value).EntityPrototype?.ID == "ActionMouseSwarm");
        return actions.PerformAction(host, action, new MouseSwarmActionEvent { Target = target }, predicted: false);
    }

    private void HurtChest(EntityUid target, FixedPoint2 amount) => HurtChest(target, Blunt(amount));

    private void HurtChest(EntityUid target, DamageSpecifier damage)
    {
        SEntMan.System<DamageableSystem>().ChangeDamage(target, damage,
            ignoreResistances: true, ignoreGlobalModifiers: true, targetPart: TargetBodyPart.Chest,
            ignoreBlockers: true, canMiss: false);
    }

    private static DamageSpecifier Blunt(FixedPoint2 amount)
        => new() { DamageDict = new() { ["Blunt"] = amount }, PartDamageVariation = 0 };

    private int CountMice()
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<MouseSwarmComponent>();
        while (query.MoveNext(out _, out _))
            count++;
        return count;
    }
}
