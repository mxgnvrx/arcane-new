#nullable enable
using System.Linq;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Destructible;
using Content.Server.Power.EntitySystems;
using Content.Server.Silicons.StationAi;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using RecoveryAction = Content.Shared.DoAfter.DoAfter;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Intellicard;
using Content.Shared.Lock;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Silicons.StationAi;
using Content.Shared.SurveillanceCamera;
using Content.Shared.Verbs;
using Content.Shared.Wires;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private EntityUid SpawnSnapshotServer(string prototype = "ResearchAndDevelopmentServer", int offset = 1, bool powered = true)
    {
        var server = SpawnInSector(prototype, offset);
        if (powered)
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(server, false);
        return server;
    }

    private Verb? FindSnapshotPrepareVerb(EntityUid server)
    {
        var verbs = SEntMan.System<SharedVerbSystem>();
        var label = Loc.GetString("malf-ai-snapshot-prepare", ("cost", MalfAiRuleSystem.SnapshotCost));
        var matches = verbs.GetLocalVerbs(server, _brain, typeof(AlternativeVerb))
            .Where(v => v.Text == label)
            .ToList();
        Assert.That(matches, Has.Count.LessThanOrEqualTo(1), "Station server must not expose duplicate snapshot verbs.");
        return matches.SingleOrDefault();
    }

    private void PrepareSnapshotViaVerb(EntityUid server)
    {
        var verb = FindSnapshotPrepareVerb(server);
        Assert.That(verb, Is.Not.Null);
        SEntMan.System<SharedVerbSystem>().ExecuteVerb(verb!, _brain, server);
    }

    private RecoveryAction StartSnapshotPurge(EntityUid server, int offset = 1)
    {
        var user = SpawnInSector("MobHuman", offset);
        var tool = SpawnInSector("Multitool", offset);
        Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, tool), Is.True);
        var verbs = SEntMan.System<SharedVerbSystem>();
        var label = Loc.GetString("malf-ai-snapshot-purge");
        var verb = verbs.GetLocalVerbs(server, user, typeof(AlternativeVerb)).Single(v => v.Text == label);
        verbs.ExecuteVerb(verb, user, server);
        return RunningToolAction(user, tool, server);
    }

    private int SnapshotCountIntellicards()
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<IntellicardComponent>();
        while (query.MoveNext(out _, out _))
            count++;
        return count;
    }

    private int SnapshotCountRoles()
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<MalfAiRoleComponent>();
        while (query.MoveNext(out _, out _))
            count++;
        return count;
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SnapshotEvacuatesSameBrainToIntellicardOnCoreDestruction(bool breakageThreshold)
    {
        await StartSabotage();
        EntityUid server = default;
        EntityUid backupServer = default;
        var cpuAfterPrepare = 0;

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("ResearchAndDevelopmentServer", offset: 1);
            backupServer = SpawnSnapshotServer("CrewMonitoringServer", offset: 2);
            _role.Cpu = 50;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            var spentBefore = _rule.CpuSpent;
            PrepareSnapshotViaVerb(server);
            cpuAfterPrepare = _role.Cpu;

            Assert.That(cpuAfterPrepare, Is.EqualTo(50 - MalfAiRuleSystem.SnapshotCost));
            Assert.That(DeceptionState().SnapshotStored, Is.True);
            Assert.That(_rule.CpuSpent, Is.EqualTo(spentBefore + MalfAiRuleSystem.SnapshotCost));
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.True);
            Assert.That(FindSnapshotPrepareVerb(backupServer), Is.Null, "Only one snapshot may be armed at a time.");

            var nearby = SpawnInSector("MobHuman", offset: 1);
            var examine = SEntMan.System<ExamineSystemShared>();
            var clue = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-snapshot-examine"));
            var details = Loc.GetString("malf-ai-snapshot-examine-details");
            Assert.That(examine.GetExamineText(server, nearby).ToString(), Does.Contain(clue).And.Contain(details));

            StartFinale();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.Links, Has.Count.EqualTo(1));

            if (breakageThreshold)
            {
                SEntMan.System<DamageableSystem>().ChangeDamage(
                    _core,
                    new DamageSpecifier { DamageDict = { ["Blunt"] = 450 } },
                    ignoreResistances: true);
            }
            else
            {
                Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
            }
        });
        await RunTicksSync(5);

        EntityUid rescuedCard = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(_brain), Is.True);
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(_brain), Is.True);
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(_brain));

            var mind = SComp<MindComponent>(_mind);
            Assert.That(mind.OwnedEntity, Is.EqualTo(_brain));
            Assert.That(mind.CurrentEntity, Is.EqualTo(_brain));
            Assert.That(mind.VisitingEntity, Is.Null);
            Assert.That(SnapshotCountRoles(), Is.EqualTo(1), "Snapshot must never clone the Malf AI role.");
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind, out var role), Is.True);
            Assert.That(role!.Value.Owner, Is.EqualTo(_rule.Role));

            Assert.That(SEntMan.System<SharedContainerSystem>().TryGetContainingContainer(_brain, out var container), Is.True);
            rescuedCard = container!.Owner;
            Assert.That(SEntMan.HasComponent<IntellicardComponent>(rescuedCard), Is.True);
            Assert.That(SnapshotCountIntellicards(), Is.EqualTo(1));
            Assert.That(SComp<TransformComponent>(rescuedCard).Coordinates,
                Is.EqualTo(SComp<TransformComponent>(server).Coordinates));

            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(ActionCount(_brain), Is.Zero);
            Assert.That(_rule.SnapshotUsed, Is.True);
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(cpuAfterPrepare - MalfAiRuleSystem.SnapshotActivationCpuLoss(cpuAfterPrepare)));

            if (!breakageThreshold)
                Assert.That(SEntMan.Deleted(_core), Is.True);

            var replacementCore = SpawnAtCenter("PlayerStationAiEmpty");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(replacementCore, false);
            Remove(_brain);
            Insert(replacementCore);
            _core = replacementCore;
            _role.Cpu = 60;
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(FindSnapshotPrepareVerb(backupServer), Is.Null, "Used snapshot must remain one-time.");
            Assert.That(SEntMan.System<MalfAiRuleSystem>().TryPrepareSnapshot(_brain, backupServer), Is.False);
            Assert.That(_role.Cpu, Is.EqualTo(60));
        });
    }

    [Test]
    public async Task SnapshotMultitoolPurgeErasesBackupAndCancelsCompetingEngineer()
    {
        await StartSabotage();
        EntityUid server = default;
        RecoveryAction first = null!;
        RecoveryAction second = null!;

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("TelecomServer", offset: 1);
            _role.Cpu = 40;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));

            var closedUser = SpawnInSector("MobHuman", offset: 1);
            var closedTool = SpawnInSector("Multitool", offset: 1);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(closedUser, closedTool), Is.True);
            var label = Loc.GetString("malf-ai-snapshot-purge");
            var verbs = SEntMan.System<SharedVerbSystem>();
            Assert.That(verbs.GetLocalVerbs(server, closedUser, typeof(AlternativeVerb)).Any(v => v.Text == label), Is.False,
                "Purging a snapshot must require an open maintenance panel.");

            Assert.That(SEntMan.System<SharedWiresSystem>().TogglePanel(server, SComp<WiresPanelComponent>(server), true), Is.True);
            first = StartSnapshotPurge(server, offset: 1);
        });
        await RunSeconds(1);

        await Server.WaitAssertion(() =>
        {
            AssertRunning(first);
            second = StartSnapshotPurge(server, offset: 2);
        });
        await RunSeconds((float) first.Args.Delay.TotalSeconds - 0.75f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(first.Completed, Is.True);
            Assert.That(first.Cancelled, Is.False);
            Assert.That(second.Cancelled, Is.True);
            Assert.That(second.Completed, Is.False);
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
            Assert.That(_role.Cpu, Is.GreaterThanOrEqualTo(MalfAiRuleSystem.SnapshotCost));
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
            Assert.That(SEntMan.System<MalfAiRuleSystem>().TryPrepareSnapshot(_brain, server), Is.False);
            Assert.That(DeceptionState().SnapshotSpent, Is.True);
            Assert.That(DeceptionState().SnapshotStored, Is.False);

            Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SnapshotCountIntellicards(), Is.Zero);
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(SEntMan.Deleted(_brain), Is.True);
        });
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task SnapshotExpiresOnTransferEvenIfAssignmentSurvives(bool missingContainer, bool paused)
    {
        await StartSabotage();
        EntityUid server = default;
        await Server.WaitAssertion(() => server = SpawnSnapshotServer());
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));
            var uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            var meta = SEntMan.System<MetaDataSystem>();
            meta.SetEntityPaused(uid, paused);
            if (missingContainer)
                SEntMan.RemoveComponent<MindContainerComponent>(_brain);

            var minds = SEntMan.System<SharedMindSystem>();
            minds.TransferTo(_mind, null, createGhost: true);
            var ghost = SComp<MindComponent>(_mind).OwnedEntity;
            Assert.That(ghost, Is.Not.Null);
            Assert.That(SEntMan.HasComponent<GhostComponent>(ghost!.Value), Is.True);
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.True);
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
            Assert.That(_rule.SnapshotRecorded, Is.True);
            Assert.That(_rule.SnapshotUsed, Is.False);

            minds.TransferTo(_mind, _brain);
            meta.SetEntityPaused(uid, false);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Brain, Is.EqualTo(_brain));
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
        });
    }

    [Test]
    public async Task PausedVisitReleasesControlButKeepsSnapshotOnOriginalBrain()
    {
        await StartSabotage();
        EntityUid server = default;
        await Server.WaitAssertion(() => server = SpawnSnapshotServer());
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            var uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            var meta = SEntMan.System<MetaDataSystem>();
            var window = _rule.Window;
            Assert.That(window, Is.Not.Null);
            meta.SetEntityPaused(uid, true);
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Shop!.Value)!.Value,
                predicted: false), Is.False);
            Assert.That(Actions.PerformAction(_brain, Actions.GetAction(_rule.Capture!.Value)!.Value,
                new MalfAiCaptureEvent { Target = _apc }, predicted: false), Is.False);
            Assert.That(_rule.Window, Is.SameAs(window));

            var minds = SEntMan.System<SharedMindSystem>();
            var body = SpawnAtCenter("MobHuman");
            minds.Visit(_mind, body);
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(body));
            Assert.That(SComp<MindComponent>(_mind).OwnedEntity, Is.EqualTo(_brain));
            Assert.That(_rule.Brain, Is.Null);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(ActionCount(_brain), Is.Zero);
            Assert.That(ActionCount(body), Is.Zero);
            minds.UnVisit(_mind);
            Assert.That(ServerSession.AttachedEntity, Is.EqualTo(_brain));
            Assert.That(ActionCount(_brain), Is.Zero);
            meta.SetEntityPaused(uid, false);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ActionCount(_brain), Is.EqualTo(2));
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.True);
        });
    }

    [Test]
    public async Task SnapshotExpiresWhenMindLeavesCardedBrain()
    {
        await StartSabotage();
        EntityUid server = default;
        await Server.WaitAssertion(() => server = SpawnSnapshotServer());
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            Remove(_brain);
            Insert(SpawnAtCenter("Intellicard"));
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));
            var body = SpawnAtCenter("MobHuman");
            SEntMan.System<SharedMindSystem>().TransferTo(_mind, body);
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(body));
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.False);
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(_rule.SnapshotRecorded, Is.True);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
        });
    }

    [Test]
    public async Task RestoringAiJobDoesNotRestoreRemovedMalfRoleOrSnapshot()
    {
        await StartSabotage();
        EntityUid server = default;
        await Server.WaitAssertion(() => server = SpawnSnapshotServer());
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            Roles.MindAddJobRole(_mind, jobPrototype: "Passenger");
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertNoRole();
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
            Roles.MindAddJobRole(_mind, jobPrototype: "StationAi");
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(_brain));
            AssertNoRole();
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SnapshotHostLossPreventsSameTickRescueAndRearming(bool breakOnly)
    {
        await StartSabotage();
        EntityUid server = default, spare = default;
        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer();
            spare = SpawnSnapshotServer("CrewMonitoringServer", offset: 2);
            _role.Cpu = 60;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            var stale = FindSnapshotPrepareVerb(spare);
            Assert.That(stale, Is.Not.Null);
            PrepareSnapshotViaVerb(server);
            var destructible = SEntMan.System<DestructibleSystem>();
            if (breakOnly)
                destructible.BreakEntity(server);
            else
                Assert.That(destructible.DestroyEntity(server), Is.True);

            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(FindSnapshotPrepareVerb(spare), Is.Null);
            SEntMan.System<SharedVerbSystem>().ExecuteVerb(stale!, _brain, spare);
            Assert.That(_role.Cpu, Is.EqualTo(60 - MalfAiRuleSystem.SnapshotCost));
            Assert.That(destructible.DestroyEntity(_core), Is.True);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(_rule.SnapshotRecorded, Is.True);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SnapshotCountIntellicards(), Is.Zero);
            Assert.That(SEntMan.Deleted(_brain), Is.True);
        });
    }

    [Test]
    public async Task SnapshotStopsAdvertisingRescueAfterVictory()
    {
        await StartSabotage();
        EntityUid server = default;
        await Server.WaitAssertion(() => server = SpawnSnapshotServer());
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            _rule.TransmissionDuration = 0.1f;
            StartFinale();
        });
        await RunSeconds(0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
            var nearby = SpawnInSector("MobHuman");
            var clue = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-snapshot-examine"));
            Assert.That(SEntMan.System<ExamineSystemShared>().GetExamineText(server, nearby).ToString(),
                Does.Not.Contain(clue));
            Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(SnapshotCountIntellicards(), Is.Zero));
    }

    [Test]
    public async Task SnapshotPreparationAndActivationValidateOwnershipStateVisibilityAccessAndPower()
    {
        await StartSabotage();
        var foreignMap = await Pair.CreateTestMap();
        EntityUid server = default;
        EntityUid foreignServer = default;
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        var xform = SEntMan.System<SharedTransformSystem>();
        var cameras = SEntMan.System<SharedSurveillanceCameraSystem>();
        var access = SEntMan.System<AccessReaderSystem>();
        var malf = SEntMan.System<MalfAiRuleSystem>();

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("ResearchAndDevelopmentServer", offset: 1);
            CreateTestStation(foreignMap.Grid);
            foreignServer = SEntMan.SpawnAttachedTo("ResearchAndDevelopmentServer", foreignMap.GridCoords);
            power.SetNeedsPower(foreignServer, false);
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            // Non-server and foreign-station targets fail.
            _role.Cpu = 40;
            Assert.That(FindSnapshotPrepareVerb(_apc), Is.Null);
            Assert.That(malf.TryPrepareSnapshot(_brain, _apc), Is.False);
            Assert.That(FindSnapshotPrepareVerb(foreignServer), Is.Null);
            Assert.That(malf.TryPrepareSnapshot(_brain, foreignServer), Is.False);

            // Insufficient CPU fails.
            _role.Cpu = MalfAiRuleSystem.SnapshotCost - 1;
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
            Assert.That(malf.TryPrepareSnapshot(_brain, server), Is.False);
            _role.Cpu = 40;

            // Unpowered server fails.
            power.SetPowerDisabled(server, true);
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
            Assert.That(malf.TryPrepareSnapshot(_brain, server), Is.False);
            power.SetPowerDisabled(server, false);

            // Unanchored server fails.
            xform.Unanchor(server, SComp<TransformComponent>(server));
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
            Assert.That(malf.TryPrepareSnapshot(_brain, server), Is.False);
            Assert.That(xform.AnchorEntity(server, SComp<TransformComponent>(server)), Is.True);

            // Lost camera visibility fails.
            cameras.SetActive(_camera, false);
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
            Assert.That(malf.TryPrepareSnapshot(_brain, server), Is.False);
            cameras.SetActive(_camera, true);

            // Denied access reader fails.
            var reader = SEntMan.EnsureComponent<AccessReaderComponent>(server);
            access.SetDenyTags((server, reader), ["Engineering"]);
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
            Assert.That(malf.TryPrepareSnapshot(_brain, server), Is.False);
            access.ClearDenyTags((server, reader));

            // Cured rule fails.
            _rule.Cured = true;
            Assert.That(FindSnapshotPrepareVerb(server), Is.Null);
            Assert.That(malf.TryPrepareSnapshot(_brain, server), Is.False);
            _rule.Cured = false;

            // Valid preparation succeeds.
            PrepareSnapshotViaVerb(server);
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));

            // If server loses power before core destruction, activation must not trigger.
            power.SetPowerDisabled(server, true);
            Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SnapshotCountIntellicards(), Is.Zero);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(SEntMan.Deleted(_brain), Is.True);
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task SnapshotActivationRejectsEmpCureCameraLossAndPowerBackup(int mode)
    {
        await StartSabotage();
        EntityUid server = default;

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("CrewMonitoringServer", offset: 1);
            _role.Cpu = 40;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));

            switch (mode)
            {
                case 0:
                    Assert.That(SEntMan.System<SharedEmpSystem>().TryEmpEffects(server, 0, TimeSpan.FromSeconds(30)), Is.True);
                    break;
                case 1:
                    _rule.Cured = true;
                    break;
                case 2:
                    SEntMan.System<SharedSurveillanceCameraSystem>().SetActive(_camera, false);
                    break;
                case 3:
                    SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(_core, true);
                    SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
                    break;
            }
        });

        if (mode == 3)
            await RunSeconds(1.2f);

        await Server.WaitAssertion(() =>
        {
            if (mode == 3)
                Assert.That(_rule.BackupUntil, Is.Not.Null);

            Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SnapshotCountIntellicards(), Is.Zero);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(SEntMan.Deleted(_brain), Is.True);
        });
    }

    [Test]
    public async Task QueuedRuleDeletionBlocksSameTickSnapshotRescue()
    {
        await StartSabotage();
        EntityUid server = default;
        await Server.WaitAssertion(() => server = SpawnSnapshotServer());
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            SEntMan.QueueDeleteEntity(Ticker.GetActiveGameRules(Rule).Single());
            Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
            Assert.That(SnapshotCountIntellicards(), Is.Zero);
            Assert.That(_rule.SnapshotUsed, Is.False);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_brain), Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
        });
    }

    [Test]
    public async Task SnapshotDoesNotInterceptNormalCardPurgeOrAdminDelete()
    {
        await StartSabotage();
        EntityUid server = default;
        EntityUid card = default;
        EntityUid console = default;
        var cpuAfterPrepare = 0;

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("ResearchAndDevelopmentServer", offset: 1);
            console = SpawnInSector("StationAiFixerComputer", offset: 2);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
            SEntMan.System<LockSystem>().Unlock(console, null);
            _role.Cpu = 40;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            cpuAfterPrepare = _role.Cpu;

            // Normal intellicard extraction must not trigger snapshot rescue or CPU loss.
            card = SpawnAtCenter("Intellicard");
            Remove(_brain);
            Insert(card);
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));
            Assert.That(_role.Cpu, Is.EqualTo(cpuAfterPrepare));
            Assert.That(SnapshotCountIntellicards(), Is.EqualTo(1));

            // AI restoration console purge must not be intercepted by the snapshot.
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(console, "station_ai_holder", card, user: null), Is.True);
            var operatorMob = SpawnInSector("MobHuman", offset: 2);
            var purge = new StationAiFixerConsoleMessage(StationAiFixerConsoleAction.Purge) { Actor = operatorMob };
            SEntMan.EventBus.RaiseLocalEvent(console, purge);
        });
        await RunSeconds(31);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_brain), Is.True);
            Assert.That(SnapshotCountIntellicards(), Is.EqualTo(1), "Purge must not spawn an emergency backup card.");
            Assert.That(_rule.SnapshotUsed, Is.False);

            Assert.That(Ticker.EndGameRule(Ticker.GetActiveGameRules(Rule).Single()), Is.True);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
        });
    }

    [Test]
    public async Task SnapshotDoesNotInterceptAdminCoreDeleteOrRuleCleanup()
    {
        await StartSabotage();
        EntityUid server = default;

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("ResearchAndDevelopmentServer", offset: 1);
            _role.Cpu = 40;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));

            // Raw admin deletion bypasses DestructibleSystem and must never be intercepted.
            SEntMan.QueueDeleteEntity(_core);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SnapshotCountIntellicards(), Is.Zero);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(SEntMan.Deleted(_brain), Is.True);

            EndRoundWithReport();
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
        });
    }

    [Test]
    public async Task SnapshotDoesNotInterceptPowerBackupRetirementOrDeath()
    {
        await StartSabotage();
        EntityUid server = default;
        var power = SEntMan.System<SharedPowerReceiverSystem>();
        var apcs = SEntMan.System<ApcSystem>();

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("CrewMonitoringServer", offset: 1);
            _role.Cpu = 40;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);

            // Standard core power backup must not trigger or be intercepted by snapshot.
            power.SetNeedsPower(_core, true);
            apcs.ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.2f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.BackupUntil, Is.Not.Null);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SnapshotCountIntellicards(), Is.Zero);

            power.SetNeedsPower(_core, false);
            apcs.ApcToggleBreaker(_apc);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.BackupUntil, Is.Null);

            // Player death must not trigger snapshot, and destroying a dead AI's core must not revive it.
            SEntMan.System<MobStateSystem>().ChangeMobState(_brain, MobState.Dead);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SnapshotCountIntellicards(), Is.Zero);

            Assert.That(SEntMan.System<DestructibleSystem>().DestroyEntity(_core), Is.True);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SnapshotCountIntellicards(), Is.Zero);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(SEntMan.Deleted(_brain), Is.True);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SnapshotDoesNotInterceptVoluntaryRetirement(bool won)
    {
        await StartSabotage();
        EntityUid server = default;

        await Server.WaitAssertion(() =>
        {
            server = SpawnSnapshotServer("PdaMessengerServer", offset: 1);
            _role.Cpu = 40;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            Assert.That(_rule.SnapshotServer, Is.EqualTo(server));
            if (won)
            {
                _rule.TransmissionDuration = 0.001f;
                StartFinale();
            }
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            if (won)
                AssertVictory(MalfAiRoute.Extraction);
            SEntMan.System<StationAiSystem>().RetireStationAi(ServerSession!, _brain, _core, _rule.Station, _mind);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SnapshotCountIntellicards(), Is.Zero);
            Assert.That(_rule.SnapshotUsed, Is.False);
            Assert.That(SEntMan.Deleted(_brain), Is.True);
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.False);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.EqualTo(won));
            if (won)
            {
                Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
                Assert.That(_rule.NextIncidentTick, Is.Null);
                Assert.That(GetSignalSources(), Is.Empty);
            }
        });
    }

    [Test]
    public async Task SnapshotExamineHidesBackupAtEightTilesWhileKeepingCloseClueDefusalAndFinaleWarning()
    {
        await StartSabotage();
        EntityUid server = default;
        RecoveryAction purge = null!;

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;
            for (var x = 4; x <= 9; x++)
                maps.SetTile(grid, new Vector2i(x, 0), tile);

            server = SpawnSnapshotServer("ResearchAndDevelopmentServer", offset: 1);
            _role.Cpu = 40;
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            PrepareSnapshotViaVerb(server);
            StartFinale();

            var nearby = SpawnInSector("MobHuman", offset: 2);
            var distant = SpawnInSector("MobHuman", offset: 9);
            var examine = SEntMan.System<ExamineSystemShared>();
            var clue = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-snapshot-examine"));
            var details = Loc.GetString("malf-ai-snapshot-examine-details");
            var finaleKey = FormattedMessage.RemoveMarkupOrThrow(Loc.GetString("malf-ai-examine-finale"));

            Assert.That(examine.CanExamine(distant, server), Is.True);
            Assert.That(examine.IsInDetailsRange(distant, server), Is.False);
            Assert.That(examine.GetExamineText(server, distant).ToString(),
                Does.Not.Contain(clue).And.Not.Contain(details));

            Assert.That(examine.CanExamine(distant, _apc), Is.True);
            Assert.That(examine.GetExamineText(_apc, distant).ToString(), Does.Contain(finaleKey));

            Assert.That(examine.IsInDetailsRange(nearby, server), Is.True);
            Assert.That(examine.GetExamineText(server, nearby).ToString(),
                Does.Contain(clue).And.Contain(details));

            Assert.That(SEntMan.System<SharedWiresSystem>().TogglePanel(server, SComp<WiresPanelComponent>(server), true), Is.True);
            purge = StartSnapshotPurge(server, offset: 2);
        });
        await RunSeconds((float) purge.Args.Delay.TotalSeconds + 0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(purge.Completed, Is.True);
            Assert.That(_rule.SnapshotServer, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiSnapshotComponent>(server), Is.False);
        });
    }
}
