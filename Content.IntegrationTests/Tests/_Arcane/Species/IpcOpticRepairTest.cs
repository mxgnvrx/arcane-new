using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Traumas;
using Content.Shared.Body;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Stacks;
using Content.Trauma.Shared.Silicon.BlindHealing;

namespace Content.IntegrationTests.Tests._Arcane.Species;

public sealed class IpcOpticRepairTest : InteractionTest
{
    protected override string PlayerPrototype => "MobIPC";

    [Test]
    public async Task GlassRepairsOnlyOpticalDamageWithoutShattering()
    {
        const string otherDamage = "test-optic-other-damage";
        var glass = SEntMan.GetEntity(await PlaceInHands("SheetGlass", quantity: 5));
        var body = SEntMan.System<BodySystem>();
        var trauma = SEntMan.System<TraumaSystem>();
        var blindable = SEntMan.System<BlindableSystem>();
        var stacks = SEntMan.System<SharedStackSystem>();
        EntityUid optics = default;
        var initialCount = 0;
        var initialShards = 0;

        await Server.WaitAssertion(() =>
        {
            SComp<BlindHealingComponent>(glass).DoAfterDelay = TimeSpan.Zero;
            initialCount = stacks.GetCount(glass);
            initialShards = CountShards();
            optics = body.GetOrgan(SPlayer, EyesSystem.EyesCategory)!.Value;
            blindable.AdjustEyeDamage(SPlayer, 2);
            Assert.That(trauma.TryCreateOrganDamageModifier(optics, 1, SPlayer, otherDamage), Is.True);
            Assert.That(SComp<BlindableComponent>(SPlayer).EyeDamage, Is.EqualTo(3));
        });

        await UseInHand();
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            var organ = SComp<InternalChildOrganComponent>(optics);
            Assert.That(organ.IntegrityModifiers.ContainsKey((EyesSystem.DirectEyeDamageModifier, SPlayer)), Is.False);
            Assert.That(organ.IntegrityModifiers.ContainsKey((otherDamage, SPlayer)), Is.True);
            Assert.That(SComp<BlindableComponent>(SPlayer).EyeDamage, Is.EqualTo(1));
            Assert.That(stacks.GetCount(glass), Is.EqualTo(initialCount - 1));
            Assert.That(CountShards(), Is.EqualTo(initialShards));
        });

        await UseInHand();
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<BlindableComponent>(SPlayer).EyeDamage, Is.EqualTo(1));
            Assert.That(stacks.GetCount(glass), Is.EqualTo(initialCount - 1));
            Assert.That(CountShards(), Is.EqualTo(initialShards));
            Assert.That(trauma.TryRemoveOrganDamageModifier(optics, SPlayer, otherDamage), Is.True);
        });

        // A healthy IPC can still deliberately shatter glass using the usual action.
        await UseInHand();
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(stacks.GetCount(glass), Is.EqualTo(initialCount - 2));
            Assert.That(CountShards(), Is.EqualTo(initialShards + 1));
        });

        var patient = SEntMan.GetEntity(await SpawnTarget("MobIPC"));
        await Server.WaitAssertion(() => blindable.AdjustEyeDamage(patient, 2));
        await Interact();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<BlindableComponent>(patient).EyeDamage, Is.Zero);
            Assert.That(SComp<BlindableComponent>(SPlayer).EyeDamage, Is.Zero);
            Assert.That(stacks.GetCount(glass), Is.EqualTo(initialCount - 3));

            // Removing the original organ while the next interaction is pending cannot consume glass.
            blindable.AdjustEyeDamage(patient, 2);
            SComp<BlindHealingComponent>(glass).DoAfterDelay = TimeSpan.FromSeconds(0.2);
        });
        await AssertTile(Plating);
        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            var removedOptics = body.GetOrgan(patient, EyesSystem.EyesCategory)!.Value;
            Assert.That(body.RemoveOrgan(patient, removedOptics), Is.True);
        });
        await RunSeconds(0.4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(body.GetOrgan(patient, EyesSystem.EyesCategory), Is.Null);
            Assert.That(stacks.GetCount(glass), Is.EqualTo(initialCount - 3));
            Assert.That(CountShards(), Is.EqualTo(initialShards + 1));
        });
        await AssertTile(Plating);

        // Deliberately clicking the floor still places a glass tile, even near a damaged IPC.
        await Interact(null, TargetCoords);
        await AssertTile("FloorGlass");
        await Server.WaitAssertion(() =>
        {
            Assert.That(stacks.GetCount(glass), Is.EqualTo(initialCount - 4));
            Assert.That(CountShards(), Is.EqualTo(initialShards + 1));
        });
    }

    private int CountShards()
        => SEntMan.AllEntities<MetaDataComponent>().Count(e => e.Comp.EntityPrototype?.ID == "ShardGlass");
}
