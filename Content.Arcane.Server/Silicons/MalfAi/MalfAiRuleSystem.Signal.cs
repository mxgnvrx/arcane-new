using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.Power.Components;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private TurfSystem _turf = default!;

    internal static readonly EntProtoId SignalDroneProto = "MobHivebotStrong";
    internal static readonly EntProtoId SignalEscortProto = "MobHivebot";
    internal static readonly TimeSpan DefaultSignalDelay = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan DefaultSignalDuration = TimeSpan.FromSeconds(180);

    private const int SignalSpawnRadius = 3;
    private static readonly Vector2i[] SignalSpawnOffsets = BuildSignalSpawnOffsets(SignalSpawnRadius);

    internal TimeSpan SignalDelay = DefaultSignalDelay;
    internal TimeSpan SignalDuration = DefaultSignalDuration;

    private readonly Dictionary<MalfAiRuleComponent, MalfAiSignalState> _signals = new();

    private enum MalfAiSignalPhase : byte
    {
        Countdown,
        Active,
        Completed,
    }

    private readonly record struct SignalSource(EntityUid Apc, EntityUid Grid, string Sector);

    private sealed class MalfAiSignalState(EntityUid station)
    {
        public readonly EntityUid Station = station;
        public readonly List<SignalSource> Sources = new(MalfAiRuleComponent.RequiredFragments);
        public readonly HashSet<EntityUid> Drones = new();
        public MalfAiSignalPhase Phase;
        public TimeSpan ArrivalTime;
        public TimeSpan MidWarningTime;
        public TimeSpan ExpiryTime;
        public bool MidWarningSent;
        public int WaveDepth;
    }

    private void InitializeSignal()
    {
        SubscribeLocalEvent<MalfAiSignalComponent, ExaminedEvent>(OnSignalSourceExamine);
        SubscribeLocalEvent<MalfAiSignalComponent, ComponentShutdown>(OnToolTargetShutdown);
        SubscribeLocalEvent<MalfAiSignalDroneComponent, ExaminedEvent>(OnSignalDroneExamine);
        SubscribeLocalEvent<MalfAiSignalDroneComponent, ComponentShutdown>(OnSignalDroneShutdown);
    }

    internal void StartSignal(MalfAiRuleComponent rule, List<EntityUid> sources, int limit)
    {
        if (_signals.ContainsKey(rule) ||
            rule.Outcome != MalfAiOutcome.Won ||
            rule.Route != MalfAiRoute.Extraction ||
            GameTicker.RunLevel != GameRunLevel.InRound ||
            EntityManager.ShuttingDown ||
            !HasLiveStation(rule.Station))
            return;

        var cappedLimit = Math.Clamp(limit, 1, MalfAiRuleComponent.RequiredFragments);
        var candidates = new List<SignalSource>();
        var seen = new HashSet<EntityUid>();

        foreach (var uid in sources)
        {
            if (seen.Add(uid) && TryResolveSignalSource(rule, uid, out var source))
                candidates.Add(source);
        }

        if (candidates.Count == 0)
        {
            ContainStation(rule);
            rule.NextIncidentTick = null;
            return;
        }

        if (candidates.Count > cappedLimit)
        {
            for (var i = 0; i < cappedLimit; i++)
            {
                var pick = RobustRandom.Next(i, candidates.Count);
                (candidates[i], candidates[pick]) = (candidates[pick], candidates[i]);
            }

            candidates.RemoveRange(cappedLimit, candidates.Count - cappedLimit);
        }

        var now = Timing.CurTime;
        var delay = SignalDelay > TimeSpan.Zero ? SignalDelay : TimeSpan.FromSeconds(1);
        var state = new MalfAiSignalState(rule.Station)
        {
            Phase = MalfAiSignalPhase.Countdown,
            WaveDepth = candidates.Count >= 3 ? 3 : 2,
            ArrivalTime = now + delay,
            MidWarningTime = now + TimeSpan.FromTicks(delay.Ticks / 2),
        };

        foreach (var source in candidates)
        {
            state.Sources.Add(source);
            var marker = EnsureComp<MalfAiSignalComponent>(source.Apc);
            marker.Rule = rule;
            marker.Station = rule.Station;
            marker.Grid = source.Grid;
            marker.ArrivalTime = state.ArrivalTime;
            marker.Sector = source.Sector;
            _sparks.DoSparks(source.Apc, maxSparks: 2);
        }

        if (rule.Crisis == MalfAiCrisisOutcome.None)
            rule.Crisis = MalfAiCrisisOutcome.Pending;
        _signals[rule] = state;
        rule.NextIncidentTick = now + TimeSpan.FromSeconds(1);

        var seconds = Math.Max(1, (int) Math.Ceiling(delay.TotalSeconds));
        _chat.DispatchStationAnnouncement(
            state.Station,
            Loc.GetString("malf-ai-signal-start",
                ("sectors", FormatSignalSectors(state.Sources)),
                ("seconds", seconds),
                ("count", state.Sources.Count)),
            playDefaultSound: false);
    }

    private void TickSignal(MalfAiRuleComponent rule)
    {
        if (!_signals.TryGetValue(rule, out var state) || state.Phase == MalfAiSignalPhase.Completed)
        {
            ClearSignal(rule);
            return;
        }

        if (GameTicker.RunLevel != GameRunLevel.InRound ||
            EntityManager.ShuttingDown ||
            !HasLiveStation(state.Station))
        {
            ClearSignal(rule);
            return;
        }

        if (state.Phase == MalfAiSignalPhase.Countdown)
        {
            TickSignalCountdown(rule, state);
            return;
        }

        if (state.Phase == MalfAiSignalPhase.Active)
            TickSignalActive(rule, state);
    }

    internal void ClearSignal(MalfAiRuleComponent rule)
    {
        rule.NextIncidentTick = null;
        if (!_signals.Remove(rule, out var state))
            return;

        foreach (var source in state.Sources)
            RemoveSignalMarker(rule, source.Apc);

        state.Sources.Clear();
        DespawnSignalDrones(rule, state);
    }

    private bool SignalSourcesCleared(MalfAiRuleComponent rule)
    {
        if (!_signals.TryGetValue(rule, out var state) || state.Station != rule.Station ||
            state.Phase != MalfAiSignalPhase.Countdown || state.Sources.Count == 0)
            return false;

        foreach (var source in state.Sources)
        {
            if (IsSignalSourceIntact(rule, source))
                return false;
        }

        return true;
    }

    private bool IsSignalSourceIntact(MalfAiRuleComponent rule, SignalSource source) =>
        !rule.ProtectedUntil.ContainsKey(source.Apc) &&
        IsSignalSourceActive(rule.Station, source.Apc, source.Grid) &&
        TryComp<MalfAiSignalComponent>(source.Apc, out var marker) &&
        ReferenceEquals(marker.Rule, rule);

    private void TickSignalCountdown(MalfAiRuleComponent rule, MalfAiSignalState state)
    {
        List<string>? disrupted = null;
        for (var i = state.Sources.Count - 1; i >= 0; i--)
        {
            var source = state.Sources[i];
            if (IsSignalSourceIntact(rule, source))
                continue;

            RemoveSignalMarker(rule, source.Apc);
            state.Sources.RemoveAt(i);
            (disrupted ??= []).Add(source.Sector);
        }

        if (disrupted != null)
        {
            disrupted.Reverse();
            var lost = string.Join(", ", disrupted);
            if (state.Sources.Count == 0)
            {
                var station = state.Station;
                state.Phase = MalfAiSignalPhase.Completed;
                ContainStation(rule);
                ClearSignal(rule);
                _chat.DispatchCompactStationAnnouncement(
                    station,
                    Loc.GetString("malf-ai-signal-cancelled", ("sectors", lost)),
                    playDefaultSound: false);
                return;
            }

            _chat.DispatchCompactStationAnnouncement(
                state.Station,
                Loc.GetString("malf-ai-signal-source-disrupted",
                    ("sectors", lost),
                    ("remaining", state.Sources.Count),
                    ("active", FormatSignalSectors(state.Sources))),
                playDefaultSound: false);
        }

        if (Timing.CurTime >= state.ArrivalTime)
        {
            SpawnSignalWave(rule, state);
            return;
        }

        if (!state.MidWarningSent && Timing.CurTime >= state.MidWarningTime)
        {
            state.MidWarningSent = true;
            var seconds = Math.Max(1, SecondsLeft(state.ArrivalTime));
            _chat.DispatchCompactStationAnnouncement(
                state.Station,
                Loc.GetString("malf-ai-signal-update",
                    ("seconds", seconds),
                    ("count", state.Sources.Count),
                    ("sectors", FormatSignalSectors(state.Sources))),
                playDefaultSound: false);
        }
    }

    private void SpawnSignalWave(MalfAiRuleComponent rule, MalfAiSignalState state)
    {
        var duration = SignalDuration > TimeSpan.Zero ? SignalDuration : TimeSpan.FromSeconds(1);
        var expiresAt = Timing.CurTime + duration;
        var usedTiles = new HashSet<(EntityUid Grid, Vector2i Tile)>();
        var spawnedSectors = new List<string>(state.Sources.Count);
        var failedSectors = new List<string>(state.Sources.Count);
        var landingNodes = new List<EntityUid>(state.Sources.Count);
        foreach (var source in state.Sources)
        {
            landingNodes.Add(source.Apc);
            RemoveSignalMarker(rule, source.Apc);
        }

        // Trip surviving beacons before spawning drones/sparks so spawn side effects cannot
        // convert an active breach into a false containment.
        BreachStation(rule, landingNodes);

        // Give every sector a landing chance before using any spare clear tiles for escorts.
        // Tight corridors get a smaller squad; blocked rooms still suffer the electrical breach.
        for (var wave = 0; wave < state.WaveDepth; wave++)
        {
            foreach (var source in state.Sources)
            {
                if (!TryFindSafeSpawnTile(state.Station, source.Apc, source.Grid, usedTiles, out var coords, out var tile))
                {
                    if (wave == 0 && !failedSectors.Contains(source.Sector))
                        failedSectors.Add(source.Sector);
                    continue;
                }

                usedTiles.Add((source.Grid, tile));
                var drone = Spawn(wave == 0 ? SignalDroneProto : SignalEscortProto, coords);
                if (TryComp<HTNComponent>(drone, out var htn))
                    htn.Blackboard.SetValue(NPCBlackboard.NavSmash, false);

                var marker = EnsureComp<MalfAiSignalDroneComponent>(drone);
                marker.Rule = rule;
                marker.Source = source.Apc;
                marker.ExpiresAt = expiresAt;
                marker.Sector = source.Sector;
                state.Drones.Add(drone);
                if (wave == 0 && !spawnedSectors.Contains(source.Sector))
                    spawnedSectors.Add(source.Sector);
                _sparks.DoSparks(drone, maxSparks: 2);
            }
        }

        state.Sources.Clear();

        if (state.Drones.Count == 0)
        {
            var station = state.Station;
            state.Phase = MalfAiSignalPhase.Completed;
            ClearSignal(rule);
            if (failedSectors.Count > 0)
            {
                _chat.DispatchCompactStationAnnouncement(
                    station,
                    Loc.GetString("malf-ai-signal-blocked", ("sectors", string.Join(", ", failedSectors))),
                    playDefaultSound: false);
            }

            return;
        }

        state.Phase = MalfAiSignalPhase.Active;
        state.ExpiryTime = expiresAt;
        _chat.DispatchStationAnnouncement(
            state.Station,
            Loc.GetString("malf-ai-signal-arrived",
                ("count", state.Drones.Count),
                ("sectors", string.Join(", ", spawnedSectors))));
    }

    private void TickSignalActive(MalfAiRuleComponent rule, MalfAiSignalState state)
    {
        List<EntityUid>? released = null;
        List<EntityUid>? playerOwned = null;
        foreach (var drone in state.Drones)
        {
            if (IsRemoving(drone) ||
                !TryComp<MalfAiSignalDroneComponent>(drone, out var marker) ||
                !ReferenceEquals(marker.Rule, rule))
            {
                (released ??= []).Add(drone);
                continue;
            }

            if (IsPlayerOwned(drone))
            {
                (playerOwned ??= []).Add(drone);
                (released ??= []).Add(drone);
            }
        }

        if (released != null)
        {
            foreach (var uid in released)
                state.Drones.Remove(uid);
        }

        if (playerOwned != null)
        {
            foreach (var uid in playerOwned)
                RemComp<MalfAiSignalDroneComponent>(uid);
        }

        if (state.Drones.Count == 0)
        {
            state.Phase = MalfAiSignalPhase.Completed;
            ClearSignal(rule);
            return;
        }

        if (Timing.CurTime < state.ExpiryTime)
            return;

        var station = state.Station;
        var hadLiving = DespawnSignalDrones(rule, state);
        state.Phase = MalfAiSignalPhase.Completed;
        ClearSignal(rule);
        if (hadLiving)
        {
            _chat.DispatchCompactStationAnnouncement(
                station,
                Loc.GetString("malf-ai-signal-expired"),
                playDefaultSound: false);
        }
    }

    private bool ActiveSignalSource(EntityUid uid, MalfAiSignalComponent marker) =>
        marker.Rule is { } rule && IsPendingCrisis(rule) && _signals.TryGetValue(rule, out var state) &&
        state.Phase == MalfAiSignalPhase.Countdown && Timing.CurTime < state.ArrivalTime &&
        state.Station == rule.Station && state.Sources.Exists(source => source.Apc == uid && source.Grid == marker.Grid) &&
        !rule.ProtectedUntil.ContainsKey(uid) && IsSignalSourceActive(state.Station, uid, marker.Grid);

    private void OnSignalSourceExamine(Entity<MalfAiSignalComponent> ent, ref ExaminedEvent args)
    {
        if (!ActiveSignalSource(ent.Owner, ent.Comp))
            return;

        var seconds = Math.Max(1, SecondsLeft(ent.Comp.ArrivalTime));
        using (args.PushGroup(nameof(MalfAiSignalComponent)))
        {
            args.PushMarkup(Loc.GetString("malf-ai-signal-examine", ("seconds", seconds)));
            if (args.IsInDetailsRange)
                args.PushText(Loc.GetString(HasComp<MalfAiLinkedComponent>(ent.Owner)
                    ? "malf-ai-signal-examine-details"
                    : "malf-ai-signal-examine-breaker"));
        }
    }

    private void OnSignalDroneExamine(Entity<MalfAiSignalDroneComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || IsRemoving(ent.Owner) || Paused(ent.Owner) ||
            ent.Comp.Rule is not { } rule || !_signals.TryGetValue(rule, out var state) ||
            state.Phase != MalfAiSignalPhase.Active || !state.Drones.Contains(ent.Owner))
            return;

        args.PushMarkup(Loc.GetString("malf-ai-signal-drone-examine"));
    }

    private void OnSignalDroneShutdown(Entity<MalfAiSignalDroneComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Rule is { } rule && _signals.TryGetValue(rule, out var state))
            state.Drones.Remove(ent.Owner);
    }

    private void OnSignalRoundRestart(RoundRestartCleanupEvent args)
    {
        _signals.Clear();
        SignalDelay = DefaultSignalDelay;
        SignalDuration = DefaultSignalDuration;
    }

    private bool TryResolveSignalSource(MalfAiRuleComponent rule, EntityUid apc, out SignalSource source)
    {
        source = default;
        if (rule.ProtectedUntil.ContainsKey(apc) || IsRemoving(apc) || Paused(apc) ||
            Transform(apc).GridUid is not { } grid || !IsSignalSourceActive(rule.Station, apc, grid))
            return false;

        var area = StockArea(apc) ?? string.Empty;
        var sector = new MalfAiSector(GetNetEntity(apc), area).DisplayName();
        source = new SignalSource(apc, grid, sector);
        return true;
    }

    private bool IsSignalSourceActive(EntityUid station, EntityUid apc, EntityUid expectedGrid)
    {
        if (IsRemoving(station) || IsRemoving(expectedGrid) || IsRemoving(apc) || Paused(apc) ||
            HasComp<EmpDisabledComponent>(apc) ||
            !TryComp<ApcComponent>(apc, out var apcComp) || !apcComp.MainBreakerEnabled || apcComp.Net == null ||
            !TryComp<PowerNetworkBatteryComponent>(apc, out var battery) ||
            !battery.NetworkBattery.Enabled || !battery.NetworkBattery.CanDischarge ||
            !(battery.NetworkBattery.CurrentStorage > 0 || battery.NetworkBattery.CurrentReceiving > 0))
            return false;

        var xform = Transform(apc);
        return xform.Anchored &&
               xform.GridUid == expectedGrid &&
               _stations.GetOwningStation(expectedGrid) == station &&
               _stations.GetOwningStation(apc) == station;
    }

    private bool TryFindSafeSpawnTile(
        EntityUid station,
        EntityUid apc,
        EntityUid grid,
        HashSet<(EntityUid Grid, Vector2i Tile)> usedTiles,
        out EntityCoordinates coords,
        out Vector2i selectedTile)
    {
        coords = default;
        selectedTile = default;

        if (IsRemoving(grid) || _stations.GetOwningStation(grid) != station ||
            !TryComp<MapGridComponent>(grid, out var mapGrid))
            return false;

        var apcXform = Transform(apc);
        if (apcXform.GridUid != grid)
            return false;

        var origin = _maps.LocalToTile(grid, mapGrid, apcXform.Coordinates);

        foreach (var offset in SignalSpawnOffsets)
        {
            var pos = origin + offset;
            if (usedTiles.Contains((grid, pos)) ||
                !_maps.TryGetTileRef(grid, mapGrid, pos, out var tileRef) ||
                tileRef.Tile.IsEmpty ||
                _turf.IsSpace(tileRef) ||
                !_turf.GetContentTileDefinition(tileRef).Sturdy ||
                _turf.IsTileBlocked(grid, pos, CollisionGroup.MobMask, mapGrid))
                continue;

            var candidateCoords = _turf.GetTileCenter(tileRef);
            if (offset != Vector2i.Zero)
            {
                var mapCoords = _borgTransform.ToMapCoordinates(candidateCoords);
                if (!_interaction.InRangeUnobstructed(
                        mapCoords,
                        apc,
                        range: SignalSpawnRadius + 1.5f,
                        collisionMask: SharedInteractionSystem.InRangeUnobstructedMask))
                    continue;
            }

            // Mob collision layers also include unrelated bullet blockers. Check actual occupants.
            if (_lookup.GetEntitiesInRange<MobStateComponent>(candidateCoords, 0.5f).Count != 0)
                continue;

            coords = candidateCoords;
            selectedTile = pos;
            return true;
        }

        return false;
    }

    private void RemoveSignalMarker(MalfAiRuleComponent rule, EntityUid apc)
    {
        if (!TerminatingOrDeleted(apc) &&
            TryComp<MalfAiSignalComponent>(apc, out var marker) &&
            ReferenceEquals(marker.Rule, rule))
            RemComp<MalfAiSignalComponent>(apc);
    }

    private bool IsPlayerOwned(EntityUid uid) =>
        HasComp<ActorComponent>(uid) || _minds.TryGetMind(uid, out _, out _);

    private bool DespawnSignalDrones(MalfAiRuleComponent rule, MalfAiSignalState state)
    {
        if (state.Drones.Count == 0)
            return false;

        var drones = new List<EntityUid>(state.Drones);
        state.Drones.Clear();
        var hadLiving = false;
        foreach (var drone in drones)
        {
            if (TerminatingOrDeleted(drone) ||
                !TryComp<MalfAiSignalDroneComponent>(drone, out var marker) ||
                !ReferenceEquals(marker.Rule, rule))
                continue;

            RemComp<MalfAiSignalDroneComponent>(drone);
            if (IsPlayerOwned(drone))
                continue;

            if (_mobs.IsAlive(drone))
                hadLiving = true;

            if (!EntityManager.ShuttingDown)
                QueueDel(drone);
        }

        return hadLiving;
    }

    private static string FormatSignalSectors(List<SignalSource> sources)
    {
        if (sources.Count == 1)
            return sources[0].Sector;

        var parts = new string[sources.Count];
        for (var i = 0; i < sources.Count; i++)
            parts[i] = sources[i].Sector;

        return string.Join(", ", parts);
    }

    private static Vector2i[] BuildSignalSpawnOffsets(int radius)
    {
        var offsets = new List<Vector2i>((radius * 2 + 1) * (radius * 2 + 1));
        for (var dx = -radius; dx <= radius; dx++)
        {
            for (var dy = -radius; dy <= radius; dy++)
                offsets.Add(new Vector2i(dx, dy));
        }

        offsets.Sort(static (a, b) =>
        {
            var dist = (a.X * a.X + a.Y * a.Y).CompareTo(b.X * b.X + b.Y * b.Y);
            if (dist != 0)
                return dist;

            var x = a.X.CompareTo(b.X);
            return x != 0 ? x : a.Y.CompareTo(b.Y);
        });

        return offsets.ToArray();
    }
}
