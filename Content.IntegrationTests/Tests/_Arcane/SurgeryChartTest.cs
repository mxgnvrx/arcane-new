#nullable enable
using System.Linq;
using Content.Arcane.Client.Surgery;
using Content.Arcane.Shared.Surgery;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Common.Targeting;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Steps.Parts;
using Content.Medical.Shared.Targeting;
using Content.Shared.Body;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Profiling;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class SurgeryChartTest : InteractionTest
{
    private static readonly EntProtoId RemoveBrain = "SurgeryRemoveBrain";
    private static readonly EntProtoId AttachTail = "SurgeryAttachTail";
    private static readonly ProtoId<OrganCategoryPrototype> Head = "Head";
    private static readonly ProtoId<OrganCategoryPrototype> Torso = "Torso";
    private static readonly ProtoId<OrganCategoryPrototype> Tail = "Tail";
    private static readonly ProtoId<OrganCategoryPrototype> Wings = "Wings";
    private static readonly EntProtoId CavityImplant = "SurgeryInsertItem"; // Arcane

    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task ExpandedProcedureFollowsAnatomyActiveToolAndSurgeonStatus()
    {
        await Server.WaitPost(() => SEntMan.System<SharedTargetingSystem>().SetTarget(SPlayer, TargetBodyPart.Wings));
        var patient = await OpenChart("MobHuman");
        var head = EntityUid.Invalid;
        var headNet = NetEntity.Invalid;
        await Server.WaitAssertion(() =>
        {
            head = SEntMan.System<BodySystem>().GetOrgan(patient, Head)!.Value;
            headNet = SEntMan.GetNetEntity(head);
        });
        await Client.WaitAssertion(() =>
        {
            var chart = GetWindow<SurgeryChartWindow>();
            Assert.That(chart.Doll.Selected, Is.EqualTo(TargetBodyPart.Chest));
            chart.SelectDollPart(TargetBodyPart.Chest);
        });
        await RunTicks(12);
        await Server.WaitAssertion(() =>
        {
            var plan = SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer);
            Assert.That(plan.Part, Is.EqualTo(SEntMan.System<BodySystem>().GetOrgan(patient, Torso)));
            Assert.That(plan.Surgery, Is.Null);
            Assert.That(SEntMan.GetComponent<TargetingComponent>(SPlayer).Target, Is.EqualTo(TargetBodyPart.Chest));
        });

        SurgeryChartRow? row = null;
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<SurgeryChartWindow>();
            window.SelectDollPart(TargetBodyPart.Head);
            window.SelectOperation(RemoveBrain);
            row = Row(window, RemoveBrain);
            Assert.That(row.NextLabel.Text, Does.Contain("scalpel").IgnoreCase);
            Assert.That(row.BlockReason.Visible, Is.True, "An empty hand cannot do the first step.");
        });

        await PlaceInHands("Scalpel");
        await RunTicks(12);
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<SurgeryChartWindow>();
            Assert.That(Row(window, RemoveBrain), Is.SameAs(row), "Tool changes should not rebuild operation rows.");
            Assert.That(row!.BlockReason.Visible, Is.False);
        });

        await Interact();
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(head), Is.True));
        await RunTicks(15);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<IncisionOpenComponent>(CEntMan.GetEntity(headNet)), Is.True,
                "The incision must replicate while the chart stays open.");
            var window = GetWindow<SurgeryChartWindow>();
            row = Row(window, RemoveBrain);
            Assert.That(row.NextLabel.Text, Does.Contain("retractor").IgnoreCase);
            Assert.That(row.BlockReason.Visible, Is.True, "The previous tool must not remain valid after an anatomy change.");
        });

        await PlaceInHands("Retractor");
        await RunTicks(12);
        await Client.WaitAssertion(() => Assert.That(row!.BlockReason.Visible, Is.False));

        await Server.WaitAssertion(() =>
        {
            // The fixture forces a stable incapacitated state without taking damage.
            SEntMan.RemoveComponent<MobThresholdsComponent>(SPlayer);
            var mobs = SEntMan.System<MobStateSystem>();
            mobs.ChangeMobState(SPlayer, MobState.Critical);
            Assert.That(mobs.IsIncapacitated(SPlayer), Is.True);
        });
        await RunTicks(12);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<MobStateSystem>().IsIncapacitated(CPlayer), Is.True,
                "The forced clinical state must replicate before testing the chart.");
            var window = GetWindow<SurgeryChartWindow>();
            Assert.That(window.Warning.Visible, Is.True);
            Assert.That(row!.BlockReason.Text, Is.EqualTo(Loc.GetString("arcane-surgery-chart-cannot-operate")));
        });
    }

    [Test]
    public async Task NativeTargetAndChartSyncExtendedAnatomyAndUseTheActualMissingSlot()
    {
        var patient = await OpenChart("MobDemon");
        var torso = EntityUid.Invalid;
        var tail = EntityUid.Invalid;
        var wings = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var body = SEntMan.System<BodySystem>();
            torso = body.GetOrgan(patient, Torso)!.Value;
            tail = body.GetOrgan(patient, Tail)!.Value;
            wings = body.GetOrgan(patient, Wings)!.Value;
            SEntMan.System<SharedTargetingSystem>().SetTarget(SPlayer, TargetBodyPart.Wings);
        });
        await RunTicks(20);
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<SurgeryChartWindow>();
            Assert.That(window.Doll.Selected, Is.EqualTo(TargetBodyPart.Wings));
            Assert.That(window.FindControl<Label>("PartSeverity").Text,
                Does.Not.Contain(Loc.GetString("arcane-surgery-chart-severity-severed")));
            window.SelectDollPart(TargetBodyPart.Tail);
        });
        await RunTicks(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TargetingComponent>(SPlayer).Target, Is.EqualTo(TargetBodyPart.Tail));
            Assert.That(SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer).Part, Is.EqualTo(tail));
            var parts = SEntMan.System<BodyPartSystem>();
            Assert.That(parts.RemoveOrgan(torso, tail), Is.True);
            Assert.That(parts.RemoveOrgan(torso, wings), Is.True);
        });
        await RunTicks(20);
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<SurgeryChartWindow>();
            Assert.That(window.Doll.Selected, Is.EqualTo(TargetBodyPart.Tail));
            Assert.That(window.FindControl<Label>("PartSeverity").Text,
                Does.Contain(Loc.GetString("arcane-surgery-chart-severity-severed")));
            Assert.That(window.Operations.Children.OfType<SurgeryChartRow>().Count(), Is.EqualTo(1));
            window.SelectOperation(AttachTail);
        });
        await RunTicks(20);
        await Server.WaitAssertion(() =>
        {
            var plan = SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer);
            Assert.That(plan.Part, Is.EqualTo(torso));
            Assert.That(plan.Surgery, Is.EqualTo(AttachTail));
            Assert.That(SEntMan.GetComponent<TargetingComponent>(SPlayer).Target, Is.EqualTo(TargetBodyPart.Tail));
            // Arcane-Start
            Assert.That(SEntMan.System<BodySystem>().GetBody(tail), Is.Null);
            SEntMan.EnsureComponent<IncisionOpenComponent>(torso);
            SEntMan.EnsureComponent<SkinRetractedComponent>(torso);
            Assert.That(HandSys.TryPickupAnyHand(SPlayer, tail), Is.True);
            // Arcane-End
        });
        // Arcane-Start
        await Interact();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<BodySystem>().GetBody(tail), Is.EqualTo(patient)));
        // Arcane-End

        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<SurgeryChartWindow>();
            window.SelectDollPart(TargetBodyPart.Wings);
            Assert.That(window.Doll.Selected, Is.EqualTo(TargetBodyPart.Wings));
            Assert.That(window.FindControl<Label>("PartSeverity").Text,
                Does.Contain(Loc.GetString("arcane-surgery-chart-severity-severed")));
        });
        await RunTicks(20);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<ArcaneSurgeryPlanComponent>(SPlayer), Is.False));
    }

    [Test]
    public async Task UnsupportedHudTargetClearsThePlanUntilAValidPartIsSelected()
    {
        var patient = await OpenChart("MobHuman");
        var head = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            head = SEntMan.System<BodySystem>().GetOrgan(patient, Head)!.Value;
            Assert.That(SEntMan.System<BodySystem>().GetOrgan(patient, Wings), Is.Null);
        });

        await PlaceInHands("Scalpel");
        await Client.WaitAssertion(() =>
        {
            var chart = GetWindow<SurgeryChartWindow>();
            chart.SelectDollPart(TargetBodyPart.Head);
            chart.SelectOperation(RemoveBrain);
        });
        await RunTicks(20);
        await Server.WaitAssertion(() =>
        {
            var plan = SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer);
            Assert.That(plan.Patient, Is.EqualTo(patient));
            Assert.That(plan.Part, Is.EqualTo(head));
            Assert.That(plan.Surgery, Is.EqualTo(RemoveBrain));
        });

        await SelectHudTarget(TargetBodyPart.Wings);
        await Client.WaitAssertion(AssertTargetUnavailable);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TargetingComponent>(SPlayer).Target, Is.EqualTo(TargetBodyPart.Wings),
                "The chart must not send a native fallback target.");
            Assert.That(SEntMan.HasComponent<ArcaneSurgeryPlanComponent>(SPlayer), Is.False);
        });
        await Interact();
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(head), Is.False));

        await SelectHudTarget(TargetBodyPart.Head);
        await Client.WaitAssertion(() =>
        {
            var chart = GetWindow<SurgeryChartWindow>();
            Assert.That(chart.Doll.Selected, Is.EqualTo(TargetBodyPart.Head));
            Assert.That(chart.Operations.Visible, Is.True);
        });
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<ArcaneSurgeryPlanComponent>(SPlayer), Is.False,
            "Native selection must not resurrect the previous operation."));

        await SelectHudTarget(TargetBodyPart.Wings);
        await Client.WaitAssertion(AssertTargetUnavailable);
        await Client.WaitAssertion(() =>
        {
            var chart = GetWindow<SurgeryChartWindow>();
            chart.SelectDollPart(TargetBodyPart.Head);
            chart.SelectOperation(RemoveBrain);
        });
        await RunTicks(20);
        await Server.WaitAssertion(() =>
        {
            var plan = SEntMan.GetComponent<ArcaneSurgeryPlanComponent>(SPlayer);
            Assert.That(plan.Part, Is.EqualTo(head));
            Assert.That(plan.Surgery, Is.EqualTo(RemoveBrain));
            Assert.That(SEntMan.GetComponent<TargetingComponent>(SPlayer).Target, Is.EqualTo(TargetBodyPart.Head));
        });
        await Interact();
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<IncisionOpenComponent>(head), Is.True));

        async Task SelectHudTarget(TargetBodyPart target)
        {
            await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new ChangeTargetMessage(target)));
            await RunTicks(20);
        }

        void AssertTargetUnavailable()
        {
            var chart = GetWindow<SurgeryChartWindow>();
            var empty = chart.FindControl<Label>("Empty");
            Assert.That(chart.Doll.Selected, Is.Null);
            Assert.That(chart.Operations.Visible, Is.False);
            Assert.That(empty.Visible, Is.True);
            Assert.That(empty.Text, Is.EqualTo(Loc.GetString("arcane-surgery-chart-target-unavailable")));
        }
    }

    [Test]
    public async Task EngineeringStepShowsItsToolAndActivationRequirement()
    {
        var closeShell = new EntProtoId("ArcaneSurgeryCloseRoboticShell");
        var patient = await OpenChart("MobIPC");
        await Server.WaitAssertion(() =>
        {
            var torso = SEntMan.System<BodySystem>().GetOrgan(patient, Torso)!.Value;
            SEntMan.AddComponent<ArcaneRoboticShellUnscrewedComponent>(torso);
        });
        await RunTicks(20);
        await PlaceInHands("Welder", enableToggleable: false);
        await RunTicks(12);
        await Client.WaitAssertion(() =>
        {
            var chart = GetWindow<SurgeryChartWindow>();
            chart.SelectDollPart(TargetBodyPart.Chest);
            chart.SelectOperation(closeShell);
            var row = Row(chart, closeShell);
            Assert.That(row.NextLabel.Text, Does.Contain(Loc.GetString("tool-quality-welding-tool-name")));
            Assert.That(row.BlockReason.Text, Is.EqualTo(Loc.GetString("surgery-tool-turn-on")));
        });
    }

    [Test]
    public async Task PassiveChartRefreshDoesNotRepeatOnEachFrame()
    {
        await OpenChart("MobHuman");
        var profiler = Client.ResolveDependency<ProfManager>();
        var original = false;
        long start = 0;
        var cfg = Client.CfgMan;
        await Client.WaitPost(() =>
        {
            original = cfg.GetCVar(Robust.Shared.CVars.ProfEnabled);
            cfg.SetCVar(Robust.Shared.CVars.ProfEnabled, true);
            start = profiler.Buffer.LogWriteOffset;
        });
        try
        {
            await Pair.RunSeconds(1);
            var refreshes = 0;
            var eligibilityCalls = 0;
            await Client.WaitAssertion(() =>
            {
                var callsId = profiler.GetStringIdx("Surgery chart eligibility predicates");
                var groupId = profiler.GetStringIdx("Surgery chart refresh");
                Assert.That(callsId, Is.Not.Null);
                Assert.That(groupId, Is.Not.Null);
                var buffer = profiler.Buffer;
                for (var i = Math.Max(start, buffer.LogWriteOffset - buffer.LogBuffer.LongLength);
                     i < buffer.LogWriteOffset; i++)
                {
                    var entry = buffer.Log(i);
                    if (entry.Type == ProfLogType.Value && entry.Value.StringId == callsId)
                        eligibilityCalls += entry.Value.Value.Int32;
                    if (entry.Type == ProfLogType.GroupEnd && entry.GroupEnd.StringId == groupId)
                        refreshes++;
                }

                Assert.That(refreshes, Is.InRange(5, 9));
                Assert.That(eligibilityCalls, Is.Positive);
            });
            TestContext.Out.WriteLine($"Surgery chart: {refreshes} passive refreshes and {eligibilityCalls} eligibility checks per simulated second.");
        }
        finally
        {
            await Client.WaitPost(() => cfg.SetCVar(Robust.Shared.CVars.ProfEnabled, original));
        }
    }

    // Arcane-Start
    [Test]
    public async Task ToollessStepDoesNotAdvertiseAnEmptyHand()
    {
        var patient = await OpenChart("MobHuman");
        await Server.WaitPost(() =>
        {
            var torso = SEntMan.System<BodySystem>().GetOrgan(patient, Torso)!.Value;
            SEntMan.EnsureComponent<IncisionOpenComponent>(torso);
            SEntMan.EnsureComponent<SkinRetractedComponent>(torso);
            SEntMan.EnsureComponent<BonesSawedComponent>(torso);
            SEntMan.EnsureComponent<BonesOpenComponent>(torso);
        });
        await RunTicks(20);
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<SurgeryChartWindow>();
            window.SelectOperation(CavityImplant);
            Assert.That(Row(window, CavityImplant).NextLabel.Text, Does.Contain("No tool required"));
        });

        await PlaceInHands("Crowbar");
        await RunTicks(12);
        await Client.WaitAssertion(() =>
        {
            var row = Row(GetWindow<SurgeryChartWindow>(), CavityImplant);
            Assert.That(row.NextLabel.Text, Does.Contain("No tool required"));
            Assert.That(row.BlockReason.Visible, Is.False);
        });
    }
    // Arcane-End

    private async Task<EntityUid> OpenChart(string prototype)
    {
        var target = await SpawnTarget(prototype);
        var patient = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            patient = SEntMan.GetEntity(target);
            Assert.That(SEntMan.System<StandingStateSystem>().Down(patient, force: true), Is.True);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(patient, SurgeryUIKey.Key, SPlayer);
        });
        await RunTicks(15);
        await Client.WaitAssertion(() => Assert.That(GetWindow<SurgeryChartWindow>().Doll.Visible, Is.True));
        return patient;
    }

    private SurgeryChartRow Row(SurgeryChartWindow window, EntProtoId id)
        => window.Operations.Children.OfType<SurgeryChartRow>()
            .Single(row => row.OperationName.Text == Client.ResolveDependency<IPrototypeManager>().Index(id).Name);
}
