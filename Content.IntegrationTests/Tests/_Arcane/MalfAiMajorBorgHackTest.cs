#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.Power.EntitySystems;
using Content.Server.Silicons.Laws;
using Content.Server.Station.Systems;
using Content.Shared.Administration;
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

    private string[] MajorBorgLaws() => SEntMan.System<SiliconLawSystem>().GetEffectiveLaws(_borg)
        .Select(l => l.LawString).ToArray();

    [Test]
    public async Task MajorBorgConflictReportsOnceWithoutSpendingCpu()
    {
        await PrepareMajorBorgHack();
        await Server.WaitAssertion(InviteBorg);
        await CheckConflict(() => UseDeception(MalfAiModule.BorgHack));
        await Server.WaitAssertion(() => BorgRules.RespondBorg(_rule.BorgWindow!, _borg, true));
        await CheckConflict(() => UseDeception(MalfAiModule.BorgHack));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.True);
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.Zero);
            Assert.That(BorgRules.MajorBorgHackCooldown(_rule), Is.Zero);
            _rule.BorgWindow!.Close();
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.EqualTo(1));
        });
        await CheckConflict(InviteBorg);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.BorgWindow, Is.Null);
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.EqualTo(1));
        });

        async Task CheckConflict(Action attempt)
        {
            await RunTicksSync(3);
            await RunUntilSynced();
            await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = []);
            try
            {
                string expected = null!;
                await Server.WaitAssertion(() =>
                {
                    expected = Loc.GetString("malf-ai-major-borg-conflict");
                    var cpu = _role.Cpu;
                    var spent = _rule.CpuSpent;
                    attempt();
                    Assert.That(_role.Cpu, Is.EqualTo(cpu));
                    Assert.That(_rule.CpuSpent, Is.EqualTo(spent));
                });
                await RunTicksSync(3);
                await RunUntilSynced();
                await Client.WaitAssertion(() =>
                    Assert.That(CEntMan.System<MalfAiLurePopupSystem>().Messages, Is.EqualTo(new[] { expected })));
            }
            finally
            {
                await Client.WaitPost(() => CEntMan.System<MalfAiLurePopupSystem>().Messages = null);
            }
        }
    }

    [Test]
    public async Task MajorBorgHackRequiresALawBoundChassis()
    {
        await PrepareMajorBorgHack();
        await Server.WaitAssertion(() =>
        {
            SEntMan.RemoveComponent<SiliconLawBoundComponent>(_borg);
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.Zero);
            Assert.That(BorgRules.MajorBorgHackCooldown(_rule), Is.Zero);
            Assert.That(_role.Cpu, Is.EqualTo(MalfAiRuleSystem.MajorBorgHackCost));
            Assert.That(_rule.CpuSpent, Is.Zero);

            SEntMan.AddComponent<SiliconLawBoundComponent>(_borg);
            UseDeception(MalfAiModule.BorgHack);
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.EqualTo(1));
            SEntMan.RemoveComponent<SiliconLawBoundComponent>(_borg);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.Zero);
            Assert.That(SEntMan.HasComponent<MalfAiBorgHackComponent>(_borg), Is.False);
        });
    }

    [Test]
    public async Task MajorBorgEditorSavesOnlyPermanentLawsEvenAfterExpiry()
    {
        var (player, _) = await PrepareMajorBorgHack();
        await Server.WaitAssertion(() => UseDeception(MalfAiModule.BorgHack));
        await RunSeconds(MalfAiRuleSystem.MajorBorgHackChannel + 0.5f);
        SiliconLawEui editor = null!;
        SiliconLawsSaveMessage delayed = null!;
        var first = new SiliconLaw { LawString = "law-crewsimov-1", Order = 1, LawIdentifierOverride = "A" };
        var second = new SiliconLaw { LawString = "law-crewsimov-2", Order = 2 };
        await Server.WaitAssertion(() =>
        {
            var silicon = SEntMan.System<SiliconLawSystem>();
            silicon.SetLaws([first.ShallowClone(), second.ShallowClone()], _borg);
            var ui = SEntMan.System<SharedUserInterfaceSystem>();
            Assert.That(ui.TryOpenUi(_borg, SiliconLawsUiKey.Key, _borg), Is.True);
            Assert.That(ui.TryGetUiState<SiliconLawBuiState>(_borg, SiliconLawsUiKey.Key, out var state), Is.True);
            Assert.That(state!.Laws[0].LawIdentifierOverride, Is.EqualTo("Ω"));
            Assert.That(state.Laws[0].Order == -2, Is.True);

            var admins = Server.ResolveDependency<IAdminManager>();
            admins.PromoteHost(player);
            admins.GetAdminData(player)!.Flags = AdminFlags.Moderator;
            editor = new SiliconLawEui(silicon, Server.ResolveDependency<EntityManager>(), admins);
            Server.ResolveDependency<EuiManager>().OpenEui(editor, player);
            SiliconLawsSaveMessage Snapshot()
            {
                editor.UpdateLaws(SComp<SiliconLawBoundComponent>(_borg), _borg);
                var snapshot = (SiliconLawsEuiState) editor.GetNewState();
                return new SiliconLawsSaveMessage(snapshot.Laws.Select(l => l.ShallowClone()).ToList(), snapshot.Target);
            }

            var unchanged = Snapshot();
            Assert.That(unchanged.Laws, Is.EqualTo(new[] { first, second }));
            editor.HandleMessage(unchanged);
            Assert.That(silicon.GetLaws(_borg).Laws, Is.EqualTo(new[] { first, second }));
            var edit = Snapshot();
            second.LawString = "law-crewsimov-3";
            edit.Laws[1].LawString = second.LawString;
            editor.HandleMessage(edit);
            Assert.That(silicon.GetEffectiveLaws(_borg).Skip(1), Is.EqualTo(new[] { first, second }));
            Assert.That(ui.TryGetUiState<SiliconLawBuiState>(_borg, SiliconLawsUiKey.Key, out state), Is.True);
            Assert.That(state!.Laws.Select(l => l.LawString),
                Is.EqualTo(new[] { MalfAiRuleSystem.MajorBorgDirective, first.LawString, second.LawString }));
            delayed = Snapshot();

            // The same text can also be a real law on a different chassis.
            var other = SpawnInSector("PlayerBorgBattery", 3);
            var ordinary = new SiliconLaw { LawString = MalfAiRuleSystem.MajorBorgDirective, Order = 1 };
            silicon.SetLaws([ordinary.ShallowClone()], other);
            Assert.That(silicon.GetEffectiveLaws(other).Single(), Is.EqualTo(ordinary));
            Assert.That(silicon.GetLaws(other).Laws.Single(), Is.EqualTo(ordinary));
            SComp<MalfAiBorgHackComponent>(_borg).Deadline = Server.ResolveDependency<IGameTiming>().CurTime;
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(BorgRules.MajorBorgHackStage(_rule), Is.Zero);
            var silicon = SEntMan.System<SiliconLawSystem>();
            Assert.That(silicon.GetEffectiveLaws(_borg), Is.EqualTo(new[] { first, second }));
            first.LawString = "law-crewsimov-2";
            delayed.Laws[0].LawString = first.LawString;
            editor.HandleMessage(delayed);
            Assert.That(silicon.GetLaws(_borg).Laws, Is.EqualTo(new[] { first, second }));
            var ui = SEntMan.System<SharedUserInterfaceSystem>();
            Assert.That(ui.TryGetUiState<SiliconLawBuiState>(_borg, SiliconLawsUiKey.Key, out var state), Is.True);
            Assert.That(state!.Laws, Is.EqualTo(new[] { first, second }));
            editor.Close();
            ui.CloseUi(_borg, SiliconLawsUiKey.Key);
        });
    }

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
    [TestCase("controller-job")]
    [TestCase("controller-role")]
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
                case "controller-job":
                    Assert.That(SEntMan.System<ServerStationJobsSystem>()
                        .TryReleasePlayerJob(_rule.Station, _rule.User, "StationAi"), Is.True);
                    Assert.That(MajorBorgLaws(), Is.EqualTo(new[] { "law-crewsimov-3" }));
                    break;
                case "controller-role":
                    Assert.That(Roles.MindRemoveRole<MalfAiRoleComponent>(_mind), Is.True);
                    Assert.That(SEntMan.HasComponent<MalfAiBorgHackComponent>(_borg), Is.False);
                    Assert.That(MajorBorgLaws(), Is.EqualTo(new[] { "law-crewsimov-3" }));
                    break;
                case "transfer":
                    SEntMan.System<SharedMindSystem>().TransferTo(mind, SpawnInSector("MobHuman", 3));
                    break;
                case "ion-storm":
                    var ui = SEntMan.System<SharedUserInterfaceSystem>();
                    Assert.That(ui.TryOpenUi(_borg, SiliconLawsUiKey.Key, _borg), Is.True);
                    Assert.That(ui.TryGetUiState<SiliconLawBuiState>(_borg, SiliconLawsUiKey.Key, out var panel), Is.True);
                    Assert.That(panel!.Laws[0].LawString, Is.EqualTo(MalfAiRuleSystem.MajorBorgDirective));
                    silicon.SetLaws([
                        new SiliconLaw { LawString = "law-crewsimov-1", Order = 1 },
                        new SiliconLaw { LawString = "law-crewsimov-2", Order = 2 },
                    ], _borg);
                    var storm = SEntMan.EnsureComponent<IonStormTargetComponent>(_borg);
                    storm.Chance = storm.ShuffleChance = 1;
                    storm.RandomLawsetChance = storm.RemoveChance = storm.ReplaceChance = 0;
                    SEntMan.System<IonStormSystem>().IonStormTarget((_borg, SComp<SiliconLawBoundComponent>(_borg), storm));
                    Assert.That(SComp<SiliconLawProviderComponent>(_borg).Subverted, Is.True);
                    Assert.That(ui.TryGetUiState<SiliconLawBuiState>(_borg, SiliconLawsUiKey.Key, out panel), Is.True);
                    Assert.That(panel!.Laws, Is.EqualTo(silicon.GetEffectiveLaws(_borg)));
                    Assert.That(panel.Laws[0].Corrupted, Is.True);
                    ui.CloseUi(_borg, SiliconLawsUiKey.Key);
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
            if (ending == "ion-storm")
            {
                var laws = SEntMan.System<SiliconLawSystem>().GetEffectiveLaws(_borg);
                Assert.That(laws.Count, Is.EqualTo(3));
                Assert.That(laws[0].Corrupted, Is.True);
                Assert.That(laws[0].Order == -1, Is.True);
                Assert.That(laws.Skip(1).Select(l => l.LawString), Is.EquivalentTo(new[] { "law-crewsimov-1", "law-crewsimov-2" }));
                for (var i = 1; i <= 2; i++)
                {
                    Assert.That(laws[i].Order == i, Is.True);
                    Assert.That(laws[i].LawIdentifierOverride, Is.EqualTo(i.ToString()));
                }
            }
            else
                Assert.That(MajorBorgLaws(), Is.EqualTo(new[] { "law-crewsimov-3" }));
            if (ending != "transfer")
                Assert.That(player.AttachedEntity, Is.EqualTo(_borg));
            Assert.That(Roles.MindIsAntagonist(mind), Is.EqualTo(ending == "ion-storm"));
        });
    }
}
