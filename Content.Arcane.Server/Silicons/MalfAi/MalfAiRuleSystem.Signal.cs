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
using Content.Shared.Station.Components;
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
        public bool MidWarningSent;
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
        if (_signals.ContainsKey(rule))
            return;
        if (rule.Outcome != MalfAiOutcome.Won || rule.Crisis != MalfAiCrisisOutcome.Pending ||
            rule.Route != MalfAiRoute.Extraction ||
            GameTicker.RunLevel != GameRunLevel.InRound ||
            EntityManager.ShuttingDown ||
            !HasLiveStation(rule.Station) || !FinaleControllerLive(rule))
        {
            StopReinforcements(rule, interrupted: true);
            return;
        }

        var cappedLimit = Math.Clamp(limit, 1, MalfAiRuleComponent.RequiredFragments);
        var candidates = new List<SignalSource>();
        var seen = new HashSet<EntityUid>();

        foreach (var uid in sources)
        {
            if (seen.Add(uid) && rule.FinaleLinks.Contains(uid) && IsLiveLink(rule, uid) &&
                TryResolveSignalSource(rule, uid, out var source))
                candidates.Add(source);
        }

        if (candidates.Count == 0)
        {
            StopReinforcements(rule);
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

    private bool IsActiveReinforcement(MalfAiRuleComponent rule) =>
        rule.Outcome == MalfAiOutcome.Won && rule.Crisis == MalfAiCrisisOutcome.Pending &&
        FinaleControllerLive(rule) && _signals.TryGetValue(rule, out var state) &&
        state.Phase != MalfAiSignalPhase.Completed && !SignalSourcesCleared(rule);

    internal void FillSignalState(MalfAiRuleComponent rule, MalfAiState state)
    {
        state.CrisisActive = IsActiveReinforcement(rule);
        if (!state.CrisisActive || !_signals.TryGetValue(rule, out var signal))
            return;
        state.SignalSeconds = SecondsLeft(signal.ArrivalTime);
        foreach (var source in signal.Sources)
        {
            if (IsSignalSourceIntact(rule, source))
                state.SignalSources++;
        }
    }

    private void TickSignal(MalfAiRuleComponent rule)
    {
        if (!_signals.TryGetValue(rule, out var state) || state.Phase == MalfAiSignalPhase.Completed)
            return;

        if (!FinaleControllerLive(rule) || !HasLiveStation(state.Station))
        {
            StopReinforcements(rule, interrupted: InstalledCoreOperational(rule));
            return;
        }

        PruneSignalDrones(rule, state);
        TickSignalCountdown(rule, state);
        rule.Window?.MarkDirty();
    }

    // Ending the return signal does not erase the consequences of an already won objective.
    // Retain the NPC ownership set until round cleanup; no existing squad vanishes on a repair.
    private void StopReinforcements(MalfAiRuleComponent rule, bool interrupted = false)
    {
        if (rule.Outcome != MalfAiOutcome.Won || rule.Crisis != MalfAiCrisisOutcome.Pending)
            return;
        rule.Crisis = GradeStoppedReinforcement(rule, interrupted);
        rule.NextIncidentTick = null;
        if (_signals.TryGetValue(rule, out var state))
        {
            state.Phase = MalfAiSignalPhase.Completed;
            foreach (var source in state.Sources)
                RemoveSignalMarker(rule, source.Apc);
            state.Sources.Clear();
        }
        ClearBlackout(rule);
        ClearMajorDefense(rule);
        EndBorg(rule, notify: false);
        EndMajorBorgHack(rule);
        rule.Window?.MarkDirty();
        if (GameTicker.RunLevel == GameRunLevel.InRound && !EntityManager.ShuttingDown && HasLiveStation(rule.Station))
            _chat.DispatchCompactStationAnnouncement(rule.Station, Loc.GetString("malf-ai-signal-stopped"), playDefaultSound: false);
    }

    private MalfAiCrisisOutcome GradeStoppedReinforcement(MalfAiRuleComponent rule, bool interrupted)
    {
        if (!HasLiveStation(rule.Station))
            return MalfAiCrisisOutcome.Interrupted;
        if (!interrupted)
            return MalfAiCrisisOutcome.Contained;

        // The last physical repair can precede a controller detach/role removal or CVar change
        // in the same tick. Inspect the still-committed markers before administrative cleanup
        // clears them: interruption must not erase already achieved crew containment.
        if (_signals.TryGetValue(rule, out var state) && state.Station == rule.Station &&
            SignalSourcesCleared(rule))
            return MalfAiCrisisOutcome.Contained;
        return MalfAiCrisisOutcome.Interrupted;
    }

    internal void ClearSignal(MalfAiRuleComponent rule)
    {
        if (!_signals.Remove(rule, out var state))
            return;
        foreach (var source in state.Sources)
            RemoveSignalMarker(rule, source.Apc);
        state.Sources.Clear();
        DespawnSignalDrones(rule, state);
    }

    private bool SignalSourcesCleared(MalfAiRuleComponent rule)
    {
        if (!_signals.TryGetValue(rule, out var state) || state.Station != rule.Station)
            return true;
        foreach (var source in state.Sources)
        {
            if (IsSignalSourceIntact(rule, source))
                return false;
        }
        return true;
    }

    private bool IsSignalSourceIntact(MalfAiRuleComponent rule, SignalSource source) =>
        rule.FinaleLinks.Contains(source.Apc) && IsLiveLink(rule, source.Apc) &&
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
                StopReinforcements(rule);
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
        // Re-evaluate the live crew, but never multiply a missed wave or create an unbounded horde.
        var tier = IncidentLimit(LiveAssignedCrew(rule));
        var limit = Math.Clamp(tier switch
        {
            1 => rule.SignalDroneCapSmall,
            2 => rule.SignalDroneCapMedium,
            _ => rule.SignalDroneCapLarge,
        }, 1, 24);
        var perSource = tier == 1 ? 2 : 3;
        var living = new Dictionary<EntityUid, int>();
        var total = 0;
        foreach (var drone in state.Drones)
        {
            if (IsRemoving(drone) || !_mobs.IsAlive(drone) || !TryComp<MalfAiSignalDroneComponent>(drone, out var marker))
                continue;
            living[marker.Source] = living.GetValueOrDefault(marker.Source) + 1;
            total++;
        }
        var usedTiles = new HashSet<(EntityUid Grid, Vector2i Tile)>();
        var spawnedSectors = new List<string>(state.Sources.Count);
        var failedSectors = new List<string>(state.Sources.Count);
        var spawned = 0;
        // Every beacon gets a first chance before adding escorts. No spawn is guaranteed.
        for (var wave = 0; wave < perSource && total < limit; wave++)
        {
            foreach (var source in state.Sources)
            {
                if (total >= limit)
                    break;
                if (!IsSignalSourceIntact(rule, source) || living.GetValueOrDefault(source.Apc) >= perSource)
                    continue;
                if (!TryFindSafeSpawnTile(state.Station, source.Apc, source.Grid, usedTiles, out var coords, out var tile))
                {
                    if (!failedSectors.Contains(source.Sector))
                        failedSectors.Add(source.Sector);
                    continue;
                }

                usedTiles.Add((source.Grid, tile));
                var drone = Spawn(living.GetValueOrDefault(source.Apc) == 0 ? SignalDroneProto : SignalEscortProto, coords);
                if (TryComp<HTNComponent>(drone, out var htn))
                    htn.Blackboard.SetValue(NPCBlackboard.NavSmash, false);

                var marker = EnsureComp<MalfAiSignalDroneComponent>(drone);
                marker.Rule = rule;
                marker.Source = source.Apc;
                // Living NPCs persist. This timestamp only prevents dead NPC debris accumulating forever.
                marker.ExpiresAt = Timing.CurTime + SignalDuration;
                marker.Sector = source.Sector;
                state.Drones.Add(drone);
                ProtectSignalAlly(rule, drone, marker);
                living[source.Apc] = living.GetValueOrDefault(source.Apc) + 1;
                total++;
                spawned++;
                if (!spawnedSectors.Contains(source.Sector))
                    spawnedSectors.Add(source.Sector);
                _sparks.DoSparks(drone, maxSparks: 2);
            }
        }

        if (spawned > 0)
        {
            rule.SignalWaves++;
            _chat.DispatchStationAnnouncement(state.Station,
                Loc.GetString("malf-ai-signal-arrived", ("count", spawned), ("sectors", string.Join(", ", spawnedSectors))));
        }
        else if (failedSectors.Count > 0)
        {
            _chat.DispatchCompactStationAnnouncement(state.Station,
                Loc.GetString("malf-ai-signal-blocked", ("sectors", string.Join(", ", failedSectors))), playDefaultSound: false);
        }

        // The next announced wave is anchored to now; no catch-up on lag or blocked spawn tiles.
        var delay = rule.SignalWaveInterval > TimeSpan.Zero ? rule.SignalWaveInterval : TimeSpan.FromSeconds(1);
        state.ArrivalTime = Timing.CurTime + delay;
        state.MidWarningTime = Timing.CurTime + TimeSpan.FromTicks(delay.Ticks / 2);
        state.MidWarningSent = false;
        foreach (var source in state.Sources)
        {
            if (TryComp<MalfAiSignalComponent>(source.Apc, out var marker) && marker.Rule == rule)
                marker.ArrivalTime = state.ArrivalTime;
        }
    }

    // Stock hivebots stay hostile to the crew. Only a genuinely active Malf ally
    // is an exception on these particular spawned NPCs, never on unrelated mobs.
    private void ProtectSignalAlly(MalfAiRuleComponent rule, EntityUid drone, MalfAiSignalDroneComponent marker)
    {
        EntityUid? ally = null;
        if (rule.Borg is { Linked: true } link && BorgControllerValid(rule, link) && BorgStillValid(rule, link))
            ally = link.Identity.Body;
        else if (_majorBorgHacks.TryGetValue(rule, out var hack) && hack.Installed && MajorBorgIdentityValid(hack, rule))
            ally = hack.Identity.Body;
        if (ally is not { } target || _factions.IsIgnored(drone, target))
            return;
        _factions.IgnoreEntity(drone, target);
        marker.IgnoredAlly = target;
    }

    private void ReleaseSignalAlly(MalfAiRuleComponent rule, EntityUid ally)
    {
        if (!_signals.TryGetValue(rule, out var state))
            return;
        foreach (var drone in state.Drones)
        {
            if (IsRemoving(drone) || !TryComp<MalfAiSignalDroneComponent>(drone, out var marker) ||
                marker.Rule != rule || marker.IgnoredAlly != ally)
                continue;
            _factions.UnignoreEntity(drone, ally);
            marker.IgnoredAlly = null;
        }
    }

    private void PruneSignalDrones(MalfAiRuleComponent rule, MalfAiSignalState state)
    {
        foreach (var drone in new List<EntityUid>(state.Drones))
        {
            if (IsRemoving(drone) || !TryComp<MalfAiSignalDroneComponent>(drone, out var marker) || marker.Rule != rule)
            {
                state.Drones.Remove(drone);
                continue;
            }
            if (IsPlayerOwned(drone))
            {
                // Never delete an NPC taken over by a player. Keep it in the live population cap.
                continue;
            }
            if (!_mobs.IsAlive(drone) && Timing.CurTime >= marker.ExpiresAt)
            {
                state.Drones.Remove(drone);
                RemComp<MalfAiSignalDroneComponent>(drone);
                QueueDel(drone);
            }
        }
    }

    private bool ActiveSignalSource(EntityUid uid, MalfAiSignalComponent marker) =>
        marker.Rule is { } rule && IsActiveReinforcement(rule) && _signals.TryGetValue(rule, out var state) &&
        state.Station == rule.Station && state.Sources.Exists(source => source.Apc == uid && source.Grid == marker.Grid &&
            IsSignalSourceIntact(rule, source));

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
            !state.Drones.Contains(ent.Owner))
            return;

        args.PushMarkup(Loc.GetString("malf-ai-signal-drone-examine"));
    }

    private void OnSignalDroneShutdown(Entity<MalfAiSignalDroneComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.IgnoredAlly is { } ally && !TerminatingOrDeleted(ent.Owner))
        {
            ent.Comp.IgnoredAlly = null;
            _factions.UnignoreEntity(ent.Owner, ally);
        }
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
               TryComp<StationDataComponent>(station, out var data) && data.OwnedGrids.Contains(expectedGrid) &&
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
            !TryComp<StationDataComponent>(station, out var data) || !data.OwnedGrids.Contains(grid) ||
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

            // The marker shutdown revokes its own ignore before a surviving player body is released.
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
