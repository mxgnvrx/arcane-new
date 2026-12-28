#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Tag;
using Content.Shared.Tools;
using Content.Shared.Verbs;
using Content.Shared.Wires;
using Content.Trauma.Common.Knowledge.Components;
using Content.Trauma.Shared.Knowledge.Systems;
using RecoveryAction = Content.Shared.DoAfter.DoAfter;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private async Task PrepareRecovery(bool borg)
    {
        if (!borg)
        {
            await StartSabotage();
            return;
        }

        var player = await StartBorgNetwork();
        await Server.WaitAssertion(() => AcceptBorg(InvitePlayerBorg(player)));
    }

    private RecoveryAction StartRecovery(bool borg, bool second = false)
    {
        EntityUid user, tool;
        if (borg)
        {
            var offset = second ? 3 : 1;
            user = SpawnInSector("MobHuman", offset);
            tool = SpawnInSector("Multitool", offset);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, tool), Is.True);
            var verbs = SEntMan.System<SharedVerbSystem>();
            var label = Loc.GetString("malf-ai-borg-reset");
            var verb = verbs.GetLocalVerbs(_borg, user, typeof(AlternativeVerb)).Single(v => v.Text == label);
            verbs.ExecuteVerb(verb, user, _borg);
        }
        else
            (user, tool) = StartRepairAt(_apc, second ? Vector2.UnitX : Vector2.Zero);

        var action = RunningToolAction(user, tool, borg ? _borg : _apc);
        var expected = new GetToolUseDelayEvent(tool, TimeSpan.FromSeconds(4));
        SEntMan.EventBus.RaiseLocalEvent(user, ref expected);
        Assert.That(action.Args.Delay, Is.EqualTo(expected.Delay));
        return action;
    }

    private RecoveryAction RunningToolAction(EntityUid user, EntityUid tool, EntityUid target)
    {
        var action = SComp<DoAfterComponent>(user).DoAfters.Values.Single(d => !d.Cancelled && !d.Completed);
        Assert.That(action.Args.Target, Is.EqualTo(target));
        Assert.That(action.Args.Used, Is.EqualTo(tool));
        return action;
    }

    private void AssertRunning(RecoveryAction action) =>
        Assert.That(SEntMan.System<SharedDoAfterSystem>().GetStatus(action.Id), Is.EqualTo(DoAfterStatus.Running));

    private async Task<RecoveryAction> StartPendingRecovery(bool borg)
    {
        await PrepareRecovery(borg);
        RecoveryAction action = null!;
        await Server.WaitAssertion(() => action = StartRecovery(borg));
        await RunSeconds(1);
        await Server.WaitAssertion(() => AssertRunning(action));
        return action;
    }

    private void AssertRecoveryState(bool apcLinked, bool repaired = false)
    {
        Assert.That(_rule.Links.ContainsKey(_apc), Is.EqualTo(apcLinked));
        Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.EqualTo(apcLinked));
        Assert.That(_rule.Repairs, Is.EqualTo(repaired ? 1 : 0));
        Assert.That(_rule.ProtectedUntil.ContainsKey(_apc), Is.EqualTo(repaired));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FirstRecoveryCancelsOtherEngineerOnUnlink(bool borg)
    {
        var first = await StartPendingRecovery(borg);
        RecoveryAction second = null!;
        await Server.WaitAssertion(() => second = StartRecovery(borg, second: true));
        await RunSeconds((float) first.Args.Delay.TotalSeconds - 1.25f);
        await Server.WaitAssertion(() =>
        {
            AssertRecoveryState(apcLinked: true);
            if (borg)
                AssertBorgState(linked: true);
            AssertRunning(first);
            AssertRunning(second);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(first.Completed, Is.True);
            Assert.That(first.Cancelled, Is.False);
            var deadline = first.StartTime + first.Args.Delay;
            Assert.That(second.CancelledTime, Is.InRange(deadline, deadline + SGameTiming.TickPeriod));
            Assert.That(second.Completed, Is.False);
            AssertResult();
        });
        await RunSeconds(1);
        await Server.WaitAssertion(AssertResult);

        void AssertResult()
        {
            AssertRecoveryState(apcLinked: borg, repaired: !borg);
            if (borg)
                AssertBorgState();
        }
    }

    [Test]
    public async Task SimultaneousRepairsResolveOnlyOnce()
    {
        await PrepareRecovery(borg: false);
        RecoveryAction first = null!, second = null!;
        await Server.WaitAssertion(() =>
        {
            first = StartRecovery(borg: false);
            second = StartRecovery(borg: false, second: true);
            Assert.That(first.StartTime + first.Args.Delay, Is.EqualTo(second.StartTime + second.Args.Delay));
        });
        await RunSeconds((float) first.Args.Delay.TotalSeconds + 0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(first.Completed ^ second.Completed, Is.True);
            Assert.That(first.Cancelled, Is.EqualTo(second.Completed));
            Assert.That(second.Cancelled, Is.EqualTo(first.Completed));
            AssertRecoveryState(apcLinked: false, repaired: true);
        });
    }

    [TestCase(MalfAiRoute.Takeover, "tick")]
    [TestCase(MalfAiRoute.Extraction, "tick")]
    [TestCase(MalfAiRoute.Takeover, "disable")]
    [TestCase(MalfAiRoute.Extraction, "disable")]
    [TestCase(MalfAiRoute.Takeover, "round-end")]
    [TestCase(MalfAiRoute.Extraction, "round-end")]
    public async Task RoleLossBetweenRepairAndIncidentTickPreservesRepair(MalfAiRoute route, string ending)
    {
        if (route == MalfAiRoute.Takeover)
            await WinWithBlackout();
        else
            await WinExtractionAsync();

        EntityUid source = default;
        RecoveryAction repair = null!;
        await Server.WaitAssertion(() =>
        {
            source = route == MalfAiRoute.Takeover ? _apc : GetSignalSources().Single();
            var (user, tool) = StartRepairAt(source);
            repair = RunningToolAction(user, tool, source);
            // Leave a deterministic window for role removal after the actual repair completes.
            _rule.NextIncidentTick = repair.StartTime + repair.Args.Delay + TimeSpan.FromSeconds(0.75);
        });
        await RunSeconds((float) repair.Args.Delay.TotalSeconds + 0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(repair.Completed, Is.True);
            Assert.That(_rule.Repairs, Is.EqualTo(1));
            Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
            Assert.That(_rule.ProtectedUntil.ContainsKey(source), Is.True);
            Assert.That(Roles.MindRemoveRole<MalfAiRoleComponent>(_mind), Is.True);
            Assert.That(_rule.Mind, Is.Null);
            Assert.That(_rule.ProtectedUntil.ContainsKey(source), Is.True);

            if (ending == "disable")
                Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
            if (ending != "tick")
                EndRoundWithReport();
        });
        if (ending == "tick")
            await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Crisis, Is.EqualTo(ending == "disable"
                ? MalfAiCrisisOutcome.Pending
                : MalfAiCrisisOutcome.Contained));
            if (ending != "tick")
            {
                AssertReportedOutcome(MalfAiOutcome.Won, route);
                var text = SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText!;
                Assert.That(text.Contains(Loc.GetString("malf-ai-round-crisis-contained"), StringComparison.Ordinal),
                    Is.EqualTo(ending == "round-end"));
            }
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
            Assert.That(_rule.Repairs, Is.EqualTo(1));
            Assert.That(_rule.Fuses, Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(_rule.ProtectedUntil, Is.Empty);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(source), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiSignalComponent>(source), Is.False);
        });
    }

    [Test]
    public async Task DisablingDuringFinaleCancelsBothRepairsAndClosesAlliance()
    {
        await PrepareRecovery(borg: true);
        RecoveryAction repair = null!, reset = null!;
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 10;
            StartFinale();
            repair = StartRecovery(borg: false);
            reset = StartRecovery(borg: true);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertRunning(repair);
            AssertRunning(reset);
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.BorgWindow, Is.Not.Null);
            Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(repair.Cancelled, Is.True);
            Assert.That(reset.Cancelled, Is.True);
            Assert.That(_rule.Window, Is.Null);
            Assert.That(_rule.BorgWindow, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiBorgLinkComponent>(_borg), Is.False);
            Assert.That(_rule.Finalizing, Is.False);
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            AssertRecoveryState(apcLinked: false);
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Cancelled));
            Assert.That(_rule.Aborts, Is.Zero);
        });
    }

    [Test]
    public async Task BreakerCancelsRepairAndBorgResetWithoutProtectingApc()
    {
        await PrepareRecovery(borg: true);
        RecoveryAction repair = null!, reset = null!;
        await Server.WaitAssertion(() =>
        {
            repair = StartRecovery(borg: false);
            reset = StartRecovery(borg: true);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertRunning(repair);
            AssertRunning(reset);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            AssertRecoveryState(apcLinked: false);
            AssertBorgState();
            Assert.That(repair.Cancelled, Is.True);
            Assert.That(reset.Cancelled, Is.True);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => AssertRecoveryState(apcLinked: true));
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            AssertRecoveryState(apcLinked: true);
            AssertBorgState();
        });
    }

    [Test]
    public async Task VoluntaryBorgExitImmediatelyCancelsReset()
    {
        var reset = await StartPendingRecovery(borg: true);
        await Server.WaitAssertion(() =>
        {
            _rule.BorgWindow!.Close();
            AssertBorgState();
            Assert.That(reset.Cancelled, Is.True);
            AssertRecoveryState(apcLinked: true);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DeletingRecoveryTargetCancelsPendingWork(bool borg)
    {
        var action = await StartPendingRecovery(borg);
        var target = borg ? _borg : _apc;
        await Server.WaitAssertion(() => SEntMan.QueueDeleteEntity(target));
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(target), Is.True);
            Assert.That(action.Cancelled, Is.True);
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Completed, Is.False);
            AssertRecoveryState(apcLinked: borg);
            if (borg)
                AssertBorgState();
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SwitchingToAnotherHeldMultitoolCancelsRecovery(bool borg)
    {
        var action = await StartPendingRecovery(borg);
        await Server.WaitAssertion(() =>
        {
            var user = action.Args.User;
            var hands = SEntMan.System<SharedHandsSystem>();
            var other = SpawnInSector("Multitool");
            Assert.That(hands.TryPickupAnyHand(user, other), Is.True);
            hands.SwapHands(user);
            Assert.That(hands.TryGetActiveItem(user, out var active), Is.True);
            Assert.That(active, Is.EqualTo(other));
            Assert.That(hands.IsHolding(user, action.Args.Used), Is.True);
        });
        await RunTicksSync(1);
        await Server.WaitAssertion(() => Assert.That(action.Cancelled, Is.True));
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Completed, Is.False);
            AssertRecoveryState(apcLinked: true);
            if (borg)
                AssertBorgState(linked: true);
        });
    }

    private EntityUid SpawnSignalEngineer()
    {
        var user = SpawnInSector("MobHuman");
        var knowledge = SEntMan.System<SharedKnowledgeSystem>();
        EntProtoId engineering = "EngineeringKnowledge";
        knowledge.EnsureKnowledge(knowledge.GetContainer(user)!.Value, engineering, KnowledgeComponent.NeutralSkillLevel);
        Assert.That(knowledge.GetKnowledgeLevel(user, engineering), Is.EqualTo(KnowledgeComponent.NeutralSkillLevel));
        return user;
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OverlappingSignalsRequireSeparateChecksStartingWithDecoy(bool instant)
    {
        var target = await StartDeception();
        var verbs = SEntMan.System<SharedVerbSystem>();
        EntityUid user = default, tool = default;
        var decoyReady = TimeSpan.Zero;
        var spoofReady = TimeSpan.Zero;
        MalfAiLinkedComponent source = null!;
        await Server.WaitAssertion(() =>
        {
            source = SComp<MalfAiLinkedComponent>(_apc);
            UseDeception(MalfAiModule.Spoof);
            UseDeception(MalfAiModule.Decoy);
            Assert.That(_rule.Decoy?.Source, Is.EqualTo(_apc));
            Assert.That(_rule.Spoof?.Source, Is.EqualTo(_apc));
            decoyReady = _role.DecoyReady;
            spoofReady = _role.SpoofReady;
            Assert.That(decoyReady, Is.GreaterThan(SGameTiming.CurTime));
            Assert.That(spoofReady, Is.GreaterThan(SGameTiming.CurTime));
            user = SpawnSignalEngineer();
            tool = SpawnInSector("Multitool");
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, tool), Is.True);
            if (instant)
            {
                ProtoId<TagPrototype> tag = "InstantDoAfters";
                Assert.That(SEntMan.System<TagSystem>().AddTag(user, tag), Is.True);
            }
        });

        foreach (var first in new[] { true, false })
        {
            RecoveryAction? action = null;
            await Server.WaitAssertion(() =>
            {
                AssertSignals(first, true);
                var verb = SignalVerb();
                Assert.That(verb, Is.Not.Null);
                verbs.ExecuteVerb(verb!, user, target);
                // A repeated click on the original verb must never consume the next signal.
                verbs.ExecuteVerb(verb!, user, target);
                if (instant)
                {
                    Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(user), Is.False);
                    return;
                }

                action = RunningToolAction(user, tool, target);
                Assert.That(action.Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(2)));
                AssertSignals(first, true);
            });
            if (!instant)
                await RunSeconds(2.25f);
            await Server.WaitAssertion(() =>
            {
                if (!instant)
                {
                    Assert.That(action!.Completed, Is.True);
                    Assert.That(action.Cancelled, Is.False);
                }
                AssertSignals(false, first);
                Assert.That(SignalVerb() != null, Is.EqualTo(first));
            });
        }

        Verb? SignalVerb() => verbs.GetLocalVerbs(target, user, typeof(AlternativeVerb))
            .SingleOrDefault(v => v.Text == Loc.GetString("malf-ai-verify-signal"));

        void AssertSignals(bool decoy, bool spoof)
        {
            AssertRecoveryState(apcLinked: true);
            Assert.That(SComp<MalfAiLinkedComponent>(_apc), Is.SameAs(source));
            Assert.That(_rule.Links, Has.Count.EqualTo(1));
            Assert.That(_rule.ProtectedUntil.ContainsKey(target), Is.False);
            Assert.That((_role.DecoyReady, _role.SpoofReady), Is.EqualTo((decoyReady, spoofReady)));
            Assert.That(_rule.Decoy?.Target, Is.EqualTo(decoy ? target : (EntityUid?) null));
            Assert.That(_rule.Spoof?.Target, Is.EqualTo(spoof ? target : (EntityUid?) null));
            Assert.That(ExtraLoad(target), Is.EqualTo(decoy ? 2500d : 0d));
            var text = InspectApc(target, user);
            Assert.That(text.Contains(Loc.GetString("malf-ai-decoy-examine")), Is.EqualTo(decoy));
            Assert.That(text.Contains(Loc.GetString("malf-ai-spoof-examine")), Is.EqualTo(spoof));
        }
    }

    [TestCase(MalfAiModule.Decoy, false)]
    [TestCase(MalfAiModule.Spoof, false)]
    [TestCase(MalfAiModule.Decoy, true)]
    [TestCase(MalfAiModule.Spoof, true)]
    public async Task SignalCheckOnlyClearsLiveEvidenceAfterTwoSeconds(MalfAiModule module, bool expires)
    {
        var target = await StartDeception();
        var decoy = module == MalfAiModule.Decoy;
        var hands = SEntMan.System<SharedHandsSystem>();
        var verbs = SEntMan.System<SharedVerbSystem>();
        EntityUid user = default, tool = default;
        var ready = TimeSpan.Zero;
        RecoveryAction action = null!;
        await Server.WaitAssertion(() =>
        {
            if (expires)
                _rule.DecoyDuration = _rule.SpoofDuration = TimeSpan.FromSeconds(1);
            UseDeception(module);
            ready = Cooldown();
            Assert.That(ready, Is.GreaterThan(SGameTiming.CurTime));
            user = SpawnSignalEngineer();
            tool = SpawnInSector("Multitool");
            AssertSignal(present: true);
            Assert.That(SignalVerb(), Is.Null);
            Assert.That(hands.TryPickupAnyHand(user, tool), Is.True);
            hands.SwapHands(user);
            Assert.That(hands.GetActiveItem(user), Is.Null);
            Assert.That(hands.IsHolding(user, tool), Is.True);
            Assert.That(SignalVerb(), Is.Null);
            hands.SwapHands(user);
            StartCheck();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            AssertRunning(action);
            AssertSignal(present: true);
            if (!expires)
                Assert.That(hands.TryDrop(user, tool), Is.True);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Cancelled, Is.True);
            Assert.That(action.Completed, Is.False);
            AssertSignal(present: !expires);
            Assert.That(SignalVerb(), Is.Null);
        });
        if (expires)
            return;

        await Server.WaitAssertion(() =>
        {
            Assert.That(hands.TryPickupAnyHand(user, tool), Is.True);
            StartCheck();
        });
        await RunSeconds(1.75f);
        await Server.WaitAssertion(() =>
        {
            AssertRunning(action);
            AssertSignal(present: true);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Completed, Is.True);
            Assert.That(action.Cancelled, Is.False);
            AssertSignal(present: false);
            Assert.That(SignalVerb(), Is.Null);
        });

        TimeSpan Cooldown() => decoy ? _role.DecoyReady : _role.SpoofReady;

        Verb? SignalVerb() => verbs.GetLocalVerbs(target, user, typeof(AlternativeVerb))
            .SingleOrDefault(v => v.Text == Loc.GetString("malf-ai-verify-signal"));

        void StartCheck()
        {
            Assert.That(hands.GetActiveItem(user), Is.EqualTo(tool));
            var verb = SignalVerb();
            Assert.That(verb, Is.Not.Null);
            verbs.ExecuteVerb(verb!, user, target);
            action = RunningToolAction(user, tool, target);
            Assert.That(action.Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(2)));
        }

        void AssertSignal(bool present)
        {
            AssertRecoveryState(apcLinked: true);
            Assert.That(_rule.Links, Has.Count.EqualTo(1));
            Assert.That(_rule.ProtectedUntil.ContainsKey(target), Is.False);
            Assert.That(SComp<WiresPanelComponent>(target).Open, Is.False);
            Assert.That(Cooldown(), Is.EqualTo(ready));
            var affected = decoy ? _rule.Decoy?.Target : _rule.Spoof?.Target;
            Assert.That(affected, Is.EqualTo(present ? target : (EntityUid?) null));
            Assert.That(ExtraLoad(target), Is.EqualTo(decoy && present ? 2500d : 0d));
            var clue = Loc.GetString(decoy ? "malf-ai-decoy-examine" : "malf-ai-spoof-examine");
            Assert.That(InspectApc(target, user).Contains(clue), Is.EqualTo(present));
        }
    }
}
