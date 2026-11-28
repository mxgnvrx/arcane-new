using Content.Arcane.Shared.Surgery;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Steps.Parts;
using Content.Server.Electrocution;
using Content.Server.Research.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Mind;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared.Research.Prototypes;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.IntegrationTests.Tests._Arcane;

// Arcane-Start
public sealed partial class SurgeryBiowareTest : InteractionTest
{
    private static readonly ProtoId<OrganCategoryPrototype> Torso = "Torso";
    private static readonly ProtoId<NpcFactionPrototype> Crew = "NanoTrasen";
    private static readonly ProtoId<NpcFactionPrototype> InteQ = "InteQ";
    private static readonly EntProtoId Veins = "SurgeryVeinThreading";
    private static readonly EntProtoId Splicing = "SurgeryNerveSplicing";
    private static readonly EntProtoId Grounding = "SurgeryNerveGrounding";
    private static readonly EntProtoId InciseStep = "SurgeryStepInciseOrgans";
    private static readonly EntProtoId ReinforceStep = "SurgeryStepThreadVeins";
    private static readonly EntProtoId SpliceStep = "SurgeryStepSpliceNerves";
    private static readonly EntProtoId GroundStep = "SurgeryStepGroundNerves";
    private static readonly ProtoId<TechnologyPrototype> Experimental = "ExperimentalSurgery";

    private EntityUid PrepareTorso(EntityUid patient, bool open = true)
    {
        var torso = SEntMan.System<BodySystem>().GetOrgan(patient, Torso)!.Value;
        Assert.That(SEntMan.System<StandingStateSystem>().Down(patient, playSound: false, force: true));
        if (open)
        {
            SEntMan.EnsureComponent<IncisionOpenComponent>(torso);
            SEntMan.EnsureComponent<SkinRetractedComponent>(torso);
            SEntMan.EnsureComponent<BonesSawedComponent>(torso);
            SEntMan.EnsureComponent<BonesOpenComponent>(torso);
            SEntMan.EnsureComponent<ArcaneBiowareOrgansIncisedComponent>(torso);
        }
        return torso;
    }

    private void ExpectStep(EntityUid patient, EntityUid torso, EntProtoId operation, EntProtoId step,
        StepInvalidReason expected = StepInvalidReason.None, EntityUid? surgeon = null)
    {
        var accepted = SEntMan.System<SurgerySystem>().TryDoSurgeryStep(patient, torso, surgeon ?? SPlayer, operation, step, out var result);
        Assert.That(result, Is.EqualTo(expected), $"{operation}/{step} accepted={accepted}");
        Assert.That(accepted, Is.EqualTo(expected == StepInvalidReason.None));
    }

    private EntityUid CreateCrewResearch()
    {
        var center = MapData.GridCoords.Offset(new Vector2(0.5f, 0.5f));
        var station = SEntMan.SpawnAttachedTo("TestStation", center);
        SEntMan.System<ServerStationSystem>().AddGridToStation(station, MapData.Grid);

        var userId = ServerSession!.UserId;
        var minds = SEntMan.System<SharedMindSystem>();
        var mind = minds.GetOrCreateMind(userId);
        minds.TransferTo(mind, SPlayer);
        var jobs = SEntMan.System<ServerStationJobsSystem>();
        Assert.That(jobs.TrySetJobSlot(station, "Passenger", 1, createSlot: true));
        Assert.That(jobs.TryAssignJob(station, "Passenger", userId));
        SEntMan.System<NpcFactionSystem>().AddFaction(SPlayer, Crew);
        return SEntMan.SpawnAttachedTo("ResearchAndDevelopmentServer", center);
    }

    [Test]
    public async Task LiveCrewResearchUnlocksBiowareAndVesselsReduceBloodLoss()
    {
        var patient = ToServer(await SpawnTarget("MobHuman"));
        var control = ToServer(await SpawnTarget("MobHuman"));
        var ipc = ToServer(await SpawnTarget("MobIPC"));
        EntityUid torso = default;

        await Server.WaitAssertion(() =>
        {
            torso = PrepareTorso(patient, open: false);
            var research = SEntMan.System<ResearchSystem>();
            var crewServer = CreateCrewResearch();
            var center = MapData.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var factionServer = SEntMan.SpawnAttachedTo("ArcaneInteQResearchAndDevelopmentServer", center);
            research.AddTechnology(factionServer, Experimental);
            SEntMan.System<NpcFactionSystem>().AddFaction(SPlayer, InteQ);

            // An already researched faction server must not override a crew assignment.
            ExpectStep(patient, torso, Veins, ReinforceStep, StepInvalidReason.SurgeryInvalid);
            research.AddTechnology(crewServer, Experimental);
            ExpectStep(patient, torso, Veins, ReinforceStep, StepInvalidReason.MissingPreviousSteps);
            Assert.That(SEntMan.System<StandingStateSystem>().Down(ipc, playSound: false, force: true));
            var ipcTorso = SEntMan.System<BodySystem>().GetOrgan(ipc, Torso)!.Value;
            ExpectStep(ipc, ipcTorso, Veins, ReinforceStep, StepInvalidReason.SurgeryInvalid);

            // Open the natural prerequisites, then run the production surgery DoAfter.
            SEntMan.EnsureComponent<IncisionOpenComponent>(torso);
            SEntMan.EnsureComponent<SkinRetractedComponent>(torso);
            SEntMan.EnsureComponent<BonesSawedComponent>(torso);
            SEntMan.EnsureComponent<BonesOpenComponent>(torso);
            ExpectStep(patient, torso, Veins, ReinforceStep, StepInvalidReason.MissingPreviousSteps);
        });

        await PlaceInHands("Scalpel");
        await Server.WaitAssertion(() => ExpectStep(patient, torso, Veins, InciseStep));
        await AwaitDoAfters();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ArcaneBiowareOrgansIncisedComponent>(torso));
            ExpectStep(patient, torso, Veins, ReinforceStep);
        });

        await AwaitDoAfters();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ArcaneReinforcedVesselsComponent>(patient));
            ExpectStep(patient, torso, Veins, ReinforceStep, StepInvalidReason.SurgeryInvalid);
            var blood = SEntMan.System<BloodstreamSystem>();
            float Bleed(EntityUid who)
            {
                var before = blood.GetBloodLevel(who);
                Assert.That(blood.TryModifyBleedAmount(who, 10));
                blood.TickBleed((who, SEntMan.GetComponent<BloodstreamComponent>(who)));
                return before - blood.GetBloodLevel(who);
            }

            var normal = Bleed(control);
            Assert.That(normal, Is.GreaterThan(0));
            Assert.That(Bleed(patient), Is.EqualTo(normal * 0.25f).Within(0.00001f));
        });
    }

    [Test]
    public async Task SplicingReducesStunAndStaminaDamageAndExcludesGrounding()
    {
        var patient = ToServer(await SpawnTarget("MobHuman"));
        var control = ToServer(await SpawnTarget("MobHuman"));
        EntityUid torso = default;

        await Server.WaitAssertion(() =>
        {
            var crewServer = CreateCrewResearch();
            SEntMan.System<ResearchSystem>().AddTechnology(crewServer, Experimental);
            torso = PrepareTorso(patient);
            ExpectStep(patient, torso, Splicing, SpliceStep);
        });

        await AwaitDoAfters();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ArcaneSplicedNervesComponent>(patient));
            ExpectStep(patient, torso, Grounding, GroundStep, StepInvalidReason.SurgeryInvalid);
            ExpectStep(patient, torso, Splicing, SpliceStep, StepInvalidReason.SurgeryInvalid);

            var stamina = SEntMan.System<SharedStaminaSystem>();
            stamina.TakeStaminaDamage(control, 20, visual: false);
            stamina.TakeStaminaDamage(patient, 20, visual: false);
            Assert.That(stamina.GetStaminaDamage(control), Is.GreaterThan(0));
            Assert.That(stamina.GetStaminaDamage(patient), Is.EqualTo(stamina.GetStaminaDamage(control) * 0.8).Within(0.01));

            var stun = SEntMan.System<SharedStunSystem>();
            Assert.That(stun.TryUpdateParalyzeDuration(control, TimeSpan.FromSeconds(6)));
            Assert.That(stun.TryUpdateParalyzeDuration(patient, TimeSpan.FromSeconds(6)));
            var status = SEntMan.System<StatusEffectsSystem>();
            Assert.That(status.TryGetTime(control, SharedStunSystem.StunId, out var normal));
            Assert.That(status.TryGetTime(patient, SharedStunSystem.StunId, out var modified));
            Assert.That(normal.EndEffectTime - modified.EndEffectTime, Is.EqualTo(TimeSpan.FromSeconds(3)));
        });
    }

    [Test]
    public async Task FactionSurgeonInstallsGroundingWhichAllowsActionsDuringShocks()
    {
        var patient = ToServer(await SpawnTarget("MobHuman"));
        EntityUid torso = default;

        await Server.WaitAssertion(() =>
        {
            var center = MapData.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var factionServer = SEntMan.SpawnAttachedTo("ArcaneInteQResearchAndDevelopmentServer", center);
            SEntMan.System<ResearchSystem>().AddTechnology(factionServer, Experimental);

            torso = PrepareTorso(patient);
            ExpectStep(patient, torso, Grounding, GroundStep, StepInvalidReason.SurgeryInvalid);
            SEntMan.System<NpcFactionSystem>().AddFaction(SPlayer, InteQ);
            ExpectStep(patient, torso, Grounding, GroundStep);
        });

        await AwaitDoAfters();
        var control = ToServer(await SpawnTarget("MobHuman"));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ArcaneGroundedNervesComponent>(patient));
            ExpectStep(patient, torso, Splicing, SpliceStep, StepInvalidReason.SurgeryInvalid);
            var damage = SEntMan.System<DamageableSystem>();
            var doAfter = SEntMan.System<SharedDoAfterSystem>();
            var shock = SEntMan.System<ElectrocutionSystem>();

            void CheckShock(EntityUid who, DoAfterStatus expected, out float amount)
            {
                var args = new DoAfterArgs(SEntMan, who, TimeSpan.FromSeconds(10), new BiowareTestDoAfterEvent(), who)
                {
                    BreakOnDamage = true,
                    BreakOnMove = false,
                    NeedHand = false,
                    // This probe measures interruption by damage, independently of existing mob interaction blockers.
                    RequireCanInteract = false,
                };
                Assert.That(doAfter.TryStartDoAfter(args, out var id), Is.True, $"The shock probe must start for {who}.");
                var initial = damage.GetTotalDamage(who);
                Assert.That(shock.TryDoElectrocution(who, null, 16, TimeSpan.FromSeconds(2), false, siemensCoefficient: 3));
                amount = (damage.GetTotalDamage(who) - initial).Float();
                Assert.That(doAfter.GetStatus(id), Is.EqualTo(expected));
            }

            // Even a conductance high enough to stun after quartering must not stun or stop a grounded character.
            CheckShock(control, DoAfterStatus.Cancelled, out var baseline);
            CheckShock(patient, DoAfterStatus.Running, out var grounded);
            var status = SEntMan.System<StatusEffectsSystem>();
            Assert.That(status.TryGetStatusEffect(control, SharedStunSystem.StunId, out _), Is.True);
            Assert.That(status.TryGetStatusEffect(patient, SharedStunSystem.StunId, out _), Is.False);
            Assert.That(baseline, Is.GreaterThan(0));
            Assert.That(grounded, Is.EqualTo(baseline * 0.25f).Within(0.01f));
        });
    }

    [Test]
    public async Task IpcNerveUpgradeRequiresEngineeringAccessAndExcludesItsAlternative()
    {
        var patient = ToServer(await SpawnTarget("MobIPC"));
        var organic = ToServer(await SpawnTarget("MobHuman"));
        var ipcSplicing = new EntProtoId("SurgeryNerveSplicingIpc");
        var ipcGrounding = new EntProtoId("SurgeryNerveGroundingIpc");
        var openShell = new EntProtoId("ArcaneSurgeryOpenRoboticShell");
        var openEndoskeleton = new EntProtoId("ArcaneSurgeryOpenEndoskeleton");
        EntityUid torso = default;
        await Server.WaitAssertion(() =>
        {
            var crewServer = CreateCrewResearch();
            SEntMan.System<ResearchSystem>().AddTechnology(crewServer, Experimental);
            torso = PrepareTorso(patient, open: false);
            var organicTorso = PrepareTorso(organic);
            ExpectStep(organic, organicTorso, ipcSplicing, SpliceStep, StepInvalidReason.SurgeryInvalid);
            ExpectStep(patient, torso, Splicing, SpliceStep, StepInvalidReason.SurgeryInvalid);
            ExpectStep(patient, torso, Veins, ReinforceStep, StepInvalidReason.SurgeryInvalid);
            ExpectStep(patient, torso, ipcSplicing, SpliceStep, StepInvalidReason.MissingPreviousSteps);
        });

        async Task OpenWith(EntProtoId operation, EntProtoId step, string tool)
        {
            await PlaceInHands(tool);
            await Server.WaitAssertion(() => ExpectStep(patient, torso, operation, step));
            await AwaitDoAfters();
        }

        await OpenWith(openShell, "ArcaneSurgeryStepUnscrewShell", "Screwdriver");
        await OpenWith(openShell, "ArcaneSurgeryStepOpenHatch", "Crowbar");
        await OpenWith(openShell, "ArcaneSurgeryStepPrepareElectronics", "Multitool");
        await OpenWith(openEndoskeleton, "ArcaneSurgeryStepUnwrenchEndoskeleton", "Wrench");
        await Server.WaitAssertion(() => ExpectStep(patient, torso, ipcSplicing, SpliceStep));
        await AwaitDoAfters();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ArcaneSplicedNervesComponent>(patient));
            ExpectStep(patient, torso, ipcGrounding, GroundStep, StepInvalidReason.SurgeryInvalid);
        });
    }

    [Serializable, NetSerializable]
    private sealed partial class BiowareTestDoAfterEvent : SimpleDoAfterEvent;
}
// Arcane-End
