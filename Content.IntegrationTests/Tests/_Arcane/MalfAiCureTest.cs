#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Lock;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Verbs;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task IntellicardPatchPreservesAiAndPriorVictory(bool won)
    {
        await StartSabotage();
        EntityUid console = default, user = default, tool = default, card = default, monitor = default;
        await Server.WaitAssertion(() =>
        {
            if (won)
            {
                _rule.TransmissionDuration = 0.001f;
                StartFinale();
            }

            console = SpawnInSector("StationAiFixerComputer", 2);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
            SEntMan.System<LockSystem>().Unlock(console, null);
        });
        await RunTicksSync(3);

        void InsertCard()
        {
            var slot = SComp<StationAiFixerConsoleComponent>(console).StationAiHolderSlot;
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(console, slot, card, user: null), Is.True);
        }

        Verb? CureVerb() => SEntMan.System<SharedVerbSystem>()
            .GetLocalVerbs(console, user, typeof(AlternativeVerb))
            .SingleOrDefault(v => v.Text == Loc.GetString("malf-ai-cure"));

        float BeginCure()
        {
            var verb = CureVerb();
            Assert.That(verb, Is.Not.Null);
            SEntMan.System<SharedVerbSystem>().ExecuteVerb(verb!, user, console);
            return (float) RunningToolAction(user, tool, console).Args.Delay.TotalSeconds;
        }

        await Server.WaitAssertion(() =>
        {
            if (won)
                AssertVictory(MalfAiRoute.Extraction);

            (user, tool) = StartRepairAt(_apc);
            monitor = SpawnInSector("ComputerPowerMonitoring");
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(monitor, false);
        });
        await RunSeconds(5);
        float analysis = 0;
        await Server.WaitAssertion(() =>
        {
            analysis = (float) BeginAnalysis(monitor, user, tool, true).Args.Delay.TotalSeconds;
        });
        await RunSeconds(analysis + 0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.PatchReady, Is.True);
            user = SpawnInSector("MobHuman", 2);
            tool = SpawnInSector("Multitool", 2);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, tool), Is.True);
            card = SpawnInSector("Intellicard");
            Remove(_brain);
            Insert(card);
            Assert.That(CureVerb(), Is.Null);
            InsertCard();
            BeginCure();
            Remove(card);
            InsertCard();
        });
        await RunSeconds(0.5f);

        float duration = 0;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Cured, Is.False);
            Assert.That(_rule.PatchReady, Is.True);
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.True);
            duration = BeginCure();
        });
        await RunSeconds(duration + 0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Cured, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiCureMonitorComponent>(console), Is.False);
            Assert.That(_rule.Outcome, Is.EqualTo(won ? MalfAiOutcome.Won : MalfAiOutcome.Defended));
            Assert.That(CureVerb(), Is.Null);
            Remove(card);
            Remove(_brain);
            Insert(_core);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(_brain), Is.True);
            Assert.That(SEntMan.System<SharedMindSystem>().TryGetMind(_brain, out var mind, out _), Is.True);
            Assert.That(mind, Is.EqualTo(_mind));
            Assert.That(ServerSession.AttachedEntity, Is.EqualTo(_brain));
            AssertObjectiveProgress(won ? 1f : 0f);
            AssertNoRole();

            var body = SpawnInSector("MobHuman");
            SEntMan.System<SharedMindSystem>().TransferTo(_mind, body);
            Assert.That(ServerSession.AttachedEntity, Is.EqualTo(body));
            Assert.That(ActionCount(body), Is.Zero);
            Assert.That(Roles.MindHasRole<MalfAiRoleComponent>(_mind), Is.False);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.True);
            AssertObjectiveProgress(won ? 1f : 0f);
            EndRoundWithReport();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            AssertObjectiveProgress(won ? 1f : 0f);
            AssertReportedOutcome(won ? MalfAiOutcome.Won : MalfAiOutcome.Defended,
                won ? MalfAiRoute.Extraction : MalfAiRoute.Undecided);

            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            Assert.That(Ticker.IsGameRuleActive<MalfAiRuleComponent>(), Is.False);
            Assert.That(_rule.Mind, Is.Null);
            Assert.That(SComp<MindComponent>(_mind).Objectives, Is.Empty);
        });
    }
}
