using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Goobstation.Shared.Blob.Components;
using Content.Goobstation.Shared.GameTicking.Rules;
using Content.Server.Station.Events;
using Content.Shared.AlertLevel;
using Content.Shared.Audio;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Station.Components;
using Content.Trauma.Shared.Areas;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Arcane.Server.Blob;

public sealed partial class BlobVictoryCaptureSystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private AreaSystem _areas = default!;
    private static readonly ProtoId<AlertLevelPrototype> StationAlertCleared = "Green";
    private static readonly TimeSpan CaptureCheckInterval = TimeSpan.FromSeconds(10);

    private const int CapturePercent = 4;
    private const int MinimumCaptureTiles = 200;
    private const int MaximumCaptureTiles = 1000;

    private readonly Dictionary<EntityUid, GridCapture> _captureGrids = new();
    private readonly List<GridCapture> _sampleGrids = new();
    private readonly Dictionary<EntityUid, BlobStage> _stationStages = new();
    private readonly Dictionary<EntityUid, BlobStage> _highestStages = new();
    private readonly Dictionary<EntityUid, int> _winningTargets = new();
    private TimeSpan _nextCaptureCheck;
    private TimeSpan? _nextVictoryCheck;
    private bool _victoryCommitted;
    private bool _hasRemainingCore;
    private bool _hasLiveCore;
    private readonly OutbreakDefeatState _outbreakDefeat = new();

    private sealed class GridCapture(EntityUid station, EntityUid grid, int detect, int critical, int target, bool fixedThresholds)
    {
        public readonly EntityUid Station = station;
        public readonly EntityUid Grid = grid;
        public readonly int Detect = detect;
        public readonly int Critical = critical;
        public readonly int Target = target;
        public readonly bool FixedThresholds = fixedThresholds;
        public readonly HashSet<Vector2i> Cells = new();
        public readonly HashSet<EntityUid> Cores = new();
        public readonly CaptureWarning Warning = new();
        public BlobStage Stage;
        public TimeSpan? FirstCoreAt;
        public bool ShuttleArrivedAnnounced;
        public bool VictoryAlarmPlayed;
        public bool NeedsReset;
    }

    /// <summary>
    /// Tracks one collective outbreak and the active rule that owns its defeat.
    /// </summary>
    internal sealed class OutbreakDefeatState
    {
        public EntityUid? Rule { get; private set; }
        public bool HasObservedCore { get; private set; }
        private EntityUid? _pendingRule;

        public void BindRule(EntityUid? rule) => Rule = rule;

        public void ObserveCore() => HasObservedCore = true;

        public void MarkDestroyed()
        {
            ObserveCore();
            _pendingRule ??= Rule;
        }

        public EntityUid? Sample(bool hasLiveCore)
        {
            if (hasLiveCore)
            {
                ObserveCore();
                _pendingRule = null;
                return null;
            }

            // Do not lose an active rule before its first carrier transforms.
            if (!HasObservedCore)
                return null;

            var defeated = _pendingRule;
            Reset();
            return defeated;
        }

        public void Reset()
        {
            Rule = null;
            HasObservedCore = false;
            _pendingRule = null;
        }
    }

    /// <summary>
    /// Tracks the final warning and the cohort that earned it without wall-clock timers.
    /// </summary>
    internal sealed class CaptureWarning
    {
        private readonly HashSet<EntityUid> _cores = new();
        public TimeSpan? Deadline { get; private set; }

        public void Start(TimeSpan now, TimeSpan duration, IReadOnlySet<EntityUid> cores)
        {
            Deadline = now + duration;
            _cores.Clear();
            _cores.UnionWith(cores);
        }

        public WarningResult Check(TimeSpan now, IReadOnlySet<EntityUid> liveCores, bool criticalMass)
        {
            if (Deadline is not { } deadline)
                return WarningResult.Cancelled;

            if (!_cores.IsSubsetOf(liveCores))
            {
                if (!_cores.Overlaps(liveCores) || !criticalMass)
                {
                    Reset();
                    return WarningResult.Cancelled;
                }

                _cores.Clear();
                _cores.UnionWith(liveCores);
            }

            return now >= deadline ? WarningResult.Ready : WarningResult.Waiting;
        }

        public void Reset()
        {
            Deadline = null;
            _cores.Clear();
        }
    }

    internal enum WarningResult : byte
    {
        Waiting,
        Cancelled,
        Ready,
    }

    [SubscribeLocalEvent]
    private void OnStationPostInit(ref StationPostInitEvent ev)
    {
        var config = CompOrNull<StationBlobConfigComponent>(ev.Station);
        var fixedThresholds = config?.UseFixedThresholds == true;
        var oldTarget = config?.StageTheEnd ?? StationBlobConfigComponent.DefaultStageEnd;
        var oldCritical = config?.StageCritical ?? StationBlobConfigComponent.DefaultStageCritical;
        var oldTargetForRatio = Math.Max(1, oldTarget);
        var criticalForRatio = Math.Clamp(oldCritical, 0, oldTargetForRatio);

        foreach (var grid in ev.Station.Comp.OwnedGrids)
        {
            if (_captureGrids.ContainsKey(grid) || !TryComp<MapGridComponent>(grid, out var mapGrid))
                continue;

            var count = 0;
            foreach (var tile in _map.GetAllTiles(grid, mapGrid))
            {
                if (!IsEligibleCaptureCell(grid, mapGrid, tile.GridIndices, tile.Tile, fixedThresholds))
                    continue;

                count++;
            }

            if (count == 0)
                continue;

            var target = fixedThresholds
                ? oldTarget
                : Math.Clamp((int) (((long) count * CapturePercent + 99) / 100), MinimumCaptureTiles, MaximumCaptureTiles);
            var detect = fixedThresholds
                ? config!.StageBegin
                : (target * 3 + 15) / 16; // /tg/: 75 of 400
            var critical = fixedThresholds
                ? oldCritical
                : Math.Clamp((int) (((long) target * criticalForRatio + oldTargetForRatio - 1) / oldTargetForRatio), detect + 1, target - 1);

            if (target <= 0 || detect <= 0 || critical < detect || target < critical)
                continue;

            _captureGrids.Add(grid, new GridCapture(ev.Station, grid, detect, critical, target, fixedThresholds));
        }
    }

    [SubscribeLocalEvent]
    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _captureGrids.Clear();
        _sampleGrids.Clear();
        _stationStages.Clear();
        _highestStages.Clear();
        _winningTargets.Clear();
        _nextCaptureCheck = TimeSpan.Zero;
        _nextVictoryCheck = null;
        _victoryCommitted = false;
        _hasRemainingCore = false;
        _hasLiveCore = false;
        _outbreakDefeat.Reset();
    }

    [SubscribeLocalEvent]
    private void OnRuleStarted(ref GameRuleStartedEvent args)
    {
        if (!_victoryCommitted && HasComp<BlobRuleComponent>(args.Rule.Owner) &&
            (_outbreakDefeat.Rule is not { } current || !IsActiveOutbreakRule(current)))
            _outbreakDefeat.BindRule(args.Rule.Owner);
    }

    private bool IsActiveOutbreakRule(EntityUid rule)
        => !TerminatingOrDeleted(rule) && !EntityManager.IsQueuedForDeletion(rule) &&
           HasComp<BlobRuleComponent>(rule) && HasComp<GameRuleComponent>(rule) &&
           HasComp<ActiveGameRuleComponent>(rule);

    private void EnsureOutbreakRule()
    {
        if (_outbreakDefeat.Rule is { } current && IsActiveOutbreakRule(current))
            return;

        // Only choose a fallback if the original coordinator no longer exists.
        EntityUid? selected = null;
        var latest = TimeSpan.MinValue;
        var rules = QueryActiveRules();
        while (rules.MoveNext(out var uid, out _, out _, out var rule))
        {
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (selected == null || rule.ActivatedAt > latest ||
                rule.ActivatedAt == latest && uid.Id < selected.Value.Id)
            {
                selected = uid;
                latest = rule.ActivatedAt;
            }
        }

        _outbreakDefeat.BindRule(selected);
    }

    private void OnCoreInitialized(Entity<BlobCoreComponent> core)
    {
        if (_victoryCommitted || _ticker.RunLevel != GameRunLevel.InRound)
            return;

        EnsureOutbreakRule();
        if (_outbreakDefeat.Rule == null && _station.GetOwningStation(core.Owner) != null)
            _blobRules.EnsureCaptureRule();

        _outbreakDefeat.ObserveCore();

        if (TryGetCaptureGrid(core.Owner, out var state))
            state.FirstCoreAt ??= _timing.CurTime;
    }

    private bool IsStationArea(EntityUid grid, EntityCoordinates coordinates)
        => _areas.GetArea(grid, coordinates) is { } area && HasComp<StationAreaComponent>(area);

    private bool IsEligibleCaptureCell(EntityUid grid, MapGridComponent mapGrid, Vector2i indices, Tile tile, bool fixedThresholds)
        => !tile.IsEmpty && (fixedThresholds || IsStationArea(grid, _map.GridTileToLocal(grid, mapGrid, indices)));

    private bool IsEligibleStationCell(EntityUid grid, EntityCoordinates coordinates)
    {
        if (!_captureGrids.TryGetValue(grid, out var state) || !IsActiveGrid(state) ||
            !TryComp<MapGridComponent>(grid, out var mapGrid))
            return false;

        var indices = _map.TileIndicesFor((grid, mapGrid), coordinates);
        return _map.TryGetTile(mapGrid, indices, out var tile) &&
               IsEligibleCaptureCell(grid, mapGrid, indices, tile, fixedThresholds: false);
    }

    private bool IsActiveGrid(GridCapture state) => IsActiveGrid(state, out _);

    private bool IsActiveGrid(GridCapture state, out bool removed)
    {
        if (TerminatingOrDeleted(state.Grid) || EntityManager.IsQueuedForDeletion(state.Grid) ||
            TerminatingOrDeleted(state.Station) || EntityManager.IsQueuedForDeletion(state.Station) ||
            !HasComp<MapGridComponent>(state.Grid) || !TryComp<StationDataComponent>(state.Station, out var data))
        {
            removed = true;
            return false;
        }

        removed = false;
        return TryComp<StationMemberComponent>(state.Grid, out var member) &&
               member.Station == state.Station && data.OwnedGrids.Contains(state.Grid);
    }

    private bool TryGetCaptureGrid(EntityUid? core, [NotNullWhen(true)] out GridCapture? state)
    {
        state = null;
        return core is { } uid && TryComp<BlobCoreComponent>(uid, out _) &&
               !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
               TryComp(uid, out TransformComponent? xform) && xform.GridUid is { } grid &&
               _captureGrids.TryGetValue(grid, out state) && IsActiveGrid(state);
    }

    /// <summary>
    /// Gets the fixed, round-start capture target for this core's station grid.
    /// </summary>
    internal bool TryGetCaptureTarget(EntityUid? core, out EntityUid grid, out int target)
    {
        if (TryGetCaptureGrid(core, out var state))
        {
            grid = state.Grid;
            target = state.Target;
            return true;
        }

        grid = EntityUid.Invalid;
        target = 0;
        return false;
    }

    private void AddCoreCells(GridCapture state, EntityUid core, BlobCoreComponent component)
    {
        if (!TryComp<MapGridComponent>(state.Grid, out var grid))
            return;

        state.Cores.Add(core);
        foreach (var tile in component.BlobTiles)
        {
            if (TerminatingOrDeleted(tile) || EntityManager.IsQueuedForDeletion(tile) ||
                !TryComp<BlobTileComponent>(tile, out var blobTile) || blobTile.Core != core ||
                !TryComp(tile, out TransformComponent? xform) || !xform.Anchored || xform.GridUid != state.Grid)
                continue;

            var indices = _map.TileIndicesFor((state.Grid, grid), xform.Coordinates);
            if (!_map.TryGetTile(grid, indices, out var occupied) || !IsEligibleCaptureCell(state.Grid, grid, indices, occupied, state.FixedThresholds))
                continue;

            state.Cells.Add(indices);
        }
    }

    /// <summary>
    /// Samples all live cores once for the scheduled rule check.
    /// </summary>
    internal void RefreshCaptureCounts()
    {
        _hasRemainingCore = false;
        _hasLiveCore = false;
        foreach (var state in _captureGrids.Values)
        {
            state.Cells.Clear();
            state.Cores.Clear();
        }

        var blobCoreQuery = EntityQueryEnumerator<BlobCoreComponent, MetaDataComponent, TransformComponent>();
        while (blobCoreQuery.MoveNext(out var ent, out var core, out var md, out var xform))
        {
            if (TerminatingOrDeleted(ent, md))
                continue;

            // The aggregate stage is historical until the last core has actually shut down,
            // including cores already queued for deletion or outside eligible station territory.
            _hasRemainingCore = true;
            if (EntityManager.IsQueuedForDeletion(ent) || !CheckBlobInStation(ent, xform, out _))
                continue;

            // Offgrid cores still belong to the outbreak even without a capture target.
            _hasLiveCore = true;
            if (xform.GridUid is { } grid && _captureGrids.TryGetValue(grid, out var state) && IsActiveGrid(state))
                AddCoreCells(state, ent, core);
        }

    }

    /// <summary>
    /// Returns the last shared capture sample without walking entities again.
    /// </summary>
    internal int GetCapturedTileCount(EntityUid grid)
        => _captureGrids.TryGetValue(grid, out var state) ? state.Cells.Count : 0;

    /// <summary>
    /// Reports shared capture progress without awarding a win before the warning has finished.
    /// </summary>
    internal float GetCaptureProgress(EntityUid? core, out int target)
    {
        target = 0;
        if (core is not { } uid)
            return 0f;

        if (_winningTargets.TryGetValue(uid, out target))
            return 1f;

        if (!TryGetCaptureGrid(uid, out var state))
            return 0f;

        target = state.Target;
        // SharedObjectivesSystem considers 0.999 complete.
        return Math.Min((float) state.Cells.Count / target, MathF.BitDecrement(0.999f));
    }

    /// <summary>
    /// Cancels an abandoned grid's warning and defers the stage reset until after shutdown events.
    /// </summary>
    private void OnCoreShuttingDown(Entity<BlobCoreComponent> core)
    {
        _nextCaptureCheck = TimeSpan.Zero;
        if (_victoryCommitted || _ticker.RunLevel != GameRunLevel.InRound ||
            !TryComp(core.Owner, out TransformComponent? xform) || xform.GridUid is not { } grid ||
            !_captureGrids.TryGetValue(grid, out var state) || state.Stage == BlobStage.TheEnd)
            return;

        var cores = EntityQueryEnumerator<BlobCoreComponent, TransformComponent>();
        while (cores.MoveNext(out var uid, out _, out var other))
        {
            if (uid != core.Owner && other.GridUid == grid && !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid))
                return;
        }

        // The last-core achievement still needs to see the critical stage during shutdown.
        state.NeedsReset = true;
        state.FirstCoreAt = null;
        state.Warning.Reset();
    }

    private void ResetCapture(GridCapture state)
    {
        state.Stage = BlobStage.Default;
        state.NeedsReset = false;
        state.FirstCoreAt = null;
        state.Warning.Reset();
        state.ShuttleArrivedAnnounced = false;
    }

    /// <summary>
    /// Preserves the highest outbreak stage until every core has shut down, for last-core achievements.
    /// </summary>
    internal static BlobStage GetContinuousStage(BlobStage previous, BlobStage current, bool hasCore)
        => hasCore && previous > current ? previous : current;

    private void UpdateRuleStages(BlobRuleComponent audio)
    {
        _highestStages.Clear();
        foreach (var station in _stationStages.Keys)
            _highestStages.TryAdd(station, BlobStage.Default);

        var stage = BlobStage.Default;
        foreach (var state in _captureGrids.Values)
        {
            var current = _highestStages.GetValueOrDefault(state.Station);
            _highestStages[state.Station] = state.Stage > current ? state.Stage : current;
            if (state.Stage > stage)
                stage = state.Stage;
        }

        var rules = QueryActiveRules();
        var cleared = false;
        while (rules.MoveNext(out _, out var rule, out _, out _))
        {
            cleared |= !_hasRemainingCore && rule.Stage is not (BlobStage.Default or BlobStage.TheEnd);
            rule.Stage = GetContinuousStage(rule.Stage, stage, _hasRemainingCore);
        }

        if (cleared)
            _roundEnd.CancelRoundEndCountdown(forceRecall: false);

        foreach (var (station, highest) in _highestStages)
        {
            if (TerminatingOrDeleted(station) || EntityManager.IsQueuedForDeletion(station) ||
                !HasComp<StationDataComponent>(station))
            {
                _stationStages.Remove(station);
                continue;
            }

            if (_stationStages.GetValueOrDefault(station) == highest)
                continue;

            if (highest == BlobStage.Default)
                _stationStages.Remove(station);
            else
                _stationStages[station] = highest;
            _sound.StopStationEventMusic(station, StationEventMusicType.Blob);
            switch (highest)
            {
                case BlobStage.Default:
                    _alertLevel.SetLevel(station, StationAlertCleared, force: true);
                    break;
                case BlobStage.Begin:
                    _alertLevel.SetLevel(station, StationAlertDetected, force: true);
                    if (audio.DetectedAudio is { } detected)
                        _sound.DispatchStationEventMusic(station, detected, StationEventMusicType.Blob, detected.Params);
                    break;
                case BlobStage.Critical:
                    _alertLevel.SetLevel(station, StationAlertCritical, true, true, true, true);
                    if (audio.CriticalAudio is { } critical)
                        _sound.DispatchStationEventMusic(station, critical, StationEventMusicType.Blob, critical.Params);
                    break;
            }
        }
    }

    private void CommitVictory(GridCapture state, BlobRuleComponent component)
    {
        // Commit before any presentation or gameplay side effects can re-enter the rule.
        _victoryCommitted = true;
        try
        {
            var winners = new HashSet<EntityUid>(state.Cores);
            foreach (var core in winners)
                _winningTargets.TryAdd(core, state.Target);

            var representative = state.FixedThresholds ? null : FindWinningCore(state.Grid, winners);
            try
            {
                UpdateRuleStages(component);
                if (representative is { } core && TryComp<BlobTileComponent>(core.Owner, out var tile))
                    MarkCapturedGrid(state.Grid, tile.Color);
            }
            finally
            {
                if (representative is { } core)
                    ConvertStationOccupants(state.Grid, core);
            }
        }
        finally
        {
            _roundEnd.EndRound();
        }
    }

    [SubscribeLocalEvent]
    private void OnRuleEnded(ref GameRuleEndedEvent args)
    {
        if (!TryComp<BlobRuleComponent>(args.Rule, out var rule))
            return;

        var rules = QueryActiveRules();
        if (_victoryCommitted || _ticker.RunLevel != GameRunLevel.InRound || rules.MoveNext(out _, out _, out _, out _))
            return;

        _outbreakDefeat.Reset();
        foreach (var state in _captureGrids.Values.ToArray())
            ResetCapture(state);

        UpdateRuleStages(rule);
        _nextCaptureCheck = TimeSpan.Zero;
        _nextVictoryCheck = null;
    }
}
