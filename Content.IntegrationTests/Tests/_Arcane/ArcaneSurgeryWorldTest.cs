using Content.Arcane.Shared.Surgery;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Common.Targeting;
using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Steps.Parts;
using Content.Shared.Body;
using Content.Shared.Standing;
using Content.Medical.Shared.Body; // Arcane

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class ArcaneSurgeryWorldTest : InteractionTest
{
    private static readonly EntProtoId OpenIncision = "SurgeryOpenIncision";
    private static readonly ProtoId<OrganCategoryPrototype> Torso = "Torso";

    [TestCase("MobHuman", "Head", TargetBodyPart.Head)]
    [TestCase("MobDemon", "Tail", TargetBodyPart.Tail)]
    [TestCase("MobDemon", "Wings", TargetBodyPart.Wings)]
    [TestCase("MobDemon", "Tail", TargetBodyPart.Tail, true)] // Arcane
    public async Task ChartSelectionDirectsOneStepPerToolClick(string patientId, string category, TargetBodyPart expected, bool detachDuringStep = false) // Arcane-Edit: exercise detachment during DoAfter
    {
        var patientNet = await SpawnTarget(patientId);
        var part = EntityUid.Invalid;
        var torso = EntityUid.Invalid;
        var partNet = NetEntity.Invalid;
        await Server.WaitAssertion(() =>
        {
            var patient = SEntMan.GetEntity(patientNet);
            var body = SEntMan.System<BodySystem>();
            var categoryId = new ProtoId<OrganCategoryPrototype>(category);
            part = body.GetOrgan(patient, categoryId)!.Value;
            torso = body.GetOrgan(patient, Torso)!.Value;
            partNet = SEntMan.GetNetEntity(part);
            Assert.That(part, Is.Not.EqualTo(torso));
            SEntMan.EnsureComponent<TargetingComponent>(SPlayer);
            Assert.That(SEntMan.System<StandingStateSystem>().Down(patient, force: true), Is.True);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(patient, SurgeryUIKey.Key, SPlayer);
        });
        await RunTicks(10);
        await SendBui(SurgeryUIKey.Key, new ArcaneSurgeryPlanBuiMsg(partNet, OpenIncision));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TargetingComponent>(SPlayer).Target, Is.EqualTo(expected));
            var plan = SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer);
            Assert.That(plan.Part, Is.EqualTo(part));
            Assert.That(plan.Surgery, Is.EqualTo(OpenIncision));
        });
        await Client.WaitAssertion(() =>
        {
            var plan = CEntMan.GetComponent<ArcaneSurgeryPlanComponent>(CPlayer);
            Assert.That(CEntMan.GetNetEntity(plan.Part!.Value), Is.EqualTo(partNet));
        });

        await PlaceInHands("Retractor");
        await Interact();
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(part), Is.False));

        await PlaceInHands("Scalpel");
        // Arcane-Start
        if (detachDuringStep)
        {
            await Interact(awaitDoAfters: false);
            await Server.WaitAssertion(() =>
            {
                Assert.That(ActiveDoAfters, Is.Not.Empty);
                var body = SEntMan.System<BodySystem>();
                Assert.That(body.GetBody(part), Is.EqualTo(SEntMan.GetEntity(patientNet)));
                Assert.That(SEntMan.System<BodyPartSystem>().RemoveOrgan(torso, part), Is.True);
                Assert.That(body.GetBody(part), Is.Null);
            });
            await AwaitDoAfters();
            await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(part), Is.False));
            return;
        }
        // Arcane-End

        await Interact();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(part), Is.True);
            Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(torso), Is.False);
            Assert.That(SEntMan.HasComponent<SkinRetractedComponent>(part), Is.False);
        });

        await PlaceInHands("Retractor");
        await Interact();
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<SkinRetractedComponent>(part), Is.True));

        await CloseBui(SurgeryUIKey.Key);
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<ArcaneSurgeryPlanComponent>(SPlayer), Is.False));
    }
}
