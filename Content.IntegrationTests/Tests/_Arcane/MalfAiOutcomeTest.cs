#nullable enable
using System.Linq;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Silicons.StationAi;
using Content.Server.Station.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Objectives.Systems;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [TestCase(0, 1)]
    [TestCase(14, 1)]
    [TestCase(15, 2)]
    [TestCase(29, 2)]
    [TestCase(30, 3)]
    [TestCase(100, 3)]
    public void IncidentSizeIsBoundedByLivingCrew(int crew, int expected)
    {
        Assert.That(MalfAiRuleSystem.IncidentLimit(crew), Is.EqualTo(expected));
    }

    private void AssertObjectiveProgress(float expected)
    {
        var mind = SComp<MindComponent>(_mind);
        var objective = mind.Objectives.Single();
        Assert.That(SEntMan.HasComponent<MalfAiHoldConditionComponent>(objective), Is.True);
        var progress = SEntMan.System<SharedObjectivesSystem>().GetProgress(objective, (_mind, mind));
        Assert.That(progress, Is.EqualTo(expected));
    }

    private void AssertVictory(MalfAiRoute route)
    {
        Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
        Assert.That(_rule.Route, Is.EqualTo(route));
        Assert.That(_rule.Finalizing, Is.False);
        Assert.That(_role.Completed, Is.True);
        AssertObjectiveProgress(1);
    }

    private void EndRoundWithReport()
    {
        SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText = null;
        Ticker.EndRound();
    }

    private void AssertReportedOutcome(MalfAiOutcome outcome, MalfAiRoute route, bool assisted = false)
    {
        Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound));
        Assert.That(_rule.Outcome, Is.EqualTo(outcome));
        Assert.That(_rule.Route, Is.EqualTo(route));
        Assert.That(_rule.Finalizing, Is.False);
        Assert.That(_rule.Window, Is.Null);
        Assert.That(_rule.Links, Is.Empty);
        Assert.That(_rule.Aborts, Is.Zero);
        Assert.That(_rule.BorgAssisted, Is.EqualTo(assisted));
        var text = SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText ?? string.Empty;
        var result = Loc.GetString("malf-ai-round-result",
            ("result", Loc.GetString($"malf-ai-round-{outcome.ToString().ToLowerInvariant()}")),
            ("route", Loc.GetString($"malf-ai-round-{route.ToString().ToLowerInvariant()}")));
        var stats = Loc.GetString("malf-ai-round-stats", ("captures", _rule.Captures), ("repairs", _rule.Repairs),
            ("aborts", _rule.Aborts), ("cpu", _rule.CpuSpent));
        Assert.That(text, Does.Contain(result).And.Contain(stats));
        Assert.That(text.Contains(Loc.GetString("malf-ai-round-borg-assisted")), Is.EqualTo(assisted));
        Assert.That(text.IndexOf(result, StringComparison.Ordinal),
            Is.EqualTo(text.LastIndexOf(result, StringComparison.Ordinal)));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task AssignmentLossImmediatelyBeforeEndRoundClearsRoleAndPreservesVictory(bool retire, bool won)
    {
        await StartSabotage();
        if (won)
        {
            await Server.WaitAssertion(() =>
            {
                _rule.TransmissionDuration = 0.001f;
                StartFinale();
            });
            await RunTicksSync(3);
        }

        await Server.WaitAssertion(() =>
        {
            if (won)
                AssertVictory(MalfAiRoute.Extraction);
            else
                AssertObjectiveProgress(0);

            var jobs = SEntMan.System<ServerStationJobsSystem>();
            if (retire)
                SEntMan.System<StationAiSystem>().RetireStationAi(ServerSession!, _brain, _core, _rule.Station, _mind);
            else
                Assert.That(jobs.TryReleasePlayerJob(_rule.Station, _rule.User, "StationAi"), Is.True);

            Assert.That(jobs.TryGetPlayerJobs(_rule.Station, _rule.User, out var assigned) &&
                assigned.Contains("StationAi"), Is.False);
            EndRoundWithReport();
            Assert.That(_rule.Mind, Is.Null);
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.False);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            Assert.That(_rule.NextIncidentTick, Is.Null);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => AssertReportedOutcome(
            won ? MalfAiOutcome.Won : MalfAiOutcome.Cancelled,
            won ? MalfAiRoute.Extraction : MalfAiRoute.Undecided));
    }

    [Test]
    public async Task CardedAiStillCountsAsAssignedAtRoundEnd()
    {
        await StartSabotage();
        await Server.WaitAssertion(() =>
        {
            Remove(_brain);
            Insert(SpawnAtCenter("Intellicard"));
            EndRoundWithReport();
            AssertObjectiveProgress(0);
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.True);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => AssertReportedOutcome(MalfAiOutcome.Defended, MalfAiRoute.Undecided));
    }

    [TestCase(MalfAiRoute.Undecided)]
    [TestCase(MalfAiRoute.Extraction)]
    public async Task PostRoundDefendsPendingStationWithoutCountingCleanupAsAbort(MalfAiRoute route)
    {
        if (route == MalfAiRoute.Extraction)
        {
            var (apcs, _) = await StartExtractionNetwork();
            await Server.WaitAssertion(() => _rule.FragmentDuration = 1);
            await CollectFragments(apcs);
        }
        else
            await StartSabotage();

        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 0.001f;
            if (route == MalfAiRoute.Extraction)
                Transmit();

            Assert.That(_rule.Finalizing, Is.EqualTo(route != MalfAiRoute.Undecided));
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            AssertObjectiveProgress(0);
            EndRoundWithReport();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            AssertReportedOutcome(MalfAiOutcome.Defended, route);
            Assert.That(_role.Completed, Is.False);
            Assert.That(_rule.Captures, Is.EqualTo(route == MalfAiRoute.Extraction ? 3 : 1));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AdminEndIsNeutralUntilVictoryAndCannotAwardAnotherWin(bool won)
    {
        await StartSabotage();
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = won ? 0.001f : 30;
            StartFinale();
        });
        await RunTicksSync(3);
        var expected = won ? MalfAiOutcome.Won : MalfAiOutcome.Cancelled;
        await Server.WaitAssertion(() =>
        {
            if (won)
                AssertVictory(MalfAiRoute.Extraction);
            else
            {
                Assert.That(_rule.Finalizing, Is.True);
                Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
                AssertObjectiveProgress(0);
            }
            Assert.That(Ticker.EndGameRule(Ticker.GetActiveGameRules(Rule).Single()), Is.True);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(_rule.Outcome, Is.EqualTo(expected));
            Assert.That(_rule.Route, Is.EqualTo(MalfAiRoute.Extraction));
            Assert.That(_rule.Captures, Is.EqualTo(1));
            Assert.That(_rule.Aborts, Is.Zero);
            Assert.That(_rule.Links, Is.Empty);
            AssertNoRole();
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
            if (won)
                Assert.That(Ticker.StartGameRule(Rule, out _), Is.True);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
            AssertNoRole();
            EndRoundWithReport();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => AssertReportedOutcome(expected, MalfAiRoute.Extraction));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RepairOnWinningTickIsAppliedBeforeCountingLiveKeys(bool reserve)
    {
        await StartSabotage();
        if (reserve)
        {
            EntityUid spare = default;
            await Server.WaitAssertion(() => spare = SpawnInSector("APCBasic", 2));
            await RunTicksSync(5);
            await Server.WaitAssertion(() => Capture(spare));
            await RunSeconds(0.5f);
        }

        Content.Shared.DoAfter.DoAfter repair = null!;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Required, Is.EqualTo(1));
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(reserve ? 2 : 1));
            repair = StartRecovery(borg: false);
        });
        // Use the actual skill-adjusted tool deadline. Both actions must resolve in the very next update.
        var deadline = repair.StartTime + repair.Args.Delay;
        await RunSeconds((float) repair.Args.Delay.TotalSeconds - 0.25f);
        while (SGameTiming.CurTime < deadline)
        {
            var before = SGameTiming.CurTime;
            await RunTicksSync(1);
            Assert.That(SGameTiming.CurTime, Is.GreaterThan(before));
        }

        await Server.WaitAssertion(() =>
        {
            AssertRunning(repair);
            Assert.That(_rule.Repairs, Is.Zero);
            _rule.TransmissionDuration = 0.001f;
            StartFinale();
        });
        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(repair.Completed, Is.True);
            Assert.That(repair.Cancelled, Is.False);
            AssertRecoveryState(apcLinked: false, repaired: true);
            Assert.That(_rule.Aborts, Is.EqualTo(reserve ? 0 : 1));
            if (reserve)
                AssertVictory(MalfAiRoute.Extraction);
            else
            {
                Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
                Assert.That(_rule.Finalizing, Is.False);
                Assert.That(_rule.Held, Is.Zero);
                AssertObjectiveProgress(0);
            }
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task QueuedLossBeforeLastTickCannotWin(bool core)
    {
        await StartSabotage();
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 0.001f;
            StartFinale();
            SEntMan.QueueDeleteEntity(core ? _core : _apc);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(core ? _core : _apc), Is.True);
            Assert.That(_rule.Route, Is.EqualTo(MalfAiRoute.Extraction));
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Pending));
            Assert.That(_rule.Aborts, Is.EqualTo(1));
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_role.Completed, Is.False);
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        });
    }

    [TestCase("offered")]
    [TestCase("left")]
    [TestCase("allied")]
    public async Task VictorySnapshotsBorgConsentAndSurvivesCoreLossAndPostRound(string consent)
    {
        var player = await StartBorgNetwork();
        await Server.WaitAssertion(() =>
        {
            var window = InvitePlayerBorg(player);
            if (consent != "offered")
            {
                var offer = (MalfAiBorgState) window.GetNewState();
                window.HandleMessage(new MalfAiBorgResponseMessage(true, offer.Linked, offer.Revision));
                AssertBorgState(linked: true);
                if (consent == "left")
                    window.Close();
            }
            AssertBorgState(pending: consent == "offered", linked: consent == "allied");
            Assert.That(_rule.BorgAssisted, Is.False);
            _rule.TransmissionDuration = 0.5f;
            StartFinale();
        });
        await RunSeconds(0.75f);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.BorgAssisted, Is.EqualTo(consent == "allied"));
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.EqualTo(consent == "allied"));
            Remove(_brain);
            Insert(SpawnAtCenter("Intellicard"));
            SEntMan.QueueDeleteEntity(_core);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_core), Is.True);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.False);
            AssertVictory(MalfAiRoute.Extraction);
            EndRoundWithReport();
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
            AssertReportedOutcome(MalfAiOutcome.Won, MalfAiRoute.Extraction, consent == "allied"));
    }
}
