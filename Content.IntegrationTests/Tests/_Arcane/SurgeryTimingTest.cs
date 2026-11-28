// Arcane-Start
#nullable enable
using System.Linq;
using Content.Arcane.Shared.Surgery;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Common.Body;
using Content.Medical.Shared.Surgery;
using Content.Shared.Body;
using Content.Shared.Buckle;
using Content.Shared.Standing;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane;

[TestOf(typeof(SurgerySystem))]
public sealed class SurgeryTimingTest : InteractionTest
{
    private static readonly ProtoId<OrganCategoryPrototype> Torso = "Torso";
    private static readonly EntProtoId OpenIncision = "SurgeryOpenIncision";
    private static readonly EntProtoId ScalpelIncision = "SurgeryStepOpenIncisionScalpel";
    private static readonly EntProtoId OpenShell = "ArcaneSurgeryOpenRoboticShell";
    private static readonly EntProtoId UnscrewShell = "ArcaneSurgeryStepUnscrewShell";

    private static readonly EntProtoId RemovePump = "SurgeryRemovePump";
    private static readonly EntProtoId RemoveElectronics = "ArcaneSurgeryStepRemoveElectronics";

    protected override string PlayerPrototype => "MobIPC";

    [TestCase(null, false, 4.0)]
    [TestCase("Table", false, 2.5)]
    [TestCase("TableAbductor", false, 2.5)]
    [TestCase("Bed", true, 2.0 / 0.67)]
    [TestCase("RollerBed", true, 2.0 / 0.67)]
    [TestCase("StasisBed", true, 2.0 / 0.87)]
    [TestCase("OperatingTable", false, 2.0)]
    [TestCase("OperatingTable", true, 2.0)]
    [TestCase("StasisOperatingTable", true, 2.0)]
    public async Task SurfaceChangesTheActualSurgicalDoAfter(string? support, bool buckle, double expectedSeconds)
    {
        var patient = ToServer(await SpawnTarget("MobHuman"));
        EntityUid? supportEntity = null;
        if (support != null)
        {
            var surface = ToServer(await Spawn(support));
            supportEntity = surface;
            await Server.WaitAssertion(() =>
            {
                if (buckle)
                    Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(patient, null, surface), Is.True);
                else
                    Assert.That(SEntMan.GetComponent<TransformComponent>(surface).Anchored, Is.True);
            });
        }

        if (!buckle)
            await LieDown(patient);

        await PlaceInHands("Scalpel");
        await AssertDuration(patient, OpenIncision, ScalpelIncision, expectedSeconds, buckle ? null : supportEntity);
    }

    [Test]
    public async Task NativeOperatingTableAndSurgeonMultipliersApplyExactlyOnce()
    {
        var patient = ToServer(await SpawnTarget("MobHuman"));
        var table = ToServer(await Spawn("StasisOperatingTable"));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(patient, null, table), Is.True);
            SEntMan.GetComponent<OperatingTableComponent>(table).SpeedModifier = 1.25f;
            SEntMan.AddComponent<SurgerySpeedModifierComponent>(SPlayer).SpeedModifier = 1.5f;
        });

        await PlaceInHands("Scalpel");
        await AssertDuration(patient, OpenIncision, ScalpelIncision, 2.0 / (1.25 * 1.5));
    }

    [Test]
    public async Task SelfSpeedExemptionAppliesOnlyToASelectedRoboticStep()
    {
        await LieDown(SPlayer);
        await PlaceInHands("Screwdriver");
        await AssertDuration(SPlayer, OpenShell, UnscrewShell, 2.4 * 2.0);

        await PlaceInHands("Scalpel");
        await AssertDuration(SPlayer, OpenIncision, ScalpelIncision, 2.0 * 2.0 * 1.5);

        await Server.WaitAssertion(() =>
        {
            var torso = SEntMan.System<BodySystem>().GetOrgan(SPlayer, Torso);
            Assert.That(torso, Is.Not.Null);
            SEntMan.AddComponent<ArcaneRoboticShellUnscrewedComponent>(torso!.Value);
            SEntMan.AddComponent<ArcaneRoboticHatchOpenComponent>(torso.Value);
            SEntMan.AddComponent<ArcaneRoboticElectronicsPreparedComponent>(torso.Value);
            SEntMan.AddComponent<ArcaneRoboticEndoskeletonOpenComponent>(torso.Value);
        });
        await PlaceInHands("Crowbar");
        await AssertDuration(SPlayer, RemovePump, RemoveElectronics, 8.0 * 2.0);
    }

    private Task LieDown(EntityUid patient)
        => Server.WaitAssertion(() => Assert.That(
            SEntMan.System<StandingStateSystem>().Down(patient, playSound: false, force: true)));

    private async Task AssertDuration(
        EntityUid patient,
        EntProtoId operation,
        EntProtoId step,
        double seconds,
        EntityUid? placeOn = null)
    {
        await Server.WaitAssertion(() =>
        {
            if (placeOn is { } support)
            {
                // Simulate having moved the lying patient onto the anchored support.
                // Merely spawning both at map coordinates leaves them free to separate in physics ticks.
                var surface = SEntMan.GetComponent<TransformComponent>(support);
                Transform.SetCoordinates(patient, surface.Coordinates);
                Assert.That(SEntMan.GetComponent<TransformComponent>(patient).GridUid, Is.EqualTo(surface.GridUid));
            }

            var torso = SEntMan.System<BodySystem>().GetOrgan(patient, Torso);
            Assert.That(torso, Is.Not.Null);
            var surgery = SEntMan.System<SurgerySystem>();
            Assert.That(surgery.TryDoSurgeryStep(patient, torso!.Value, SPlayer, operation, step, out var error), Is.True, error.ToString());
            var actual = DoAfterSys.GetArgs(ActiveDoAfters.Single()).Delay.TotalSeconds;
            Assert.That(actual, Is.EqualTo(seconds).Within(0.001));
        });
        await CancelDoAfters();
    }
}
// Arcane-End
