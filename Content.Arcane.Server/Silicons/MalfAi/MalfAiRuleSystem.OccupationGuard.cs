using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Damage.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.StatusEffectNew;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private StaminaSystem _guardStamina = default!;
    [Dependency] private MovementModStatusSystem _guardMovement = default!;
    [Dependency] private StatusEffectsSystem _guardStatuses = default!;

    internal static readonly EntProtoId OccupationGuardProto = "MalfAiOccupationGuard";
    internal static readonly EntProtoId OccupationSlowProto = "MalfAiOccupationFieldSlowdown";

    private readonly Dictionary<MalfAiOccupation, EntityUid> _occupationGuards = new();

    internal const float OccupationGuardRadius = 3f;
    private static readonly TimeSpan GuardPeriod = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan GuardWarning = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan GuardSlow = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan GuardDisableDuration = TimeSpan.FromSeconds(3);
    private static readonly Color GuardIdleColor = Color.FromHex("#7855c6");
    private static readonly Color GuardWarningColor = Color.FromHex("#ff4937");

    private void InitializeOccupationGuards()
    {
        SubscribeLocalEvent<MalfAiOccupationGuardComponent, ExaminedEvent>(OnOccupationGuardExamine);
        SubscribeLocalEvent<MalfAiOccupationGuardComponent, GetVerbsEvent<AlternativeVerb>>(OnOccupationGuardVerb);
        SubscribeLocalEvent<MalfAiOccupationGuardComponent, MalfAiDiagnosticEvent>(OnOccupationGuardDisabled);
        SubscribeLocalEvent<MalfAiOccupationGuardComponent, ComponentShutdown>(OnOccupationGuardShutdown);
    }

    private void StartOccupationGuards(MalfAiOccupation occupation)
    {
        if (!occupation.Active || !IsOccupationLive(occupation) || _occupationGuards.ContainsKey(occupation) ||
            !TryComp<MapGridComponent>(occupation.Grid, out var map))
            return;

        // A guard stands near the occupation node, not on it or on the APC. The
        // existing floor, obstacle and occupant checks also work on this node.
        var grid = occupation.Grid;
        var origin = _maps.LocalToTile(grid, map, Transform(occupation.Node).Coordinates);
        var used = new HashSet<(EntityUid Grid, Vector2i Tile)>
        {
            (grid, origin),
            (grid, _maps.LocalToTile(grid, map, Transform(occupation.Apc).Coordinates)),
        };

        // An open door may not block the normal safe-spawn mask, but its
        // doorway is still a bad place for a projector. Keep searching.
        EntityCoordinates coords;
        Vector2i tile;
        while (true)
        {
            if (!TryFindSafeSpawnTile(occupation.Rule.Station, occupation.Node, grid, used, out coords, out tile) ||
                (tile - origin).Length > 2f)
                return;

            if (_lookup.GetEntitiesInRange<DoorComponent>(coords, 0.4f).Count == 0)
                break;

            used.Add((grid, tile));
        }

        var uid = Spawn(OccupationGuardProto, coords);
        var guard = Comp<MalfAiOccupationGuardComponent>(uid);
        guard.Occupation = occupation;
        guard.Tile = tile;
        guard.NextWarning = Timing.CurTime;
        _occupationGuards.Add(occupation, uid);
        _sparks.DoSparks(uid, maxSparks: 2);
    }

    private bool IsOccupationGuardLive(Entity<MalfAiOccupationGuardComponent> ent) =>
        ent.Comp.Occupation is { Active: true } occupation &&
        _occupationGuards.TryGetValue(occupation, out var owned) && owned == ent.Owner &&
        !IsRemoving(ent.Owner) && !Paused(ent.Owner) &&
        IsOccupationLive(occupation) && Transform(ent.Owner).Anchored &&
        Transform(ent.Owner).GridUid == occupation.Grid &&
        TryComp<MapGridComponent>(occupation.Grid, out var map) &&
        _maps.LocalToTile(occupation.Grid, map, Transform(ent.Owner).Coordinates) == ent.Comp.Tile;

    private void TickOccupationGuards(MalfAiOccupation occupation)
    {
        if (!_occupationGuards.TryGetValue(occupation, out var uid) ||
            !TryComp<MalfAiOccupationGuardComponent>(uid, out var guard))
            return;

        if (!IsOccupationGuardLive((uid, guard)))
        {
            RemoveOccupationGuard(uid, occupation);
            return;
        }

        var now = Timing.CurTime;
        // A single pulse per period: a lag spike cannot emit several at once.
        if (guard.PulseAt is { } pulse)
        {
            if (now < pulse)
                return;

            guard.PulseAt = null;
            guard.NextWarning = now + GuardPeriod - GuardWarning;
            _pointLight.SetColor(uid, GuardIdleColor);
            _sparks.DoSparks(uid, maxSparks: 2);
            PulseOccupationGuard((uid, guard), occupation);
        }
        else if (now >= guard.NextWarning)
        {
            guard.PulseAt = now + GuardWarning;
            _pointLight.SetColor(uid, GuardWarningColor);
            _popup.PopupEntity(Loc.GetString("malf-ai-occupation-guard-warning"), uid);
        }
    }

    private void PulseOccupationGuard(Entity<MalfAiOccupationGuardComponent> ent, MalfAiOccupation occupation)
    {
        // This is a local native stamina/status effect, not a change to crew
        // allegiance, health, control, equipment or any station system.
        ReleaseGuardSlows(ent.Comp);
        var origin = Transform(ent.Owner);
        foreach (var (uid, stamina) in _lookup.GetEntitiesInRange<StaminaComponent>(origin.Coordinates, OccupationGuardRadius))
        {
            if (uid == occupation.Rule.Brain || IsRemoving(uid) || Paused(uid) ||
                !_mobs.IsAlive(uid) || _snapshotContainers.IsEntityInContainer(uid) ||
                Transform(uid).GridUid != occupation.Grid ||
                !_interaction.InRangeUnobstructed(ent.Owner, uid, OccupationGuardRadius,
                    CollisionGroup.Opaque))
                continue;

            _guardStamina.TakeStaminaDamage(uid, 32f, stamina, source: ent.Owner);
            if (IsRemoving(uid) || _guardStatuses.HasStatusEffect(uid, OccupationSlowProto) ||
                !_guardMovement.TryUpdateMovementSpeedModDuration(uid, OccupationSlowProto, GuardSlow, 0.6f) ||
                !_guardStatuses.TryGetStatusEffect(uid, OccupationSlowProto, out var effect))
                continue;

            ent.Comp.Slows[uid] = effect.Value;
        }
    }

    private void OnOccupationGuardExamine(Entity<MalfAiOccupationGuardComponent> ent, ref ExaminedEvent args)
    {
        if (IsOccupationGuardLive(ent))
            args.PushText(Loc.GetString("malf-ai-occupation-guard-examine"));
    }

    private void OnOccupationGuardVerb(Entity<MalfAiOccupationGuardComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool ||
            !CanUseMultitool(ent.Owner, user, tool) || !IsOccupationGuardLive(ent) ||
            ent.Comp.Occupation is not { } occupation)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-occupation-guard-disable"),
            Act = () =>
            {
                if (CanUseMultitool(ent.Owner, user, tool) && IsOccupationGuardLive(ent))
                    StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, ent.Comp, occupation.Rule,
                        new MalfAiDiagnosticEvent(++_diagnosticToken)), GuardDisableDuration);
            },
        });
    }

    private void OnOccupationGuardDisabled(Entity<MalfAiOccupationGuardComponent> ent, ref MalfAiDiagnosticEvent args)
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) ||
            !CanUseMultitool(ent.Owner, args.User, attempt.Tool) || !IsOccupationGuardLive(ent) ||
            ent.Comp.Occupation is not { } occupation || attempt.Rule != occupation.Rule)
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("malf-ai-occupation-guard-disabled"), ent.Owner, args.User);
        RemoveOccupationGuard(ent.Owner, occupation);
    }

    private void OnOccupationGuardShutdown(Entity<MalfAiOccupationGuardComponent> ent, ref ComponentShutdown args)
    {
        CancelToolAttempts(ent.Comp);
        ReleaseGuardSlows(ent.Comp);
    }

    private void ReleaseGuardSlows(MalfAiOccupationGuardComponent guard)
    {
        foreach (var (target, effect) in guard.Slows)
        {
            if (!IsRemoving(target) && _guardStatuses.TryGetStatusEffect(target, OccupationSlowProto, out var current) &&
                current == effect)
                _guardStatuses.TryRemoveStatusEffect(target, OccupationSlowProto);
        }

        guard.Slows.Clear();
    }

    private void RemoveOccupationGuard(EntityUid uid, MalfAiOccupation occupation)
    {
        if (!TryComp<MalfAiOccupationGuardComponent>(uid, out var guard) || guard.Occupation != occupation)
            return;

        CancelToolAttempts(guard);
        ReleaseGuardSlows(guard);
        guard.Occupation = null;
        if (!IsRemoving(uid))
            QueueDel(uid);
        // Keep the ownership entry as a tombstone until the lease ends: it is
        // never a respawner, even if the guard was broken in the first second.
    }

    private void ClearOccupationGuards(MalfAiOccupation occupation)
    {
        if (_occupationGuards.Remove(occupation, out var uid))
            RemoveOccupationGuard(uid, occupation);
    }
}
