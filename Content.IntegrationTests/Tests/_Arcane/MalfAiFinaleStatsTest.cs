#nullable enable
using System.Linq;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Goobstation.Shared.GameTicking.Rules;
using Content.Server.Communications;
using Content.Server.Pinpointer;
using Content.Server.Power.EntitySystems;
using Content.Server.RoundEnd;
using Content.Server.Shuttles.Components;
using Content.Server.Silicons.StationAi;
using Content.Server.Wires;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Content.Shared.Emp;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Pinpointer;
using Content.Shared.Power.EntitySystems;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.VendingMachines.Components;
using Content.Shared.Verbs;
using Content.Shared.Wires;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    private static readonly EntProtoId BlobRuleProto = "BlobRule";

    private (EntityUid User, EntityUid Tool) StartRepairAt(EntityUid target, Vector2 offset = default,
        string verbKey = "malf-ai-repair")
    {
        var coords = SComp<TransformComponent>(target).Coordinates.Offset(offset);
        var user = SEntMan.SpawnAttachedTo("MobHuman", coords);
        var tool = SEntMan.SpawnAttachedTo("Multitool", coords);
        Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, tool), Is.True);

        var panel = SComp<WiresPanelComponent>(target);
        if (!panel.Open)
            Assert.That(SEntMan.System<SharedWiresSystem>().TogglePanel(target, panel, true), Is.True);

        var verbs = SEntMan.System<SharedVerbSystem>();
        var label = Loc.GetString(verbKey);
        var verb = verbs.GetLocalVerbs(target, user, typeof(AlternativeVerb)).Single(v => v.Text == label);
        verbs.ExecuteVerb(verb, user, target);
        return (user, tool);
    }

    [TestCase(MalfAiRoute.Undecided)]
    [TestCase(MalfAiRoute.Takeover)]
    [TestCase(MalfAiRoute.Extraction)]
    public async Task PausedAssignmentIsCleanedAndReportedOnceWithoutResumingIt(MalfAiRoute route)
    {
        EntityUid? vendor = null;
        if (route == MalfAiRoute.Takeover)
            vendor = await WinWithBlackout();
        else if (route == MalfAiRoute.Extraction)
            await WinExtractionAsync();
        else
            await StartSabotage();

        await Server.WaitAssertion(() =>
        {
            var uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            var won = route != MalfAiRoute.Undecided;
            if (won)
                Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
            if (route == MalfAiRoute.Extraction)
                Assert.That(GetSignalSources(), Is.Not.Empty);
            Assert.That(_rule.Links, Is.Not.Empty);
            SEntMan.System<MetaDataSystem>().SetEntityPaused(uid, true);
            EndRoundWithReport();

            Assert.That(SComp<MetaDataComponent>(uid).EntityPaused, Is.True);
            AssertReportedOutcome(won ? MalfAiOutcome.Won : MalfAiOutcome.Defended, route);
            Assert.That(_rule.Crisis, Is.EqualTo(won ? MalfAiCrisisOutcome.Pending : MalfAiCrisisOutcome.None));
            Assert.That(_rule.NextIncidentTick, Is.Null);
            Assert.That(_rule.Fuses, Is.Empty);
            Assert.That(GetSignalSources(), Is.Empty);
            Assert.That(GetSignalDrones(), Is.Empty);
            if (vendor is { } machine)
            {
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
                Assert.That(SComp<VendingMachineEjectComponent>(machine).SuppressOrderPrediction, Is.False);
            }
        });
    }

    [Test]
    public async Task CrisisEvacuationUsesOnlyOperationalStationAndPreservesAnExistingCall()
    {
        var wasEnabled = Config.GetCVar(CCVars.EmergencyShuttleEnabled);
        await Server.WaitPost(() => Config.SetCVar(CCVars.EmergencyShuttleEnabled, true));
        try
        {
            await StartNetwork();
            await Server.WaitAssertion(() =>
            {
                var sys = SEntMan.System<MalfAiRuleSystem>();
                var end = SEntMan.System<RoundEndSystem>();
                Assert.That(sys.RequestCrisisEvacuation(_rule.Station), Is.False,
                    "The secondary test grid must not call the primary station's shuttle.");
                Assert.That(end.IsRoundEndRequested(), Is.False);
                var stations = SEntMan.EntityQueryEnumerator<StationEmergencyShuttleComponent>();
                var eligible = EntityUid.Invalid;
                while (stations.MoveNext(out var uid, out var dock))
                {
                    if (dock.EmergencyShuttle != null)
                        eligible = uid;
                }
                Assert.That(eligible, Is.Not.EqualTo(EntityUid.Invalid), "The primary station needs its real shuttle.");
                Assert.That(sys.RequestCrisisEvacuation(eligible), Is.True);
                Assert.That(end.CantRecall, Is.True);
                Assert.That(end.ExpectedShuttleLength, Is.EqualTo(MalfAiRuleSystem.CrisisEvacArrival));
                end.CancelRoundEndCountdown(forceRecall: true);
                Assert.That(end.IsRoundEndRequested(), Is.False);
                Assert.That(end.CantRecall, Is.False);
                Assert.That(end.CanCallOrRecall(), Is.False, "A forced recall still starts the cooldown.");
                end.RequestRoundEnd(TimeSpan.FromMinutes(2), checkCooldown: false);
                var eta = end.ExpectedCountdownEnd;
                Assert.That(sys.RequestCrisisEvacuation(eligible), Is.False);
                Assert.That(end.ExpectedCountdownEnd, Is.EqualTo(eta));
                Assert.That(end.CantRecall, Is.False, "An existing ordinary shuttle remains ordinary.");
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                var end = SEntMan.System<RoundEndSystem>();
                if (end.IsRoundEndRequested())
                    end.CancelRoundEndCountdown(forceRecall: true);
                Config.SetCVar(CCVars.EmergencyShuttleEnabled, wasEnabled);
            });
        }
    }

    [Test]
    public async Task CrisisEvacuationRespectsActiveBlobAndExternalShuttleLocks()
    {
        var wasEnabled = Config.GetCVar(CCVars.EmergencyShuttleEnabled);
        var probe = Server.System<MalfAiShuttleBlockerProbeSystem>();
        await Server.WaitPost(() => Config.SetCVar(CCVars.EmergencyShuttleEnabled, true));
        try
        {
            await StartNetwork();
            await Server.WaitAssertion(() =>
            {
                var sys = SEntMan.System<MalfAiRuleSystem>();
                var end = SEntMan.System<RoundEndSystem>();
                var stations = SEntMan.EntityQueryEnumerator<StationEmergencyShuttleComponent>();
                var eligible = EntityUid.Invalid;
                while (stations.MoveNext(out var uid, out var dock))
                {
                    if (dock.EmergencyShuttle != null)
                        eligible = uid;
                }
                Assert.That(eligible, Is.Not.EqualTo(EntityUid.Invalid));

                // External threat shuttle-call locks (War Ops, Revolutionaries, Cosmic Cult) block new crisis calls
                // and also prevent locking an already running ordinary evacuation.
                probe.Block = true;
                Assert.That(sys.RequestCrisisEvacuation(eligible, MalfAiCrisisOutcome.Breached), Is.False);
                Assert.That(end.IsRoundEndRequested(), Is.False);

                end.RequestRoundEnd(TimeSpan.FromMinutes(2), checkCooldown: false);
                Assert.That(end.CantRecall, Is.False);
                Assert.That(sys.RequestCrisisEvacuation(eligible, MalfAiCrisisOutcome.Breached), Is.False);
                Assert.That(end.CantRecall, Is.False);
                end.CancelRoundEndCountdown(forceRecall: true);
                probe.Block = false;

                // An active Blob outbreak force-recalls the shuttle: neither call nor lock CantRecall.
                Assert.That(Ticker.StartGameRule(BlobRuleProto, out var blobRule), Is.True);
                SComp<BlobRuleComponent>(blobRule!.Value.Owner).Stage = BlobStage.Begin;
                Assert.That(sys.RequestCrisisEvacuation(eligible, MalfAiCrisisOutcome.Breached), Is.False);
                Assert.That(end.IsRoundEndRequested(), Is.False);

                end.RequestRoundEnd(TimeSpan.FromMinutes(2), checkCooldown: false);
                Assert.That(end.CantRecall, Is.False);
                Assert.That(sys.RequestCrisisEvacuation(eligible, MalfAiCrisisOutcome.Breached), Is.False);
                Assert.That(end.CantRecall, Is.False);
                end.CancelRoundEndCountdown(forceRecall: true);

                Assert.That(Ticker.EndGameRule(blobRule.Value.Owner), Is.True);
                Assert.That(sys.RequestCrisisEvacuation(eligible, MalfAiCrisisOutcome.Breached), Is.True);
                Assert.That(end.IsRoundEndRequested(), Is.True);
                Assert.That(end.CantRecall, Is.True);
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                probe.Block = false;
                var end = SEntMan.System<RoundEndSystem>();
                if (end.IsRoundEndRequested())
                    end.CancelRoundEndCountdown(forceRecall: true);
                Config.SetCVar(CCVars.EmergencyShuttleEnabled, wasEnabled);
            });
        }
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public async Task BreachLocksOnlyAnEligibleCountdownUntilAdminRecall(bool enabled, bool otherStation)
    {
        var wasEnabled = Config.GetCVar(CCVars.EmergencyShuttleEnabled);
        var end = Server.System<RoundEndSystem>();
        var cooldown = end.DefaultCooldownDuration;
        try
        {
            await Server.WaitPost(() => Config.SetCVar(CCVars.EmergencyShuttleEnabled, true));
            await WinWithBlackout();
            TimeSpan? start = null, eta = null;
            await Server.WaitAssertion(() =>
            {
                // Give the affected test station the real shuttle, optionally keeping a second owner.
                var (primary, dock) = SEntMan.AllComponentsList<StationEmergencyShuttleComponent>()
                    .Single(pair => pair.Component.EmergencyShuttle != null);
                var home = SEntMan.CopyComponent(primary, _rule.Station, dock);
                Assert.That(home.EmergencyShuttle, Is.EqualTo(dock.EmergencyShuttle));
                if (!otherStation)
                    SEntMan.RemoveComponent<StationEmergencyShuttleComponent>(primary);

                end.DefaultCooldownDuration = TimeSpan.FromMilliseconds(100);
                end.RequestRoundEnd(TimeSpan.FromMinutes(2));
                start = end.LastCountdownStart;
                eta = end.ExpectedCountdownEnd;
                Assert.That(eta, Is.Not.Null);
                Assert.That(end.CantRecall, Is.False);
            });
            await RunSeconds(0.5f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(end.CanCallOrRecall(), Is.True);
                Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Pending));
                if (!enabled)
                    Config.SetCVar(CCVars.EmergencyShuttleEnabled, false);
                _rule.CrisisDeadline = SGameTiming.CurTime;
            });
            await RunSeconds(1.5f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(_rule.Crisis, Is.EqualTo(MalfAiCrisisOutcome.Breached));
                Assert.That(_rule.FailedCircuits, Is.Positive);
                Assert.That(end.LastCountdownStart, Is.EqualTo(start));
                Assert.That(end.ExpectedCountdownEnd, Is.EqualTo(eta));
                var locked = enabled && !otherStation;
                Assert.That(end.CantRecall, Is.EqualTo(locked));
                Assert.That(end.CanCallOrRecall(), Is.EqualTo(!locked));
                end.CancelRoundEndCountdown();
                Assert.That(end.IsRoundEndRequested(), Is.EqualTo(locked));
                if (locked)
                {
                    Assert.That(end.CantRecall, Is.True);
                    Assert.That(end.ExpectedCountdownEnd, Is.EqualTo(eta));
                    end.CancelRoundEndCountdown(forceRecall: true);
                }

                Assert.That(end.IsRoundEndRequested(), Is.False);
                Assert.That(end.CantRecall, Is.False);
                Assert.That(end.CanCallOrRecall(), Is.False);
            });
            if (!enabled || otherStation)
                return;

            await RunSeconds(1.5f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(end.IsRoundEndRequested(), Is.False, "A resolved breach must not call again.");
                Assert.That(end.CanCallOrRecall(), Is.True);
                end.RequestRoundEnd(TimeSpan.FromMinutes(2));
                Assert.That(end.IsRoundEndRequested(), Is.True);
                Assert.That(end.CantRecall, Is.False);
            });
            await RunSeconds(0.5f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(end.CanCallOrRecall(), Is.True);
                end.CancelRoundEndCountdown();
                Assert.That(end.IsRoundEndRequested(), Is.False);
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                if (end.IsRoundEndRequested())
                    end.CancelRoundEndCountdown(forceRecall: true);
                end.DefaultCooldownDuration = cooldown;
                Config.SetCVar(CCVars.EmergencyShuttleEnabled, wasEnabled);
            });
        }
    }

    private HashSet<EntityUid> SnapshotAnnouncementAudio()
    {
        var defaultPath = ((SoundPathSpecifier) SharedChatSystem.DefaultAnnouncementSound).Path.ToString();
        var active = new HashSet<EntityUid>();
        var query = SEntMan.EntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var audio))
        {
            var fileName = audio.FileName;
            if (fileName == defaultPath || fileName.StartsWith("/Audio/Announcements/", StringComparison.Ordinal))
                active.Add(uid);
        }

        return active;
    }

    private void AssertNoNewAnnouncementAudio(HashSet<EntityUid> before)
    {
        var after = SnapshotAnnouncementAudio();
        after.ExceptWith(before);
        Assert.That(after, Is.Empty);
    }

    private async Task<int> GetChatCursorAsync()
    {
        var cursor = 0;
        await Client.WaitPost(() => cursor = Chat.History.Count);
        return cursor;
    }

    private async Task<(List<string> Messages, int NextCursor)> ReadRadioMessagesAsync(int cursor)
    {
        var messages = new List<string>();
        var nextCursor = cursor;
        await Client.WaitPost(() =>
        {
            nextCursor = Chat.History.Count;
            for (var i = cursor; i < nextCursor; i++)
            {
                var msg = Chat.History[i].Msg;
                if (msg.Channel == ChatChannel.Radio)
                    messages.Add(msg.Message);
            }
        });
        return (messages, nextCursor);
    }

    private static bool MatchesFinaleUpdate(string message, int needed, bool exact, params int[] allowedSeconds)
    {
        foreach (var seconds in allowedSeconds)
        {
            var expected = Loc.GetString("malf-ai-finale-update", ("needed", needed), ("seconds", seconds));
            if (exact ? message == expected : message.Contains(expected, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    [Test]
    public async Task CapturesAndRepairsCountSuccessfulActionsOnce()
    {
        await StartNetwork();
        await Server.WaitAssertion(() =>
        {
            Assert.That((_rule.Captures, _rule.Repairs, _rule.Aborts, _rule.FinaleStage, _rule.CpuSpent),
                Is.EqualTo((0, 0, 0, 0, 0)));

            Capture();
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Captures, Is.Zero);

            Specialize(MalfAiSpecialization.Control);
            _rule.IncomeInterval = 200;
            _rule.RepairProtection = TimeSpan.FromSeconds(5);

            Capture();
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            Capture();
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Captures, Is.Zero);

            _rule.CaptureDuration = 1f;
            Capture();
        });
        await RunSeconds(0.4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Target, Is.EqualTo(_apc));
            Assert.That(_rule.Links, Is.Empty);
            SEntMan.System<SharedPowerReceiverSystem>().SetPowerDisabled(_camera, true);
        });
        await RunSeconds(0.9f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Captures, Is.Zero);
            SEntMan.System<SharedPowerReceiverSystem>().SetPowerDisabled(_camera, false);
        });
        await RunTicksSync(4);
        await Server.WaitAssertion(() =>
        {
            _rule.CaptureDuration = 0.3f * 15f / 18f;
            Capture();
        });
        await RunSeconds(1.0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(_rule.Captures, Is.EqualTo(1));
            Assert.That(_rule.Repairs, Is.Zero);

            Capture();
            Assert.That(_rule.Captures, Is.EqualTo(1));

            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(0.3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Repairs, Is.Zero);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(_rule.Captures, Is.EqualTo(2));
            Assert.That(_rule.Repairs, Is.Zero);

            var engineer = SpawnAtCenter("MobHuman");
            var wire = SEntMan.System<WiresSystem>().TryGetWires<AiInteractWireAction>(_apc).Single();
            Assert.That(wire.Action!.Cut(engineer, wire), Is.True);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.Repairs, Is.Zero);

            var engineer = SpawnAtCenter("MobHuman");
            var wire = SEntMan.System<WiresSystem>().TryGetWires<AiInteractWireAction>(_apc).Single();
            Assert.That(wire.Action!.Mend(engineer, wire), Is.True);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.5f);

        EntityUid cancelledUser = default;
        EntityUid cancelledTool = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(_rule.Captures, Is.EqualTo(3));
            Assert.That(_rule.Repairs, Is.Zero);
            (cancelledUser, cancelledTool) = StartRepairAt(_apc);
        });
        await RunSeconds(1.0f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedHandsSystem>().TryDrop(cancelledUser, cancelledTool), Is.True));
        await RunSeconds(4.0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(_rule.Repairs, Is.Zero);
            StartRepairAt(_apc);
        });
        await RunSeconds(1.0f);
        await Server.WaitAssertion(() => StartRepairAt(_apc, new Vector2(1, 0)));
        await RunSeconds(5.0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Is.Empty);
            Assert.That(_rule.ProtectedUntil.ContainsKey(_apc), Is.True);
            Assert.That(_rule.Repairs, Is.EqualTo(1));

            Capture();
            Assert.That(_rule.Target, Is.Null);
            Assert.That(_rule.Captures, Is.EqualTo(3));
        });
        await RunSeconds(4.5f);
        await Server.WaitAssertion(Capture);
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(_rule.Captures, Is.EqualTo(4));
            Assert.That(_rule.Repairs, Is.EqualTo(1));
            Assert.That(_rule.Aborts, Is.Zero);
        });
    }

    [Test]
    public async Task CpuSpentTracksOnlySuccessfulPurchasesAndAbilities()
    {
        await StartNetwork();
        EntityUid light = default;
        EntityUid door = default;
        EntityUid empCamera = default;
        EntityUid other = default;
        await Server.WaitAssertion(() =>
        {
            SpawnAtCenter("DefaultStationBeaconEngineering");
            light = SpawnAtCenter("Poweredlight");
            empCamera = SpawnAtCenter("SurveillanceCameraEngineering");
            var power = SEntMan.System<SharedPowerReceiverSystem>();
            power.SetNeedsPower(light, false);
            power.SetNeedsPower(empCamera, false);

            OpenShop();
            _role.Cpu = _rule.MonitorCost;
            _rule.Window!.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Assert.That(_role.Monitor, Is.False);
            Assert.That(_rule.CpuSpent, Is.Zero);

            _rule.Window.HandleMessage(new MalfAiSpecializeMessage(MalfAiSpecialization.Control));
            Assert.That(_role.Specialization, Is.EqualTo(MalfAiSpecialization.Control));
            _role.Cpu = 0;
            _rule.Required = 2;
            _rule.IncomeInterval = 0.4f;
            Capture();
        });
        await RunSeconds(1.0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            Assert.That(_role.Cpu, Is.Positive);
            Assert.That(_rule.CpuSpent, Is.Zero);

            _rule.IncomeInterval = 200;
            door = SEntMan.SpawnAttachedTo("Airlock", _center.Offset(new Vector2(1, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(door, false);
            other = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            SEntMan.SpawnAttachedTo("DefaultStationBeaconMedical", _center.Offset(new Vector2(3, 0)));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var window = _rule.Window!;
            var otherNet = SEntMan.GetNetEntity(other);
            _role.Cpu = 80;
            window.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Accelerator));
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc));
            window.HandleMessage(new MalfAiPurchaseMessage((MalfAiModule) 99));
            window.HandleMessage(new MalfAiAbilityMessage((MalfAiModule) 200, _netApc));
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Lights, otherNet));
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Cameras, _netApc));
            Assert.That(_rule.CpuSpent, Is.Zero);
            Assert.That(_role.Cpu, Is.EqualTo(80));

            _role.Cpu = _rule.MonitorCost - 1;
            window.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            _role.Cpu = _rule.LightsCost - 1;
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Lights, _netApc));
            Assert.That(_rule.CpuSpent, Is.Zero);

            window.Close();
            OpenShop();
            _role.Cpu = 80;
            window.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Assert.That(_role.Monitor, Is.False);
            Assert.That(_rule.CpuSpent, Is.Zero);

            var shop = _rule.Window!;
            var expectedSpent = 0;

            shop.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            expectedSpent += _rule.MonitorCost;
            Assert.That(_role.Monitor, Is.True);
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
            shop.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            _rule.Required = 1;
            shop.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Accelerator));
            expectedSpent += _rule.AcceleratorCost;
            Assert.That(_role.Accelerator, Is.True);
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
            shop.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.Accelerator));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            Assert.That(SEntMan.System<SharedEmpSystem>().TryEmpEffects(empCamera, 0, TimeSpan.FromSeconds(60)), Is.True);
            Assert.That(SComp<SurveillanceCameraComponent>(empCamera).Active, Is.False);

            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Lights, _netApc));
            expectedSpent += _rule.LightsCost;
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Lights, _netApc));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc));
            expectedSpent += _rule.LockdownCost;
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Lockdown, _netApc));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            Assert.That(_role.Cpu, Is.EqualTo(80 - (_rule.MonitorCost + _rule.AcceleratorCost + _rule.LightsCost + _rule.LockdownCost)));

            _role.Cpu = 80;
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Cameras, _netApc));
            expectedSpent += _rule.CamerasCost;
            Assert.That(SComp<SurveillanceCameraComponent>(empCamera).Active, Is.True);
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Cameras, _netApc));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Decoy, _netApc));
            expectedSpent += _rule.DecoyCost;
            Assert.That(_rule.Decoy, Is.Not.Null);
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Decoy, _netApc));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Mask, _netApc));
            expectedSpent += _rule.MaskCost;
            Assert.That(_rule.Mask, Is.Not.Null);
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Mask, _netApc));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Spoof, _netApc));
            expectedSpent += _rule.SpoofCost;
            Assert.That(_rule.Spoof, Is.Not.Null);
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
            shop.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Spoof, _netApc));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));

            Assert.That(_role.Cpu, Is.EqualTo(80 - (_rule.CamerasCost + _rule.DecoyCost + _rule.MaskCost + _rule.SpoofCost)));
            Assert.That(_rule.CpuSpent, Is.EqualTo(expectedSpent));
        });
    }

    [Test]
    public async Task LateHintRevealsAnUnannouncedLiveDistrictWhenThreeDisconnectsAreNeeded()
    {
        await StartExtractionNetwork(count: 5, required: 3);
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 12f;
            StartFinale();
            Assert.That(_rule.AnnouncedAreas, Has.Count.EqualTo(2));
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(5));
        });
        await RunUntilSynced();
        var cursor = await GetChatCursorAsync();
        await RunSeconds(8.5f);
        await RunUntilSynced();
        var updates = await ReadRadioMessagesAsync(cursor);
        await Server.WaitAssertion(() =>
        {
            var remaining = _rule.Sectors.Values.Select(s => s.Beacon).Except(_rule.AnnouncedAreas).ToArray();
            Assert.That(remaining, Is.Not.Empty);
            Assert.That(remaining.Any(area => updates.Messages.Any(m =>
                m.Contains(Loc.GetString("malf-ai-finale-area", ("area", area))))), Is.True);
        });
    }

    [Test]
    public async Task FinaleQuietUpdatesAtOneThirdAndTwoThirdsTrackLiveNeededAndStockArea()
    {
        await StartNetwork();
        EntityUid second = default;
        EntityUid third = default;
        await Server.WaitAssertion(() =>
        {
            SpawnAtCenter("DefaultStationBeaconEngineering");
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(1, 0)));
            third = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            _rule.Required = 2;
            _rule.HoldDuration = 12f;
            _rule.IncomeInterval = 200;
            Specialize(MalfAiSpecialization.Control);
        });
        await RunTicksSync(5);
        foreach (var target in new[] { _apc, second, third })
        {
            await Server.WaitAssertion(() => Capture(target));
            await RunSeconds(0.5f);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(3));
            Assert.That(_rule.Required, Is.EqualTo(2));
            StartFinale();
            Assert.That(_rule.FinaleStage, Is.Zero);
        });
        await RunUntilSynced();
        var cursor = await GetChatCursorAsync();

        await RunSeconds(3.3f);
        await RunUntilSynced();
        var early = await ReadRadioMessagesAsync(cursor);
        cursor = early.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleStage, Is.Zero);
            Assert.That(early.Messages, Is.Empty);
        });

        HashSet<EntityUid> audioBefore = default!;
        await Server.WaitAssertion(() => audioBefore = SnapshotAnnouncementAudio());
        await RunSeconds(0.95f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleStage, Is.EqualTo(1));
            AssertNoNewAnnouncementAudio(audioBefore);
        });
        await RunUntilSynced();
        var firstUpdate = await ReadRadioMessagesAsync(cursor);
        cursor = firstUpdate.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(firstUpdate.Messages, Has.Count.EqualTo(1));
            var message = firstUpdate.Messages[0];
            Assert.That(MatchesFinaleUpdate(message, needed: 2, exact: true, 8, 7), Is.True, message);
            Assert.That(message, Does.Not.Contain(Loc.GetString("station-beacon-engineering")));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(third);
        });

        await RunSeconds(3.0f);
        await RunUntilSynced();
        var between = await ReadRadioMessagesAsync(cursor);
        cursor = between.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(2));
            Assert.That(_rule.Aborts, Is.Zero);
            Assert.That(_rule.FinaleStage, Is.EqualTo(1));
            Assert.That(between.Messages, Is.Empty);
            audioBefore = SnapshotAnnouncementAudio();
        });

        await RunSeconds(0.95f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleStage, Is.EqualTo(2));
            AssertNoNewAnnouncementAudio(audioBefore);
        });
        await RunUntilSynced();
        var secondUpdate = await ReadRadioMessagesAsync(cursor);
        cursor = secondUpdate.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(secondUpdate.Messages, Has.Count.EqualTo(1));
            var message = secondUpdate.Messages[0];
            Assert.That(MatchesFinaleUpdate(message, needed: 1, exact: false, 4, 3), Is.True, message);
            Assert.That(message, Does.Contain(Loc.GetString("station-beacon-engineering")));
        });

        await RunSeconds(2.9f);
        await RunUntilSynced();
        var beforeComplete = await ReadRadioMessagesAsync(cursor);
        cursor = beforeComplete.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleStage, Is.EqualTo(2));
            Assert.That(beforeComplete.Messages, Is.Empty);
        });

        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_role.Completed, Is.True);
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.Aborts, Is.Zero);
            SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText = null;
            Ticker.EndRound();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var text = SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText;
            Assert.That(text, Is.Not.Null);
            Assert.That(text, Does.Contain(Loc.GetString("malf-ai-round-stats",
                ("captures", 3), ("repairs", 0), ("aborts", 0), ("cpu", 0))));
        });
    }

    [Test]
    public async Task FinaleHidesCustomBeaconLabelsAndResetsStagesOnAbortAndRestart()
    {
        const string customLabel = "Custom secret";
        await StartNetwork();
        EntityUid second = default;
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 12f;
            _rule.FinaleRetry = TimeSpan.FromSeconds(1);
            _rule.IncomeInterval = 200;

            var customBeacon = SpawnAtCenter("DefaultStationBeaconMedical");
            var rename = new NavMapBeaconConfigureBuiMessage(customLabel, true, Color.White) { Actor = _brain };
            SEntMan.EventBus.RaiseLocalEvent(customBeacon, rename);
            Assert.That(SComp<NavMapBeaconComponent>(customBeacon).Text, Is.EqualTo(customLabel));

            Specialize(MalfAiSpecialization.Control);
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            StartFinale();
            Assert.That(_rule.FinaleStage, Is.Zero);
        });
        await RunUntilSynced();
        var cursor = await GetChatCursorAsync();

        await RunSeconds(4.3f);
        await RunUntilSynced();
        var run1First = await ReadRadioMessagesAsync(cursor);
        cursor = run1First.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleStage, Is.EqualTo(1));
            Assert.That(run1First.Messages, Has.Count.EqualTo(1));
            var message = run1First.Messages[0];
            Assert.That(MatchesFinaleUpdate(message, needed: 1, exact: true, 8, 7), Is.True, message);
            Assert.That(message, Does.Not.Contain(customLabel).And.Not.Contain(Loc.GetString("station-beacon-medical")));
        });

        await RunSeconds(4.0f);
        await RunUntilSynced();
        var run1Second = await ReadRadioMessagesAsync(cursor);
        cursor = run1Second.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleStage, Is.EqualTo(2));
            Assert.That(run1Second.Messages, Has.Count.EqualTo(1));
            var message = run1Second.Messages[0];
            var hint = " " + Loc.GetString("malf-ai-finale-locate");
            Assert.That(message, Does.EndWith(hint));
            Assert.That(MatchesFinaleUpdate(message[..^hint.Length], needed: 1, exact: true, 4, 3), Is.True, message);
            Assert.That(message, Does.Not.Contain(customLabel).And.Not.Contain(Loc.GetString("station-beacon-medical")));
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });

        await RunSeconds(0.4f);
        await RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.FinaleStage, Is.Zero);
            Assert.That(_rule.Aborts, Is.EqualTo(1));

            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            var engineeringCoords = _center.Offset(new Vector2(2, 0));
            second = SEntMan.SpawnAttachedTo("APCBasic", engineeringCoords);
            SEntMan.SpawnAttachedTo("DefaultStationBeaconEngineering", engineeringCoords);
        });
        await RunSeconds(1.2f);
        foreach (var target in new[] { _apc, second })
        {
            await Server.WaitAssertion(() => Capture(target));
            await RunSeconds(0.5f);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(2));
            Assert.That(_rule.Required, Is.EqualTo(1));
            StartFinale();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.FinaleStage, Is.Zero);
        });
        await RunUntilSynced();
        cursor = await GetChatCursorAsync();

        await RunSeconds(4.3f);
        await RunUntilSynced();
        var run2First = await ReadRadioMessagesAsync(cursor);
        cursor = run2First.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleStage, Is.EqualTo(1));
            Assert.That(run2First.Messages, Has.Count.EqualTo(1));
            var message = run2First.Messages[0];
            Assert.That(MatchesFinaleUpdate(message, needed: 2, exact: true, 8, 7), Is.True, message);
            Assert.That(message, Does.Not.Contain(customLabel).And.Not.Contain(Loc.GetString("station-beacon-engineering")));
        });

        await RunSeconds(4.0f);
        await RunUntilSynced();
        var run2Second = await ReadRadioMessagesAsync(cursor);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleStage, Is.EqualTo(2));
            Assert.That(run2Second.Messages, Has.Count.EqualTo(1));
            var message = run2Second.Messages[0];
            Assert.That(MatchesFinaleUpdate(message, needed: 2, exact: false, 4, 3), Is.True, message);
            Assert.That(message, Does.Contain(Loc.GetString("station-beacon-engineering"))
                .And.Not.Contain(customLabel));
        });
    }

    [Test]
    public async Task MultiNodeAbortCountsOnceRoundEndSkipsAbortAndAppendsRoundStats()
    {
        await StartNetwork();
        EntityUid second = default;
        var apcs = SEntMan.System<ApcSystem>();
        await Server.WaitAssertion(() =>
        {
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(1, 0)));
            _rule.Required = 2;
            _rule.HoldDuration = 30f;
            _rule.FinaleRetry = TimeSpan.FromSeconds(1);
            _rule.RepairProtection = TimeSpan.FromSeconds(2);
            _rule.IncomeInterval = 200;
            Specialize(MalfAiSpecialization.Control);
            OpenShop();
        });
        await RunTicksSync(5);
        foreach (var target in new[] { _apc, second })
        {
            await Server.WaitAssertion(() => Capture(target));
            await RunSeconds(0.5f);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Captures, Is.EqualTo(2));
            _role.Cpu = _rule.MonitorCost;
            _rule.Window!.HandleMessage(new MalfAiPurchaseMessage(MalfAiModule.WireMonitor));
            Assert.That(_rule.CpuSpent, Is.EqualTo(_rule.MonitorCost));
            StartFinale();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            apcs.ApcToggleBreaker(_apc);
            apcs.ApcToggleBreaker(second);
        });
        await RunSeconds(0.4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.FinaleStage, Is.Zero);
            Assert.That(_rule.Aborts, Is.EqualTo(1));
            Assert.That(_rule.Repairs, Is.Zero);
            apcs.ApcToggleBreaker(_apc);
            apcs.ApcToggleBreaker(second);
        });
        await RunTicksSync(3);
        foreach (var target in new[] { _apc, second })
        {
            await Server.WaitAssertion(() => Capture(target));
            await RunSeconds(0.5f);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Captures, Is.EqualTo(4));
            Assert.That(_rule.Finalizing, Is.False);
            apcs.ApcToggleBreaker(second);
        });
        await RunSeconds(0.4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Aborts, Is.EqualTo(1));
            apcs.ApcToggleBreaker(second);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Captures, Is.EqualTo(5));
            StartFinale();
            StartRepairAt(_apc);
        });
        await RunSeconds(5.0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.FinaleStage, Is.Zero);
            Assert.That(_rule.Repairs, Is.EqualTo(1));
            Assert.That(_rule.Aborts, Is.EqualTo(2));
            apcs.ApcToggleBreaker(second);
        });
        await RunSeconds(0.3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Aborts, Is.EqualTo(2));
            apcs.ApcToggleBreaker(second);
        });
        await RunSeconds(2.5f);
        foreach (var target in new[] { _apc, second })
        {
            await Server.WaitAssertion(() => Capture(target));
            await RunSeconds(0.5f);
        }

        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Captures, Is.EqualTo(7));
            StartFinale();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(_rule.Held, Is.Positive);
            Assert.That(_rule.Aborts, Is.EqualTo(2));
            SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText = null;
            Ticker.EndRound();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That((_rule.Captures, _rule.Repairs, _rule.Aborts, _rule.CpuSpent),
                Is.EqualTo((7, 1, 2, _rule.MonitorCost)));
            var text = SEntMan.System<MalfAiRoundEndProbeSystem>().LastRoundEndText;
            Assert.That(text, Is.Not.Null);
            Assert.That(text, Does.Contain(Loc.GetString("malf-ai-round-stats",
                ("captures", 7), ("repairs", 1), ("aborts", 2), ("cpu", _rule.MonitorCost))));
        });
    }

    [Test]
    public async Task FinaleStartAnnouncementUsesLiveStockAreasAndDropsPostCaptureRename()
    {
        const string customLabel = "Custom post-capture";
        await StartNetwork();
        EntityUid engBeacon1 = default;
        EntityUid second = default;
        EntityUid third = default;
        EntityUid fourth = default;
        await Server.WaitAssertion(() =>
        {
            engBeacon1 = SpawnAtCenter("DefaultStationBeaconEngineering");
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(1, 0)));
            SEntMan.SpawnAttachedTo("DefaultStationBeaconEngineering", _center.Offset(new Vector2(1, 0)));
            third = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            SEntMan.SpawnAttachedTo("DefaultStationBeaconMedical", _center.Offset(new Vector2(2, 0)));
            fourth = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(3, 0)));
            SEntMan.SpawnAttachedTo("DefaultStationBeaconCommand", _center.Offset(new Vector2(3, 0)));
            _rule.Required = 2;
            _rule.HoldDuration = 45f;
            _rule.FinaleRetry = TimeSpan.Zero;
            _rule.IncomeInterval = 200;
            Specialize(MalfAiSpecialization.Control);
        });
        await RunTicksSync(5);
        foreach (var target in new[] { _apc, second, third, fourth })
        {
            await Server.WaitAssertion(() => Capture(target));
            await RunSeconds(0.5f);
        }

        var eng = string.Empty;
        var med = string.Empty;
        var cmd = string.Empty;
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(4));
            eng = Loc.GetString("station-beacon-engineering");
            med = Loc.GetString("station-beacon-medical");
            cmd = Loc.GetString("station-beacon-command");
        });
        await RunUntilSynced();
        var cursor = await GetChatCursorAsync();

        await Server.WaitAssertion(StartFinale);
        await RunUntilSynced();
        var initial = await ReadRadioMessagesAsync(cursor);
        cursor = initial.NextCursor;
        await Server.WaitAssertion(() =>
        {
            Assert.That(initial.Messages, Has.Count.EqualTo(1));
            var baseText = Loc.GetString("malf-ai-finale-start", ("seconds", 45f), ("needed", 3));
            var stockAreas = new[] { eng, med, cmd };
            var validAnnouncements = (
                from firstArea in stockAreas
                from secondArea in stockAreas
                where firstArea != secondArea
                select $"{baseText} {Loc.GetString("malf-ai-finale-areas", ("areas", $"{firstArea}, {secondArea}"))}"
            ).ToHashSet();
            Assert.That(validAnnouncements, Does.Contain(initial.Messages[0]), initial.Messages[0]);

            var apcs = SEntMan.System<ApcSystem>();
            apcs.ApcToggleBreaker(second);
            apcs.ApcToggleBreaker(third);
            apcs.ApcToggleBreaker(fourth);
        });
        await RunSeconds(0.4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Finalizing, Is.False);
            Assert.That(_rule.FinaleLinks, Has.Count.EqualTo(1));
            Assert.That(_rule.FinaleLinks.Contains(_apc), Is.True);
            OpenShop();
            Assert.That(FragmentSector(_apc).Beacon, Is.EqualTo(eng));

            _rule.Required = 1;
            var rename = new NavMapBeaconConfigureBuiMessage(customLabel, true, Color.White) { Actor = _brain };
            SEntMan.EventBus.RaiseLocalEvent(engBeacon1, rename);
            Assert.That(SComp<NavMapBeaconComponent>(engBeacon1).Text, Is.EqualTo(customLabel));
        });
        await RunUntilSynced();
        cursor = await GetChatCursorAsync();

        await Server.WaitAssertion(StartFinale);
        await RunUntilSynced();
        var renamed = await ReadRadioMessagesAsync(cursor);
        await Server.WaitAssertion(() =>
        {
            Assert.That(renamed.Messages, Has.Count.EqualTo(1));
            Assert.That(renamed.Messages[0],
                Is.EqualTo(Loc.GetString("malf-ai-finale-start", ("seconds", 45f), ("needed", 1)) +
                    " " + Loc.GetString("malf-ai-finale-locate")));
            Assert.That(renamed.Messages[0], Does.Not.Contain(eng).And.Not.Contain(customLabel));
        });
        await RunSeconds(1.25f);
        await Server.WaitAssertion(() => Assert.That(_rule.Sectors[_apc].Beacon, Is.Empty));
    }

    [TestCase("general")]
    [TestCase("foreign-grid")]
    [TestCase("none")]
    public async Task FinaleStartUsesPowerMapHintWithoutStockBeacons(string mode)
    {
        await StartNetwork();
        EntityUid named = default;
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 30f;
            _rule.IncomeInterval = 200;
            switch (mode)
            {
                case "general":
                    SpawnAtCenter("DefaultStationBeacon");
                    named = SpawnInSector("APCBasic", 2);
                    SpawnInSector("DefaultStationBeaconEngineering", 2);
                    break;
                case "foreign-grid":
                {
                    var apcXform = SComp<TransformComponent>(_apc);
                    var stationGrid = apcXform.GridUid!.Value;
                    var maps = SEntMan.System<SharedMapSystem>();
                    var xforms = SEntMan.System<SharedTransformSystem>();
                    var tile = maps.GetTileRef(stationGrid, SComp<MapGridComponent>(stationGrid), Vector2i.Zero).Tile;
                    var foreignGrid = maps.CreateGridEntity(apcXform.MapID);
                    xforms.SetWorldPosition(foreignGrid.Owner, xforms.GetWorldPosition(_apc) + new Vector2(0, 5));
                    maps.SetTile(foreignGrid, Vector2i.Zero, tile);
                    var foreignBeacon = SEntMan.SpawnAttachedTo("DefaultStationBeaconEngineering",
                        new EntityCoordinates(foreignGrid.Owner, new Vector2(0.5f, 0.5f)));
                    var foreignXform = SComp<TransformComponent>(foreignBeacon);
                    Assert.That(foreignXform.GridUid, Is.EqualTo(foreignGrid.Owner));
                    Assert.That(foreignXform.GridUid, Is.Not.EqualTo(stationGrid));
                    Assert.That(foreignXform.MapID, Is.EqualTo(apcXform.MapID));
                    Assert.That(SComp<NavMapBeaconComponent>(foreignBeacon).Text,
                        Is.EqualTo(Loc.GetString("station-beacon-engineering")));
                    break;
                }
                case "none":
                    break;
            }

            Specialize(MalfAiSpecialization.Control);
            Capture();
        });
        await RunSeconds(0.5f);
        if (mode == "general")
        {
            await Server.WaitAssertion(() => Capture(named));
            await RunSeconds(0.5f);
            await Server.WaitAssertion(() =>
            {
                OpenShop();
                Assert.That(FragmentSector(named).Beacon, Is.EqualTo(Loc.GetString("station-beacon-engineering")));
                SelectKey(named, false);
                Assert.That(_rule.FinaleLinks, Is.EquivalentTo(new[] { _apc }));
            });
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links.ContainsKey(_apc), Is.True);
            var expectedRawBeacon = mode switch
            {
                "general" => Loc.GetString("station-beacon-general"),
                "foreign-grid" => Loc.GetString("station-beacon-engineering"),
                _ => string.Empty
            };
            var found = SEntMan.System<NavMapSystem>().TryGetNearestBeacon(_apc, out var nearest, out _);
            Assert.That(found, Is.EqualTo(mode != "none"));
            if (found)
                Assert.That(nearest!.Value.Comp.Text, Is.EqualTo(expectedRawBeacon));
            OpenShop();
            Assert.That(FragmentSector(_apc).Beacon, Is.Empty);
        });
        await RunUntilSynced();
        var cursor = await GetChatCursorAsync();

        await Server.WaitAssertion(StartFinale);
        await RunUntilSynced();
        var start = await ReadRadioMessagesAsync(cursor);
        await Server.WaitAssertion(() =>
        {
            Assert.That(start.Messages, Has.Count.EqualTo(1));
            var message = start.Messages[0];
            Assert.That(message, Is.EqualTo(Loc.GetString("malf-ai-finale-start", ("seconds", 30f), ("needed", 1)) +
                " " + Loc.GetString("malf-ai-finale-locate")));
            Assert.That(message, Does.Not.Contain(Loc.GetString("station-beacon-general"))
                .And.Not.Contain(Loc.GetString("station-beacon-engineering")));
        });
    }
}

public sealed partial class MalfAiRoundEndProbeSystem : EntitySystem
{
    public string? LastRoundEndText;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundEndMessageEvent>(OnRoundEnd);
    }

    private void OnRoundEnd(RoundEndMessageEvent args)
    {
        LastRoundEndText = args.RoundEndText;
    }
}

public sealed partial class MalfAiShuttleBlockerProbeSystem : EntitySystem
{
    public bool Block;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CommunicationConsoleCallShuttleAttemptEvent>(OnAttempt);
    }

    private void OnAttempt(ref CommunicationConsoleCallShuttleAttemptEvent args)
    {
        if (Block)
            args.Cancelled = true;
    }
}
