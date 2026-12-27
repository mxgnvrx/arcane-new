#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.EntitySystems;
using Content.Server.Silicons.Laws;
using Content.Server.Station.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private async Task<(ICommonSession Player, EntityUid Engineer)> PrepareMajorBorgHack()
    {
        var borg = await StartBorgNetwork();
        EntityUid second = default, third = default, engineer = default;
        await Server.WaitAssertion(() =>
        {
            second = SpawnInSector("APCBasic", 1);
            third = SpawnInSector("APCBasic", 3);
        });
        // New APCs need a power update before they can accept a capture request.
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(second), Is.True);
            Capture(third);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(third), Is.True);
            Assert.That(BorgRules.ActiveLinks(_rule), Is.EqualTo(3));
            _role.Cpu = MalfAiRuleSystem.MajorBorgHackCost;
            // Another connected player in a ghost or an unassigned body is not counterplay.
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.Zero);
            Assert.That(_rule.CpuSpent, Is.Zero);
        });

        var crew = await Server.AddDummySession();
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(crew.Status, Is.EqualTo(Robust.Shared.Enums.SessionStatus.InGame));
            var jobs = SEntMan.System<ServerStationJobsSystem>();
            Assert.That(jobs.TrySetJobSlot(_rule.Station, "StationEngineer", 1, createSlot: true), Is.True);
            Assert.That(jobs.TryAssignJob(_rule.Station, "StationEngineer", crew.UserId), Is.True);
            engineer = SpawnInSector("MobHuman", 1);
            var minds = SEntMan.System<SharedMindSystem>();
            var mind = minds.GetOrCreateMind(crew.UserId).Owner;
            minds.TransferTo(mind, engineer);
            Roles.MindAddJobRole(mind, jobPrototype: "StationEngineer");
            Assert.That(crew.AttachedEntity, Is.EqualTo(engineer));
            Assert.That(SEntMan.System<ServerStationSystem>().GetOwningStation(engineer), Is.EqualTo(_rule.Station));
        });
        await RunTicksSync(3);
        return (borg, engineer);
    }

    private string[] MajorBorgLaws() => SEntMan.System<SiliconLawSystem>().GetLaws(_borg)
        .Laws.Select(l => l.LawString).ToArray();

    [Test]
    public async Task MajorBorgChannelIsPaidOnceAndSeparateFromVoluntaryAlliance()
    {
        var (borg, _) = await PrepareMajorBorgHack();
        await Server.WaitAssertion(() =>
        {
            var before = MajorBorgLaws();
            _role.Cpu--;
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(_rule.CpuSpent, Is.Zero);
            _role.Cpu++;
            var spare = _rule.Links.Keys.First(uid => uid != _apc);
            var apcs = SEntMan.System<ApcSystem>();
            apcs.ApcToggleBreaker(spare);
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(_rule.CpuSpent, Is.Zero);
            apcs.ApcToggleBreaker(spare);
            // Once the voluntary link exists a forced one cannot overwrite it.
            InviteBorg();
            var invite = _rule.BorgWindow!;
            BorgRules.RespondBorg(invite, _borg, true);
            Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.True);
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(_rule.CpuSpent, Is.Zero);
            Assert.That(MajorBorgLaws(), Is.EqualTo(before));
            invite.Close();

            UseDeception(MalfAiModule.BorgHack);
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.EqualTo(1));
            Assert.That(BorgRules.MajorBorgHackCooldown(_rule), Is.EqualTo(MalfAiRuleSystem.MajorBorgHackCooldownSeconds));
            Assert.That(MajorBorgLaws(), Is.EqualTo(before), "Warning is not yet a binding directive.");
            _role.Cpu = 60;
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(_role.Cpu, Is.EqualTo(60));
            Assert.That(_rule.CpuSpent, Is.EqualTo(MalfAiRuleSystem.MajorBorgHackCost));
            Assert.That(borg.AttachedEntity, Is.EqualTo(_borg));
            SEntMan.System<SharedTransformSystem>().SetCoordinates(_borg, _center.Offset(new Vector2(8, 0)));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.Zero);
            Assert.That(SEntMan.HasComponent<MalfAiBorgHackComponent>(_borg), Is.False);
            Assert.That(MajorBorgLaws(), Does.Not.Contain(MalfAiRuleSystem.MajorBorgDirective));
            Assert.That(BorgRules.MajorBorgHackCooldown(_rule), Is.Positive);
        });
    }

    [TestCase("multitool")]
    [TestCase("source")]
    [TestCase("disable")]
    [TestCase("transfer")]
    [TestCase("expiry")]
    [TestCase("ion-storm")]
    [TestCase("round-end")]
    public async Task MajorBorgDirectiveIsPersonalReversibleAndKeepsNewLaws(string ending)
    {
        var (player, engineer) = await PrepareMajorBorgHack();
        string[] initial = null!;
        EntityUid mind = default;
        await Server.WaitAssertion(() =>
        {
            mind = SEntMan.System<SharedMindSystem>().GetMind(_borg)!.Value;
            initial = MajorBorgLaws();
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(MajorBorgLaws(), Is.EqualTo(initial));
        });
        await RunSeconds(MalfAiRuleSystem.MajorBorgHackChannel + 0.5f);
        double wait = 0.5;
        await Server.WaitAssertion(() =>
        {
            var active = MajorBorgLaws();
            Assert.That(active[0], Is.EqualTo(MalfAiRuleSystem.MajorBorgDirective));
            Assert.That(active.Skip(1), Is.EqualTo(initial));
            Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(SEntMan.System<SharedMindSystem>().GetMind(_borg), Is.EqualTo(mind));
            Assert.That(Roles.MindIsAntagonist(mind), Is.False, "A temporary directive must not replace the player's role.");
            Assert.That(SComp<SiliconLawProviderComponent>(_borg).Subverted, Is.False);
            Assert.That(SComp<SiliconLawProviderComponent>(_borg).Lawset!.Laws.Select(l => l.LawString),
                Does.Not.Contain(MalfAiRuleSystem.MajorBorgDirective));

            // Normal board changes during a compromise belong to the borg, not to the Malf.
            var silicon = SEntMan.System<SiliconLawSystem>();
            silicon.SetLaws([new SiliconLaw { LawString = "law-crewsimov-3", Order = 1 }], _borg);
            Assert.That(MajorBorgLaws(), Is.EqualTo(new[] { MalfAiRuleSystem.MajorBorgDirective, "law-crewsimov-3" }));
            switch (ending)
            {
                case "multitool":
                    var tool = SpawnInSector("Multitool", 1);
                    Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(engineer, tool), Is.True);
                    var verbs = SEntMan.System<SharedVerbSystem>();
                    var verb = verbs.GetLocalVerbs(_borg, engineer, typeof(AlternativeVerb))
                        .Single(v => v.Text == Loc.GetString("malf-ai-major-borg-purge"));
                    verbs.ExecuteVerb(verb, engineer, _borg);
                    wait += RunningToolAction(engineer, tool, _borg).Args.Delay.TotalSeconds;
                    break;
                case "source":
                    SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
                    break;
                case "round-end":
                    Ticker.EndRound();
                    break;
                case "disable":
                    Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
                    break;
                case "transfer":
                    SEntMan.System<SharedMindSystem>().TransferTo(mind, SpawnInSector("MobHuman", 3));
                    break;
                case "ion-storm":
                    // The stock storm pipeline clones the effective set. Its genuine antagonist
                    // role must survive, but the transient directive must not become permanent.
                    var storm = new IonStormLawsEvent(silicon.GetLaws(_borg).Clone());
                    SEntMan.EventBus.RaiseLocalEvent(_borg, ref storm);
                    Assert.That(SComp<SiliconLawProviderComponent>(_borg).Subverted, Is.True);
                    break;
                case "expiry":
                    var hack = SComp<MalfAiBorgHackComponent>(_borg);
                    var now = Server.ResolveDependency<IGameTiming>().CurTime;
                    Assert.That((hack.Deadline - now).TotalSeconds, Is.InRange(238, 240));
                    hack.Deadline = now + TimeSpan.FromSeconds(0.1);
                    break;
            }
        });
        await RunSeconds((float) wait);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBorgHackComponent>(_borg), Is.False);
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.Zero);
            Assert.That(MajorBorgLaws(), Is.EqualTo(new[] { "law-crewsimov-3" }));
            if (ending != "transfer")
                Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(Roles.MindIsAntagonist(mind), Is.EqualTo(ending == "ion-storm"));
        });
    }
}
