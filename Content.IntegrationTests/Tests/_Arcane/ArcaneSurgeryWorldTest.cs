using Content.Arcane.Shared.Surgery;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Common.Targeting;
using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Steps.Parts;
using Content.Shared.Body;
using Content.Shared.Standing;
using Content.Medical.Shared.Body;
// Arcane-Start
using System.Linq;
using Content.Arcane.Client.Surgery;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Repairable;
using Robust.Client.UserInterface.Controls;
// Arcane-End

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class ArcaneSurgeryWorldTest : InteractionTest
{
    private static readonly EntProtoId OpenIncision = "SurgeryOpenIncision";
    private static readonly ProtoId<OrganCategoryPrototype> Torso = "Torso";
    // Arcane-Start
    private static readonly EntProtoId CutIncision = "SurgeryStepOpenIncisionScalpel";
    private static readonly EntProtoId RetractSkin = "SurgeryStepRetractSkin";
    private static readonly EntProtoId CloseShell = "ArcaneSurgeryCloseRoboticShell";
    private static readonly EntProtoId WeldShell = "ArcaneSurgeryStepWeldShell";
    // Arcane-End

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

    // Arcane-Start
    [Test]
    public async Task DuplicateWeldClickCancelsSurgeryWithoutStartingRepair()
    {
        var patientNet = await SpawnTarget("MobIPC");
        var (torso, torsoNet) = await OpenChart(patientNet, Torso);
        await Server.WaitAssertion(() =>
        {
            // The other closing steps are already satisfied: just the seams need welding.
            SEntMan.EnsureComponent<ArcaneRoboticShellUnscrewedComponent>(torso);
            var patient = ToServer(patientNet);
            var damage = SEntMan.System<DamageableSystem>();
            damage.TryChangeDamage(patient, new DamageSpecifier { DamageDict = { ["Blunt"] = 5 } }, ignoreResistances: true);
            Assert.That(SEntMan.HasComponent<RepairableComponent>(patient), Is.True);
            Assert.That(damage.GetTotalDamage(patient).Int(), Is.GreaterThan(0));
        });
        await SendBui(SurgeryUIKey.Key, new ArcaneSurgeryPlanBuiMsg(torsoNet, CloseShell));
        await PlaceInHands("Welder");
        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            var action = ActiveDoAfters.Single().Args.Event;
            Assert.That(action, Is.TypeOf<SurgeryDoAfterEvent>());
            Assert.That(((SurgeryDoAfterEvent) action).Step, Is.EqualTo(WeldShell));
        });

        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ActiveDoAfters, Is.Empty, "The repeat click cancels surgery but must not start repair.");
            Assert.That(SEntMan.HasComponent<ArcaneRoboticShellUnscrewedComponent>(torso), Is.True);
        });

        await CloseBui(SurgeryUIKey.Key);
        await Interact(awaitDoAfters: false);
        await Server.WaitAssertion(() =>
            Assert.That(ActiveDoAfters.Any(action => action.Args.Target == ToServer(patientNet) &&
                action.Args.Event is not SurgeryDoAfterEvent), Is.True,
                "The same click still starts ordinary repair when there is no chart plan."));
    }

    [Test]
    public async Task MagicChartUsesExplicitStepInsteadOfLastIncompleteStep()
    {
        var patientNet = await SpawnTarget("MobHuman");
        var (head, headNet) = await OpenChart(patientNet, "Head");
        var magicTool = await PlaceInHands("TouchSpellFleshSurgery");
        await RunTicks(16);

        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<SurgeryChartWindow>();
            window.SelectDollPart(TargetBodyPart.Head);
            window.SelectOperation(OpenIncision);
        });
        // Wait for the selected operation to reach the server and for the new row's
        // controls to be laid out before synthesizing a click at the button's center.
        await RunTicks(12);
        Button firstStep = default!;
        var pressReceived = false;
        EntProtoId? stepRequested = null;
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<SurgeryChartWindow>();
            var surgery = CEntMan.System<SurgerySystem>().GetSingleton(OpenIncision)!.Value;
            var name = CEntMan.GetComponent<MetaDataComponent>(surgery).EntityName;
            var row = window.Operations.Children.OfType<SurgeryChartRow>().Single(entry => entry.OperationName.Text == name);
            var buttons = row.Chain.Children.OfType<Button>().ToList();
            Assert.That(buttons.Select(button => button.Disabled), Is.EqualTo(new[] { false, false }));
            firstStep = buttons[0];
            Assert.That(firstStep.PixelSize.X, Is.Positive, "The step button must have a click area.");
            Assert.That(firstStep.PixelSize.Y, Is.Positive, "The step button must have a click area.");
            firstStep.OnPressed += _ => pressReceived = true;
            window.OnPlanChanged += (_, _, step) => stepRequested = step;
        });

        await ClickControl(firstStep);
        await Client.WaitAssertion(() =>
        {
            Assert.That(pressReceived, Is.True, "The step button must receive the click.");
            Assert.That(stepRequested, Is.EqualTo(CutIncision), "The chart must send the clicked step.");
        });
        await RunTicks(12);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer).Step, Is.EqualTo(CutIncision));
            Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(head), Is.False, "Selecting is not performing.");
            Assert.That(ActiveDoAfters.Any(action => action.Args.Event is SurgeryDoAfterEvent), Is.False);
        });

        await SendBui(SurgeryUIKey.Key, new ArcaneSurgeryPlanBuiMsg(headNet, OpenIncision, WeldShell));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer).Step, Is.EqualTo(CutIncision),
                "An unrelated step cannot replace the confirmed selection."));

        await Interact();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(head), Is.True);
            Assert.That(SEntMan.HasComponent<SkinRetractedComponent>(head), Is.False);
        });

        await Interact();
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<SkinRetractedComponent>(head), Is.False,
            "A completed selected step cannot silently advance to a different magic step."));

        // The magic touch is a non-droppable hand action. Remove it the way a spent
        // action is removed rather than asserting that the player can drop it.
        await Server.WaitPost(() => SEntMan.DeleteEntity(ToServer(magicTool)));
        await RunTicks(6);
        await PlaceInHands("Retractor");
        await SendBui(SurgeryUIKey.Key, new ArcaneSurgeryPlanBuiMsg(headNet, OpenIncision, RetractSkin));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer).Step, Is.EqualTo(CutIncision),
                "An ordinary tool does not authorize explicit unordered selection."));
        await Interact();
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<SkinRetractedComponent>(head), Is.True,
            "Ordered surgery still follows its normal sequence after changing tools."));
    }

    private async Task<(EntityUid Part, NetEntity NetworkPart)> OpenChart(NetEntity patientNet, ProtoId<OrganCategoryPrototype> category)
    {
        var part = EntityUid.Invalid;
        var partNet = NetEntity.Invalid;
        await Server.WaitAssertion(() =>
        {
            var patient = ToServer(patientNet);
            part = SEntMan.System<BodySystem>().GetOrgan(patient, category)!.Value;
            partNet = SEntMan.GetNetEntity(part);
            SEntMan.EnsureComponent<TargetingComponent>(SPlayer);
            Assert.That(SEntMan.System<StandingStateSystem>().Down(patient, playSound: false, force: true), Is.True);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(patient, SurgeryUIKey.Key, SPlayer);
        });
        await RunTicks(15);
        return (part, partNet);
    }
    // Arcane-End
}
