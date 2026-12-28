using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Chat.Systems;
using Content.Server.Pinpointer;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.APC;
using Content.Shared.Emp;
using Content.Shared.GameTicking;
using Content.Shared.Popups;
using Content.Shared.Silicons.StationAi;
using Content.Shared.StationAi;
using Content.Shared.SurveillanceCamera.Components;
using Content.Trauma.Common.Effects;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private StationAiVisionSystem _vision = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private NavMapSystem _nav = default!;
    [Dependency] private CommonSparksSystem _sparks = default!;

    private void InitializeNetworkBreakers()
    {
        SubscribeLocalEvent<PowerNetworkBatteryComponent, ApcToggleMainBreakerMessage>(OnNetworkBreaker,
            after: [typeof(ApcSystem)]);
        SubscribeLocalEvent<PowerNetworkBatteryComponent, ApcToggleMainBreakerAttemptEvent>(OnNetworkBreakerAttempt);
        SubscribeLocalEvent<PowerNetworkBatteryComponent, EmpPulseEvent>(OnNetworkEmp, after: [typeof(ApcSystem)]);
    }

    private void OnNetworkBreaker(EntityUid uid, PowerNetworkBatteryComponent component, ApcToggleMainBreakerMessage args) =>
        CheckNetworkBreaker(uid);

    private void OnNetworkBreakerAttempt(Entity<PowerNetworkBatteryComponent> ent, ref ApcToggleMainBreakerAttemptEvent args) =>
        CheckNetworkBreaker(ent.Owner);

    private void OnNetworkEmp(Entity<PowerNetworkBatteryComponent> ent, ref EmpPulseEvent args) =>
        CheckNetworkBreaker(ent.Owner);

    // Observe both a successful trip and a reset of an already tripped breaker between network ticks.
    private void CheckNetworkBreaker(EntityUid uid)
    {
        if (!TryComp<ApcComponent>(uid, out var apc) || apc.MainBreakerEnabled)
            return;

        RemComp<MalfAiSignalComponent>(uid);
        RemComp<MalfAiBlackoutComponent>(uid);
        var rules = QueryRulesForCleanup();
        while (rules.MoveNext(out _, out var rule, out _, out _))
        {
            if (rule.Target == uid && rule.Brain is { } brain)
                CancelCapture(rule, brain);
            if (rule.Decoy?.Target == uid)
                EndDecoy(rule);
            if (rule.Spoof?.Target == uid)
                EndSpoof(rule);
            Unlink(rule, uid);
        }
    }

    private int CountTargets(EntityUid brain, EntityUid core, EntityUid station, out Dictionary<EntityUid, (string Id, string Name)> assignedDistricts, out int distinctDistricts)
    {
        var count = 0;
        var districts = new HashSet<string>();
        assignedDistricts = new();
        var grid = Transform(core).GridUid;
        var (access, keys) = CollectionAccess(brain);
        var query = EntityQueryEnumerator<ApcComponent, StationAiWhitelistComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var whitelist, out var xform))
        {
            // Breakers, charge and network initialization can change after selection.
            if (grid != null && xform.GridUid == grid && xform.Anchored && whitelist.Enabled && !IsRemoving(uid) &&
                _stations.GetOwningStation(uid) == station && HasComp<PowerNetworkBatteryComponent>(uid) &&
                (!TryComp<AccessReaderComponent>(uid, out var reader) || _access.IsAllowed(access, keys, uid, reader)) &&
                CameraSees(uid))
            {
                count++;
                if (GetStockArea(uid) is { } area)
                {
                    districts.Add(area.Id);
                    assignedDistricts.Add(uid, area);
                }
            }
        }

        distinctDistricts = districts.Count;
        return count;
    }

    internal int ActiveLinks(MalfAiRuleComponent rule)
    {
        var count = 0;
        foreach (var uid in rule.Links.Keys)
        {
            if (!IsRemoving(uid) && HasComp<MalfAiLinkedComponent>(uid) && Online(rule, uid))
                count++;
        }

        return count;
    }

    private bool IsLiveLink(MalfAiRuleComponent rule, EntityUid uid) =>
        rule.Links.ContainsKey(uid) && HasComp<MalfAiLinkedComponent>(uid) && Online(rule, uid);

    private bool Online(MalfAiRuleComponent rule, EntityUid target)
    {
        if (IsRemoving(target) || Paused(target) ||
            !TryComp<ApcComponent>(target, out var apc) || !apc.MainBreakerEnabled || apc.Net == null ||
            !TryComp<PowerNetworkBatteryComponent>(target, out var battery) ||
            !battery.NetworkBattery.Enabled || !battery.NetworkBattery.CanDischarge ||
            !(battery.NetworkBattery.CurrentStorage > 0 || battery.NetworkBattery.CurrentReceiving > 0) ||
            !TryComp<StationAiWhitelistComponent>(target, out var whitelist) || !whitelist.Enabled)
            return false;

        var xform = Transform(target);
        return xform.Anchored && xform.GridUid is { } grid && Transform(rule.Core).GridUid == grid &&
               _stations.GetOwningStation(target) == rule.Station;
    }

    private bool CameraSees(EntityUid target)
    {
        var xform = Transform(target);
        if (xform.GridUid is not { } grid || !TryComp<BroadphaseComponent>(grid, out var broadphase) ||
            !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var tile = _maps.LocalToTile(grid, map, xform.Coordinates);
        return _vision.IsAccessible((grid, broadphase, map), tile, sourceFilter: WorkingCamera);

        bool WorkingCamera(EntityUid uid)
        {
            if (IsRemoving(uid) || Paused(uid) ||
                !TryComp<SurveillanceCameraComponent>(uid, out var camera) || !camera.Active || camera.Mobile ||
                !TryComp<ApcPowerReceiverComponent>(uid, out var receiver) || !_power.IsPoweredCalculate(receiver))
                return false;

            var source = Transform(uid);
            return source.Anchored && source.GridUid == grid &&
                   (_maps.LocalToTile(grid, map, source.Coordinates) - tile).Length <= Comp<StationAiVisionComponent>(uid).Range;
        }
    }

    private void OnCapture(Entity<StationAiHeldComponent> ent, ref MalfAiCaptureEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !TryActive(ent.Owner, out var rule, out var role) ||
            args.Action.Owner != rule.Capture || role.Completed)
            return;

        args.Handled = true;
        if (role.Specialization == MalfAiSpecialization.None)
        {
            _popup.PopupCursor(Loc.GetString("malf-ai-specialization-required"), ent.Owner);
            return;
        }

        if (rule.Target == args.Target)
        {
            CancelCapture(rule, ent.Owner);
            return;
        }

        if (rule.Target != null || rule.Collecting != null || rule.Links.ContainsKey(args.Target) ||
            !Online(rule, args.Target) || !CameraSees(args.Target))
        {
            _popup.PopupCursor(Loc.GetString("malf-ai-denied"), ent.Owner);
            return;
        }

        if (rule.ProtectedUntil.TryGetValue(args.Target, out var until) && Timing.CurTime < until)
        {
            var seconds = (int) Math.Ceiling((until - Timing.CurTime).TotalSeconds);
            _popup.PopupCursor(Loc.GetString("malf-ai-protected", ("seconds", seconds)), ent.Owner);
            return;
        }

        if (!_access.IsAllowed(ent.Owner, args.Target))
        {
            _popup.PopupCursor(Loc.GetString("malf-ai-denied"), ent.Owner);
            return;
        }

        rule.Target = args.Target;
        _sparks.DoSparks(args.Target, maxSparks: 2);
        rule.Remaining = role.Accelerator
            ? EffectiveAcceleratedDuration(rule, role)
            : EffectiveCaptureDuration(rule, role);
        rule.VisionDelay = 0;
        rule.Window?.MarkDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-start", ("seconds", rule.Remaining)), ent.Owner);
    }

    private void CancelCapture(MalfAiRuleComponent rule, EntityUid brain)
    {
        rule.Target = null;
        rule.Remaining = 0;
        rule.Window?.MarkDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-cancelled"), brain);
    }

    private void TickBackup(MalfAiRuleComponent rule, EntityUid brain)
    {
        if (rule.BackupUntil == null)
        {
            // The hotbar reserves the player's slots by action UID while the actions are detached.
            if (rule.Shop is { } shop && rule.Capture is { } capture)
            {
                _actions.SetTemporary(shop, false);
                _actions.SetTemporary(capture, false);
                rule.BackupActions = (brain, shop, capture);
            }

            Suspend(rule);
            rule.BackupUntil = Timing.CurTime + rule.BackupGrace;
            _popup.PopupCursor(Loc.GetString("malf-ai-backup", ("seconds", rule.BackupGrace.TotalSeconds)), brain);
        }

        if (Timing.CurTime >= rule.BackupUntil)
        {
            ExpireBackup(rule, brain);
            return;
        }

        // A working APC keeps its partial interval, but engineers can still remove links.
        foreach (var uid in rule.Links.Keys)
        {
            if (!HasComp<MalfAiLinkedComponent>(uid) || !Online(rule, uid))
                Unlink(rule, uid);
        }
    }

    private void ExpireBackup(MalfAiRuleComponent rule, EntityUid brain)
    {
        Release(rule, keepBackupActions: true);
        _popup.PopupCursor(Loc.GetString("malf-ai-power-lost"), brain);
    }

    internal void SelectFinaleLink(MalfAiRuleComponent rule, MalfAiSelectMessage msg)
    {
        if (rule.Outcome != MalfAiOutcome.Pending || rule.Finalizing || !TryGetEntity(msg.Apc, out var resolved) || resolved is not { } uid ||
            !IsLiveLink(rule, uid))
            return;

        if (msg.Selected
                ? rule.FinaleLinks.Count < rule.FinaleLimit && rule.FinaleLinks.Add(uid)
                : rule.FinaleLinks.Remove(uid))
            rule.Window?.MarkDirty();
    }

    private bool CanStartFinale(MalfAiRuleComponent rule, MalfAiRoute route)
    {
        if (route != MalfAiRoute.Extraction ||
            rule.Outcome != MalfAiOutcome.Pending || rule.Finalizing || Timing.CurTime < rule.FinaleReady ||
            rule.FinaleLinks.Count < rule.Required || rule.FinaleLinks.Count > rule.FinaleLimit)
            return false;

        foreach (var uid in rule.FinaleLinks)
        {
            if (!IsLiveLink(rule, uid))
                return false;
        }

        return true;
    }

    internal void TryStartFinale(MalfAiRuleComponent rule, EntityUid brain, MalfAiRoute route, NetEntity[] targets)
    {
        if (!TryActive(brain, out var current, out var role) || current != rule ||
            role.Specialization == MalfAiSpecialization.None || role.Completed || rule.Finalizing)
            return;

        if (targets == null || targets.Length != rule.FinaleLinks.Count ||
            !MatchesFinaleTargets(rule, targets))
        {
            rule.Window?.MarkDirty();
            _popup.PopupCursor(Loc.GetString("malf-ai-launch-keys-changed"), brain);
            return;
        }

        if (!CanStartFinale(rule, route))
            return;

        var areas = new List<string>(rule.RequiredFragmentCount);
        if (!HasTransmissionSources(rule, areas))
            return;
        StopCollection(rule);

        rule.Route = route;
        rule.AnnouncedAreas.Clear();
        rule.AnnouncedAreas.UnionWith(areas);
        if (rule.Mask is { } mask && rule.FinaleLinks.Contains(mask.Apc))
            EndMask(rule);
        rule.Finalizing = true;
        rule.Held = 0;
        rule.FinaleStage = 0;
        rule.Window?.MarkDirty();
        var announcement = Loc.GetString("malf-ai-transmission-start",
            ("seconds", rule.FinaleDuration),
            ("needed", rule.FinaleLinks.Count - rule.Required + 1));
        announcement += " " + (areas.Count > 0
            ? Loc.GetString("malf-ai-finale-areas", ("areas", string.Join(", ", areas)))
            : Loc.GetString("malf-ai-finale-locate"));
        _chat.DispatchStationAnnouncement(rule.Station, announcement);
        // Blackout is cover for an active transmission, not a second victory condition.
        StartBlackout(rule, new List<EntityUid>(rule.FinaleLinks), 2 * IncidentLimit(LiveAssignedCrew(rule)) + 1);
        rule.NextIncidentTick = Timing.CurTime + TimeSpan.FromSeconds(1);
    }

    private bool MatchesFinaleTargets(MalfAiRuleComponent rule, NetEntity[] targets)
    {
        foreach (var uid in rule.FinaleLinks)
        {
            if (!IsLiveLink(rule, uid) || Array.IndexOf(targets, GetNetEntity(uid)) < 0)
                return false;
        }

        return true;
    }

    private void AbortFinale(MalfAiRuleComponent rule, bool cleanup = false)
    {
        if (!rule.Finalizing)
            return;

        rule.Finalizing = false;
        ClearBlackout(rule);
        rule.NextIncidentTick = null;
        rule.AnnouncedAreas.Clear();
        rule.SourceCheckDelay = 0;
        rule.FinaleStage = 0;
        rule.FinaleReady = Timing.CurTime + rule.FinaleRetry;
        rule.Held = 0;
        rule.Window?.MarkDirty();
        if (!cleanup && rule.Outcome == MalfAiOutcome.Pending && GameTicker.RunLevel == GameRunLevel.InRound &&
            !EntityManager.ShuttingDown && !IsRemoving(rule.Station))
        {
            rule.Aborts++;
            _chat.DispatchStationAnnouncement(rule.Station, Loc.GetString("malf-ai-transmission-abort"));
        }
    }

    private void TickNetwork(MalfAiRuleComponent rule, MalfAiRoleComponent role, EntityUid brain, float dt)
    {
        TickAbilities(rule, role);
        var incomeInterval = EffectiveIncomeInterval(rule, role);
        // Count only uninterrupted simulation time. Never catch up on missed ticks.
        var earners = 0;
        foreach (var (uid, elapsed) in rule.Links)
        {
            if (!HasComp<MalfAiLinkedComponent>(uid) || !Online(rule, uid))
            {
                Unlink(rule, uid);
                continue;
            }

            if (rule.Mask?.Apc == uid || rule.Collecting == uid ||
                earners++ >= rule.IncomeLimit || role.Cpu >= rule.CpuCapacity)
            {
                rule.Links[uid] = 0;
                continue;
            }

            var time = elapsed + dt;
            if (time >= incomeInterval)
            {
                role.Cpu++;
                time = 0;
                rule.Window?.MarkDirty();
            }

            rule.Links[uid] = time;
        }

        if (rule.Finalizing)
            TickFinale(rule, role, brain, dt);
        else
            TickExtraction(rule, brain, dt);

        // The finale skips TickExtraction. Pending snapshots check the same deadline in GetNewState.
        if (rule.Window is { PendingStateUpdate: false, NextBeaconCheck: { } due } && Timing.CurTime >= due)
            CollectionSources(rule, SourceQuery.CheckWindow);

        if (rule.Target is not { } target)
            return;

        // Capture and collection share a single vision check interval.
        rule.VisionDelay -= dt;
        var checkVision = rule.VisionDelay <= 0 || rule.Remaining <= dt;
        // IsAllowed writes a reader log. Only check it on the two access attempts.
        if (!Online(rule, target) || (checkVision && !CameraSees(target)) ||
            (rule.Remaining <= dt && !_access.IsAllowed(brain, target)))
        {
            CancelCapture(rule, brain);
            return;
        }

        if (checkVision)
            rule.VisionDelay = VisionCheckInterval;

        var old = MathF.Ceiling(rule.Remaining);
        rule.Remaining -= dt;
        if (old != MathF.Ceiling(rule.Remaining))
            rule.Window?.MarkDirty();
        if (rule.Remaining > 0)
            return;

        rule.Target = null;
        rule.Remaining = 0;
        // Keep the public warning in place when a decoy becomes a real link.
        rule.Links.Add(target, 0);
        if (rule.Decoy?.Target == target)
            EndDecoy(rule);
        if (rule.Spoof?.Target == target)
            EndSpoof(rule);
        rule.Captures++;
        if (!rule.Finalizing && !role.Completed && rule.FinaleLinks.Count < rule.FinaleLimit)
            rule.FinaleLinks.Add(target);
        rule.Sectors[target] = new MalfAiSector(GetNetEntity(target), StockArea(target) ?? string.Empty);
        EnsureComp<MalfAiLinkedComponent>(target);
        EnsureComp<MalfAiDisplayComponent>(target);
        rule.Window?.MarkDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-linked", ("count", rule.Links.Count)), brain);
    }

    private void Unlink(MalfAiRuleComponent rule, EntityUid uid)
    {
        if (!rule.Links.Remove(uid))
            return;

        // The same APC may be captured again later, but a reset retires its committed beacon.
        RemoveSignalMarker(rule, uid);
        if (TryComp<MalfAiBlackoutComponent>(uid, out var blackout) && blackout.Rule == rule)
            RemComp<MalfAiBlackoutComponent>(uid);
        if (TryComp<MalfAiBlackoutSourceComponent>(uid, out var source) && source.Effect?.Rule == rule)
            EndSharedBlackout(source);

        if (rule.Collecting == uid)
            StopCollection(rule);
        rule.Fragments.Remove(uid);
        rule.Sectors.Remove(uid, out var sector);
        // Keep the captured network number even when the APC itself has already gone.
        sector = sector with { Beacon = StockArea(uid) ?? string.Empty };
        OnBorgLinkLost(rule, uid, sector);
        ClearEffects(rule, uid);
        if (!TerminatingOrDeleted(uid))
            RemoveLinkDisplay(uid);
        if (rule.FinaleLinks.Remove(uid) && rule.FinaleLinks.Count < rule.Required)
            AbortFinale(rule);
        if (rule.Brain is { } brain && TryActive(brain, out _, out var role) && role.Monitor)
            _popup.PopupCursor(Loc.GetString("malf-ai-lost", ("count", rule.Links.Count), ("sector", sector.DisplayName())), brain);
        rule.Window?.MarkDirty();
    }

    private void RemoveLinkDisplay(EntityUid uid)
    {
        RemComp<MalfAiLinkedComponent>(uid);
        RemComp<MalfAiDisplayComponent>(uid);
    }
}
