using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Common.Body;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Conditions;
using Content.Shared.Body;
using Content.Shared.Standing;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane;

// Arcane-Start
public sealed class RoboticSurgeryTest : InteractionTest
{
    private static readonly ProtoId<OrganCategoryPrototype> Torso = "Torso";
    private static readonly ProtoId<OrganCategoryPrototype> Pump = "IPCPump";
    private static readonly EntProtoId OpenShell = "ArcaneSurgeryOpenRoboticShell";
    private static readonly EntProtoId OpenEndoskeleton = "ArcaneSurgeryOpenEndoskeleton";
    private static readonly EntProtoId CloseShell = "ArcaneSurgeryCloseRoboticShell";
    private static readonly EntProtoId RemoveBrain = "SurgeryRemoveBorgBrain";
    private static readonly EntProtoId RemovePump = "SurgeryRemovePump";
    private static readonly EntProtoId InsertPump = "SurgeryInsertPump";
    private static readonly EntProtoId UnscrewShell = "ArcaneSurgeryStepUnscrewShell";
    private static readonly EntProtoId OpenHatch = "ArcaneSurgeryStepOpenHatch";
    private static readonly EntProtoId PrepareElectronics = "ArcaneSurgeryStepPrepareElectronics";
    private static readonly EntProtoId UnwrenchEndoskeleton = "ArcaneSurgeryStepUnwrenchEndoskeleton";
    private static readonly EntProtoId RemoveElectronics = "ArcaneSurgeryStepRemoveElectronics";
    private static readonly EntProtoId InsertElectronics = "SurgeryStepInsertOrgan";
    private static readonly EntProtoId AffixElectronics = "ArcaneSurgeryStepAffixElectronics";
    private static readonly EntProtoId WrenchEndoskeleton = "ArcaneSurgeryStepWrenchEndoskeleton";
    private static readonly EntProtoId ScrewShell = "ArcaneSurgeryStepScrewShell";
    private static readonly EntProtoId WeldShell = "ArcaneSurgeryStepWeldShell";

    [Test]
    public async Task IpcPumpCanBeReplacedAndShellClosedWithEngineeringTools()
    {
        var patient = ToServer(await SpawnTarget("MobIPC"));
        var bodies = SEntMan.System<BodySystem>();
        var anatomy = SEntMan.System<BodyPartSystem>();
        var surgery = SEntMan.System<SurgerySystem>();
        EntityUid torso = default;
        EntityUid original = default;
        bool Listed(EntProtoId operation)
        {
            var condition = new SurgeryValidEvent(patient, torso, SPlayer);
            SEntMan.EventBus.RaiseLocalEvent(surgery.GetSingleton(operation)!.Value, ref condition);
            return !condition.Cancelled;
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<StandingStateSystem>().Down(patient, playSound: false, force: true));
            Assert.That(bodies.GetOrgan(patient, Torso), Is.Not.Null);
            torso = bodies.GetOrgan(patient, Torso)!.Value;
            Assert.That(anatomy.GetOrgan(torso, Pump), Is.Not.Null);
            original = anatomy.GetOrgan(torso, Pump)!.Value;
            Assert.That(surgery.AllSurgeries, Does.Contain(OpenShell));
            Assert.That(Listed(OpenShell), Is.True);
            Assert.That(Listed(CloseShell), Is.False);
            Assert.That(Listed(RemoveBrain), Is.True);
            Assert.That(Listed(RemovePump), Is.True);
            Assert.That(Listed(InsertPump), Is.False);
            var next = surgery.GetNextStep(patient, torso, surgery.GetSingleton(RemovePump)!.Value, SPlayer);
            Assert.That(next?.Surgery.Owner, Is.EqualTo(surgery.GetSingleton(OpenShell)));
            Assert.That(next?.Step, Is.Zero);
        });

        async Task TryStep(EntProtoId operation, EntProtoId step, string tool, StepInvalidReason expectedError = StepInvalidReason.None, bool active = true)
        {
            await PlaceInHands(tool, enableToggleable: active);
            await Server.WaitAssertion(() =>
            {
                var accepted = surgery.TryDoSurgeryStep(patient, torso, SPlayer, operation, step, out var error);
                Assert.That(accepted, Is.EqualTo(expectedError == StepInvalidReason.None), $"{operation}/{step}: {error}");
                Assert.That(error, Is.EqualTo(expectedError));
            });
            if (expectedError == StepInvalidReason.None)
                await AwaitDoAfters();
        }

        await TryStep(RemovePump, RemoveElectronics, "Crowbar", StepInvalidReason.MissingPreviousSteps);
        await TryStep(OpenShell, UnscrewShell, "Scalpel", StepInvalidReason.MissingTool);
        await TryStep(OpenShell, UnscrewShell, "Screwdriver");
        await TryStep(OpenShell, OpenHatch, "Crowbar");
        await TryStep(OpenShell, PrepareElectronics, "Multitool");
        await Server.WaitAssertion(() =>
        {
            Assert.That(Listed(CloseShell), Is.True);
            var brainNext = surgery.GetNextStep(patient, torso, surgery.GetSingleton(RemoveBrain)!.Value, SPlayer);
            Assert.That(brainNext?.Surgery.Owner, Is.EqualTo(surgery.GetSingleton(RemoveBrain)));
            var pumpNext = surgery.GetNextStep(patient, torso, surgery.GetSingleton(RemovePump)!.Value, SPlayer);
            Assert.That(pumpNext?.Surgery.Owner, Is.EqualTo(surgery.GetSingleton(OpenEndoskeleton)));
        });
        await TryStep(RemovePump, RemoveElectronics, "Crowbar", StepInvalidReason.MissingPreviousSteps);
        await TryStep(OpenEndoskeleton, UnwrenchEndoskeleton, "Wrench");
        await TryStep(RemovePump, RemoveElectronics, "Crowbar");
        await Server.WaitAssertion(() =>
        {
            Assert.That(anatomy.GetOrgan(torso, Pump), Is.Null);
            Assert.That(bodies.GetBody(original), Is.Null);
            Assert.That(Listed(RemovePump), Is.False);
            Assert.That(Listed(InsertPump), Is.True);
        });

        await TryStep(InsertPump, InsertElectronics, "OrganIPCPump");
        await TryStep(InsertPump, AffixElectronics, "Welder", StepInvalidReason.ToolInvalid, active: false);
        await TryStep(InsertPump, AffixElectronics, "Welder");
        await Server.WaitAssertion(() => Assert.That(anatomy.GetOrgan(torso, Pump), Is.Not.Null));
        await TryStep(CloseShell, WrenchEndoskeleton, "Wrench");
        await TryStep(CloseShell, ScrewShell, "Screwdriver");
        await TryStep(CloseShell, WeldShell, "Welder");
        await Server.WaitAssertion(() => Assert.That(Listed(CloseShell), Is.False));
        await TryStep(RemovePump, RemoveElectronics, "Crowbar", StepInvalidReason.MissingPreviousSteps);
    }

    [Test]
    public async Task EngineeringAccessIsNotOfferedForAnOrganicTorso()
    {
        var patient = ToServer(await SpawnTarget("MobHuman"));
        var surgery = SEntMan.System<SurgerySystem>();
        await PlaceInHands("Screwdriver");
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<StandingStateSystem>().Down(patient, playSound: false, force: true));
            var torso = SEntMan.System<BodySystem>().GetOrgan(patient, Torso);
            Assert.That(torso, Is.Not.Null);
            Assert.That(surgery.TryDoSurgeryStep(patient, torso!.Value, SPlayer, OpenShell, UnscrewShell, out var error), Is.False);
            Assert.That(error, Is.EqualTo(StepInvalidReason.SurgeryInvalid));
        });
    }
}
// Arcane-End
