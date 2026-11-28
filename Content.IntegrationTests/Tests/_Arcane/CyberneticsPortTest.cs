using Content.Arcane.Shared.Augments;
using Content.Goobstation.Common.BlockTeleport;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Common.Body;
using Content.Medical.Shared.Augments;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Conditions;
using Content.Shared.Body;
using Content.Shared.Implants;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane;

// Arcane-Start
public sealed class CyberneticsPortTest : InteractionTest
{
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Grounding = "BluespaceGroundingImplant";
    private static readonly ProtoId<OrganCategoryPrototype> Head = "Head";

    [TestCase("BreathingTubeAugment", "ArcaneBreathingTube", "SurgeryOpenBreathingTubeCavity", "SurgeryInsertBreathingTube", "SurgeryRemoveBreathingTube")]
    [TestCase("AntiDropAugment", "ArcaneAntiDrop", "SurgeryOpenAntiDropCavity", "SurgeryInsertAntiDrop", "SurgeryRemoveAntiDrop")]
    [TestCase("CnsRebooterAugment", "ArcaneCnsRebooter", "SurgeryOpenCnsRebooterCavity", "SurgeryInsertCnsRebooter", "SurgeryRemoveCnsRebooter")]
    public async Task SurgicalPrototypesMatchTheInstalledOrgan(
        string augmentId, string categoryId, string cavityId, string insertionId, string removalId)
    {
        await Server.WaitAssertion(() =>
        {
            var area = SEntMan.GetCoordinates(PlayerCoords);
            var body = SEntMan.SpawnAttachedTo(Human, area);
            var anatomy = SEntMan.System<BodyPartSystem>();
            var bodies = SEntMan.System<BodySystem>();
            var head = bodies.GetOrgan(body, Head);
            Assert.That(head, Is.Not.Null);

            ProtoId<OrganCategoryPrototype> category = categoryId;
            var cavity = SEntMan.SpawnAttachedTo(new EntProtoId(cavityId), area);
            var insertion = SEntMan.SpawnAttachedTo(new EntProtoId(insertionId), area);
            var removal = SEntMan.SpawnAttachedTo(new EntProtoId(removalId), area);
            Assert.That(SEntMan.GetComponent<SurgeryOrganSlotConditionComponent>(cavity).OrganSlot, Is.EqualTo(category));
            Assert.That(SEntMan.GetComponent<SurgeryOrganSlotConditionComponent>(insertion).OrganSlot, Is.EqualTo(category));
            Assert.That(SEntMan.GetComponent<SurgeryOrganConditionComponent>(insertion).Organ, Is.EqualTo(category));
            Assert.That(SEntMan.GetComponent<SurgeryOrganConditionComponent>(removal).Organ, Is.EqualTo(category));

            var implant = SEntMan.SpawnAttachedTo(new EntProtoId(augmentId), area);
            Assert.That(anatomy.TryAddSlot(head!.Value, category), Is.True);
            Assert.That(anatomy.InsertOrgan(head.Value, implant), Is.True);
            Assert.That(bodies.GetBody(implant), Is.EqualTo(body));
            Assert.That(SEntMan.HasComponent<EnabledOrganComponent>(implant), Is.True);
            Assert.That(anatomy.RemoveOrgan(head.Value, implant), Is.True);
            Assert.That(bodies.GetBody(implant), Is.Null);
            Assert.That(SEntMan.HasComponent<EnabledOrganComponent>(implant), Is.False);
        });
    }

    [TestCase("MobHuman", "BreathingTubeAugment", "ArcaneBreathingTube", "SurgeryOpenBreathingTubeCavity", "SurgeryInsertBreathingTube", "SurgeryRemoveBreathingTube")]
    [TestCase("MobSynth", "BreathingTubeAugment", "ArcaneBreathingTube", "SurgeryOpenBreathingTubeCavity", "SurgeryInsertBreathingTube", "SurgeryRemoveBreathingTube")]
    [TestCase("MobHuman", "AntiDropAugment", "ArcaneAntiDrop", "SurgeryOpenAntiDropCavity", "SurgeryInsertAntiDrop", "SurgeryRemoveAntiDrop")]
    [TestCase("MobIPC", "AntiDropAugment", "ArcaneAntiDrop", "SurgeryOpenAntiDropCavity", "SurgeryInsertAntiDrop", "SurgeryRemoveAntiDrop")]
    [TestCase("MobHuman", "CnsRebooterAugment", "ArcaneCnsRebooter", "SurgeryOpenCnsRebooterCavity", "SurgeryInsertCnsRebooter", "SurgeryRemoveCnsRebooter")]
    [TestCase("MobIPC", "CnsRebooterAugment", "ArcaneCnsRebooter", "SurgeryOpenCnsRebooterCavity", "SurgeryInsertCnsRebooter", "SurgeryRemoveCnsRebooter")]
    public async Task HeadImplantSurgeryConditionsFollowThePatientAndSlotState(
        string patientId, string augmentId, string categoryId, string cavityId, string insertionId, string removalId)
    {
        await Server.WaitAssertion(() =>
        {
            var area = SEntMan.GetCoordinates(PlayerCoords);
            var patient = SEntMan.SpawnAttachedTo(new EntProtoId(patientId), area);
            var anatomy = SEntMan.System<BodyPartSystem>();
            var head = SEntMan.System<BodySystem>().GetOrgan(patient, Head);
            Assert.That(head, Is.Not.Null);
            var surgery = SEntMan.System<SurgerySystem>();
            var category = new ProtoId<OrganCategoryPrototype>(categoryId);

            bool Valid(string id)
            {
                var operation = surgery.GetSingleton(new EntProtoId(id));
                Assert.That(operation, Is.Not.Null);
                var attempt = new SurgeryValidEvent(patient, head!.Value, SPlayer);
                SEntMan.EventBus.RaiseLocalEvent(operation!.Value, ref attempt);
                return !attempt.Cancelled;
            }

            Assert.That(Valid(cavityId), Is.True);
            Assert.That(Valid(insertionId), Is.False);
            Assert.That(Valid(removalId), Is.False);
            Assert.That(anatomy.TryAddSlot(head!.Value, category), Is.True);
            Assert.That(Valid(cavityId), Is.False);
            Assert.That(Valid(insertionId), Is.True);
            Assert.That(Valid(removalId), Is.False);

            var implant = SEntMan.SpawnAttachedTo(new EntProtoId(augmentId), area);
            Assert.That(anatomy.InsertOrgan(head.Value, implant), Is.True);
            Assert.That(Valid(insertionId), Is.False);
            Assert.That(Valid(removalId), Is.True);
            Assert.That(anatomy.RemoveOrgan(head.Value, implant), Is.True);
            Assert.That(Valid(insertionId), Is.True);
            Assert.That(Valid(removalId), Is.False);
        });
    }

    [Test]
    public async Task IPCBreathingTubeRequiresAnEligibleBodyEvenWithAnOpenSlot()
    {
        await Server.WaitAssertion(() =>
        {
            var area = SEntMan.GetCoordinates(PlayerCoords);
            var patient = SEntMan.SpawnAttachedTo(new EntProtoId("MobIPC"), area);
            var head = SEntMan.System<BodySystem>().GetOrgan(patient, Head);
            Assert.That(head, Is.Not.Null);
            var surgery = SEntMan.System<SurgerySystem>();

            bool Valid(string id)
            {
                var operation = surgery.GetSingleton(new EntProtoId(id));
                Assert.That(operation, Is.Not.Null);
                var attempt = new SurgeryValidEvent(patient, head!.Value, SPlayer);
                SEntMan.EventBus.RaiseLocalEvent(operation!.Value, ref attempt);
                return !attempt.Cancelled;
            }

            Assert.That(Valid("SurgeryOpenBreathingTubeCavity"), Is.False);
            Assert.That(SEntMan.System<BodyPartSystem>().TryAddSlot(head!.Value,
                new ProtoId<OrganCategoryPrototype>("ArcaneBreathingTube")), Is.True);
            Assert.That(Valid("SurgeryInsertBreathingTube"), Is.False);
        });
    }

    [Test]
    public async Task AntiDropCacheReplicatesInstallationAndExtraction()
    {
        EntityUid patient = default;
        EntityUid implant = default;
        EntityUid head = default;
        NetEntity netPatient = default;
        NetEntity netImplant = default;

        await Server.WaitAssertion(() =>
        {
            var area = SEntMan.GetCoordinates(PlayerCoords);
            patient = SEntMan.SpawnAttachedTo(Human, area);
            var headOrgan = SEntMan.System<BodySystem>().GetOrgan(patient, Head);
            Assert.That(headOrgan, Is.Not.Null);
            head = headOrgan!.Value;
            implant = SEntMan.SpawnAttachedTo(new EntProtoId("AntiDropAugment"), area);
            netPatient = SEntMan.GetNetEntity(patient);
            netImplant = SEntMan.GetNetEntity(implant);
            var anatomy = SEntMan.System<BodyPartSystem>();
            Assert.That(anatomy.TryAddSlot(head, new ProtoId<OrganCategoryPrototype>("ArcaneAntiDrop")), Is.True);
            Assert.That(anatomy.InsertOrgan(head, implant), Is.True);
        });
        await RunTicks(3);
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var installed = CEntMan.System<AugmentSystem>().GetAugments(ToClient(netPatient));
            Assert.That(installed, Does.Contain(ToClient(netImplant)));
        });

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<BodyPartSystem>().RemoveOrgan(head, implant), Is.True));
        await RunTicks(3);
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<AugmentSystem>().GetAugments(ToClient(netPatient)), Is.Empty));
    }

    [Test]
    public async Task GroundingCancelsTeleportAttempt()
    {
        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnAttachedTo(Human, SEntMan.GetCoordinates(PlayerCoords));
            var implants = SEntMan.System<SharedSubdermalImplantSystem>();
            Assert.That(implants.AddImplant(human, Grounding), Is.Not.Null);
            var attempt = new TeleportAttemptEvent(false);
            SEntMan.EventBus.RaiseLocalEvent(human, ref attempt);
            Assert.That(attempt.Cancelled, Is.True);
        });
    }
}
// Arcane-End
