using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Chat.Systems;
using Content.Server.Pinpointer;
using Content.Server.Power.Components;
using Content.Shared.Access.Systems;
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

    private int CountTargets(EntityUid core, EntityUid station)
    {
        var count = 0;
        var grid = Transform(core).GridUid;
        var query = EntityQueryEnumerator<ApcComponent, StationAiWhitelistComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var whitelist, out var xform))
        {
            if (grid != null && xform.GridUid == grid && xform.Anchored && whitelist.Enabled && !IsRemoving(uid) &&
                _stations.GetOwningStation(uid) == station && CameraSees(uid))
                count++;
        }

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
            args.Action.Owner != rule.Capture)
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

        if (rule.Target != null || rule.Links.ContainsKey(args.Target) ||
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
        rule.Window?.StateDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-start", ("seconds", rule.Remaining)), ent.Owner);
    }

    private void CancelCapture(MalfAiRuleComponent rule, EntityUid brain)
    {
        rule.Target = null;
        rule.Remaining = 0;
        rule.Window?.StateDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-cancelled"), brain);
    }

    private void TickBackup(MalfAiRuleComponent rule, EntityUid brain)
    {
        if (rule.BackupUntil == null)
        {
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
        Release(rule);
        _popup.PopupCursor(Loc.GetString("malf-ai-power-lost"), brain);
    }

    internal void SelectFinaleLink(MalfAiRuleComponent rule, MalfAiSelectMessage msg)
    {
        if (rule.Finalizing || !TryGetEntity(msg.Apc, out var resolved) || resolved is not { } uid ||
            !rule.Links.ContainsKey(uid) || !HasComp<MalfAiLinkedComponent>(uid) || !Online(rule, uid))
            return;

        if (msg.Selected
                ? rule.FinaleLinks.Count < rule.FinaleLimit && rule.FinaleLinks.Add(uid)
                : rule.FinaleLinks.Remove(uid))
            rule.Window?.StateDirty();
    }

    internal void TryStartFinale(MalfAiRuleComponent rule, EntityUid brain)
    {
        if (!TryActive(brain, out var current, out var role) || current != rule ||
            role.Specialization == MalfAiSpecialization.None ||
            rule.Finalizing || role.Completed || Timing.CurTime < rule.FinaleReady ||
            rule.FinaleLinks.Count < rule.Required || rule.FinaleLinks.Count > rule.FinaleLimit)
            return;

        var areas = new List<string>(2);
        foreach (var uid in rule.FinaleLinks)
        {
            if (!rule.Links.ContainsKey(uid) || !HasComp<MalfAiLinkedComponent>(uid) || !Online(rule, uid))
                return;

            if (areas.Count < 2 && rule.Sectors.TryGetValue(uid, out var sector) &&
                !string.IsNullOrWhiteSpace(sector.Beacon) && !areas.Contains(sector.Beacon))
                areas.Add(sector.Beacon);
        }

        if (rule.Mask is { } mask && rule.FinaleLinks.Contains(mask.Apc))
            EndMask(rule);
        rule.Finalizing = true;
        rule.Held = 0;
        rule.FinaleStage = 0;
        rule.Window?.StateDirty();
        var announcement = Loc.GetString("malf-ai-finale-start", ("seconds", rule.HoldDuration),
            ("needed", rule.FinaleLinks.Count - rule.Required + 1));
        if (areas.Count > 0)
            announcement += " " + Loc.GetString("malf-ai-finale-areas", ("areas", string.Join(", ", areas)));
        _chat.DispatchStationAnnouncement(rule.Station, announcement);
    }

    private void AbortFinale(MalfAiRuleComponent rule, bool cleanup = false)
    {
        if (!rule.Finalizing)
            return;

        rule.Finalizing = false;
        rule.FinaleStage = 0;
        rule.FinaleReady = Timing.CurTime + rule.FinaleRetry;
        rule.Held = 0;
        rule.Window?.StateDirty();
        if (!cleanup && GameTicker.RunLevel == GameRunLevel.InRound && !EntityManager.ShuttingDown && !IsRemoving(rule.Station))
        {
            rule.Aborts++;
            _chat.DispatchStationAnnouncement(rule.Station, Loc.GetString("malf-ai-finale-abort"));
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

            if (rule.Mask?.Apc == uid || earners++ >= rule.IncomeLimit || role.Cpu >= rule.CpuCapacity)
            {
                rule.Links[uid] = 0;
                continue;
            }

            var time = elapsed + dt;
            if (time >= incomeInterval)
            {
                role.Cpu++;
                time = 0;
                rule.Window?.StateDirty();
            }

            rule.Links[uid] = time;
        }

        if (rule.Finalizing)
        {
            var previous = (int) rule.Held;
            rule.Held += dt;
            if (rule.Held >= rule.HoldDuration)
            {
                role.Completed = true;
                rule.Finalizing = false;
                rule.FinaleStage = 0;
                rule.FinaleLinks.Clear();
                _chat.DispatchStationAnnouncement(rule.Station, Loc.GetString("malf-ai-finale-success"));
                _popup.PopupCursor(Loc.GetString("malf-ai-complete"), brain);
            }
            else
            {
                TickFinaleHints(rule);
            }

            if (role.Completed || previous != (int) rule.Held)
                rule.Window?.StateDirty();
        }

        if (rule.Target is not { } target)
            return;

        // Only the single pending capture runs a full camera LOS query.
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
            rule.VisionDelay = 0.25f;

        var old = MathF.Ceiling(rule.Remaining);
        rule.Remaining -= dt;
        if (old != MathF.Ceiling(rule.Remaining))
            rule.Window?.StateDirty();
        if (rule.Remaining > 0)
            return;

        rule.Target = null;
        rule.Remaining = 0;
        if (rule.Decoy?.Target == target)
            EndDecoy(rule);
        if (rule.Spoof?.Target == target)
            EndSpoof(rule);
        rule.Links.Add(target, 0);
        rule.Captures++;
        if (!rule.Finalizing && !role.Completed && rule.FinaleLinks.Count < rule.FinaleLimit)
            rule.FinaleLinks.Add(target);
        var name = _nav.TryGetNearestBeacon(target, out var beacon, out _) ? beacon.Value.Comp.Text : null;
        rule.Sectors[target] = new MalfAiSector(GetNetEntity(target), name ?? string.Empty);
        EnsureComp<MalfAiLinkedComponent>(target);
        rule.Window?.StateDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-linked", ("count", rule.Links.Count)), brain);
    }

    private void Unlink(MalfAiRuleComponent rule, EntityUid uid)
    {
        if (!rule.Links.Remove(uid))
            return;

        rule.Sectors.Remove(uid, out var sector);
        OnBorgLinkLost(rule, uid, sector);
        ClearEffects(rule, uid);
        if (!TerminatingOrDeleted(uid))
            RemComp<MalfAiLinkedComponent>(uid);
        if (rule.FinaleLinks.Remove(uid) && rule.FinaleLinks.Count < rule.Required)
            AbortFinale(rule);
        if (rule.Brain is { } brain && TryActive(brain, out _, out var role) && role.Monitor)
            _popup.PopupCursor(Loc.GetString("malf-ai-lost", ("count", rule.Links.Count), ("sector", sector.DisplayName())), brain);
        rule.Window?.StateDirty();
    }
}
