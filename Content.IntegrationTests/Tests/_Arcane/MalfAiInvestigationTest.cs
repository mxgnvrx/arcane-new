#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Tools;
using Content.Shared.Verbs;
using RecoveryAction = Content.Shared.DoAfter.DoAfter;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private Verb? AnalysisVerb(EntityUid console, EntityUid user, bool fallback)
    {
        var label = Loc.GetString(fallback ? "malf-ai-investigation-fallback" : "malf-ai-investigation-analyze");
        return SEntMan.System<SharedVerbSystem>().GetLocalVerbs(console, user, typeof(AlternativeVerb))
            .SingleOrDefault(v => v.Text == label);
    }

    private RecoveryAction BeginAnalysis(EntityUid console, EntityUid user, EntityUid tool, bool fallback, bool masked = false)
    {
        var verb = AnalysisVerb(console, user, fallback);
        Assert.That(verb, Is.Not.Null);
        SEntMan.System<SharedVerbSystem>().ExecuteVerb(verb!, user, console);
        var action = RunningToolAction(user, tool, console);
        var expected = new GetToolUseDelayEvent(tool, TimeSpan.FromSeconds((fallback ? 16 : 8) + (masked ? 6 : 0)));
        SEntMan.EventBus.RaiseLocalEvent(user, ref expected);
        Assert.That(action.Args.Delay, Is.EqualTo(expected.Delay));
        return action;
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MaskDelaysAnalysisBeforeVictoryButInvestigationRemainsAvailableAfterVictory(bool won)
    {
        await StartDeception();
        EntityUid user = default, tool = default, console = default;
        await Server.WaitAssertion(() =>
        {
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
            var cpu = _role.Cpu;
            UseDeception(MalfAiModule.Mask);
            Assert.That(_rule.Mask.HasValue, Is.EqualTo(!won));
            if (won)
                Assert.That(_role.Cpu, Is.EqualTo(cpu), "No new deception after transmission succeeds.");
            (user, tool) = StartRepairAt(_apc);
            console = SpawnInSector("ComputerResearchAndDevelopment");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
        });
        await RunSeconds(5);
        RecoveryAction action = null!;
        await Server.WaitAssertion(() => action = BeginAnalysis(console, user, tool, false, masked: !won));
        await RunSeconds((float) action.Args.Delay.TotalSeconds + 0.25f);
        await Server.WaitAssertion(() => Assert.That(_rule.PatchReady, Is.True));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task InvestigationRequiresDistinctRepairsAndPreparesOneStationPatch(bool fallback)
    {
        var other = await StartDeception();
        EntityUid user = default, tool = default, console = default;
        await Server.WaitAssertion(() =>
        {
            // The second APC was spawned after the rule counted targets.
            _rule.Required = 2;
            (user, tool) = StartRepairAt(_apc);
            console = SpawnInSector(fallback ? "ComputerPowerMonitoring" : "ComputerResearchAndDevelopment");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
        });
        await RunSeconds(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Samples, Is.EquivalentTo(new[] { _apc }));
            Assert.That(AnalysisVerb(console, user, fallback), Is.Null);
            Capture(other);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => StartRepairAt(other));
        await RunSeconds(5);
        RecoveryAction action = default!;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Samples, Is.EquivalentTo(new[] { _apc, other }));
            user = SpawnInSector("MobHuman");
            tool = SpawnInSector("Multitool");
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, tool), Is.True);
            action = BeginAnalysis(console, user, tool, fallback);
            Assert.That(_rule.PatchReady, Is.False);
        });
        await RunSeconds((float) action.Args.Delay.TotalSeconds + 0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.PatchReady, Is.True);
            Assert.That(_rule.Cured, Is.False);
            Assert.That(DeceptionState().PatchDetected, Is.False);
            _rule.Window!.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Assert.That(DeceptionState().PatchDetected, Is.True);
            Assert.That(AnalysisVerb(console, user, fallback), Is.Null);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            Assert.That(_rule.Samples, Is.Empty);
            Assert.That(_rule.PatchReady, Is.False);
        });
    }

    [Test]
    public async Task RemovingPowerMonitorCancelsAnalysisImmediately()
    {
        await StartSabotage();
        EntityUid user = default, tool = default, console = default;
        await Server.WaitAssertion(() =>
        {
            (user, tool) = StartRepairAt(_apc);
            console = SpawnInSector("ComputerPowerMonitoring");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
        });
        await RunSeconds(5);
        await Server.WaitAssertion(() =>
        {
            var action = BeginAnalysis(console, user, tool, true);
            AssertRunning(action);
            SEntMan.RemoveComponent<PowerMonitoringConsoleComponent>(console);
            Assert.That(action.Cancelled, Is.True);
            Assert.That(_rule.PatchReady, Is.False);
            Assert.That(_rule.Samples, Is.EquivalentTo(new[] { _apc }));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task InvestigationOnSmallStationRejectsToolOrPowerLoss(bool dropTool)
    {
        await StartSabotage();
        EntityUid user = default, tool = default, console = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Required, Is.EqualTo(1));
            (user, tool) = StartRepairAt(_apc);
            console = SpawnInSector("ComputerResearchAndDevelopment");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
        });
        await RunSeconds(5);
        RecoveryAction action = default!;
        await Server.WaitAssertion(() => action = BeginAnalysis(console, user, tool, false));
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertRunning(action);
            if (dropTool)
                Assert.That(SEntMan.System<SharedHandsSystem>().TryDrop(user, tool), Is.True);
            else
                SEntMan.System<SharedPowerReceiverSystem>().SetPowerDisabled(console, true);
        });
        await RunSeconds((float) action.Args.Delay.TotalSeconds);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.PatchReady, Is.False);
            Assert.That(_rule.Samples, Has.Count.EqualTo(1));
            Assert.That(AnalysisVerb(console, user, false), Is.Null);
        });
    }
}
