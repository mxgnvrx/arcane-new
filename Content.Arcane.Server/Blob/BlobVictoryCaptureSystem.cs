using Content.Arcane.Common.Blob;
using Content.Arcane.Shared.Blob;
using Content.Goobstation.Server.Blob;
using Content.Goobstation.Server.Blob.GameTicking;
using Content.Goobstation.Shared.Blob.Components;
using Content.Goobstation.Shared.GameTicking.Rules;
using Content.Server.Audio;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.RoundEnd;
using Content.Server.Shuttles.Systems;
using Content.Shared.AlertLevel;
using Content.Shared.Audio;
using Content.Shared.Destructible;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Maps;
using Content.Shared.Station.Components;
using Content.Shared.Station.Systems;
using Content.Trauma.Common.GameTicking;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Arcane.Server.Blob;

public sealed partial class BlobVictoryCaptureSystem : EntitySystem
{
    [Dependency] private BlobRuleSystem _blobRules = default!;
    [Dependency] private ServerBlobCoreSystem _blobCores = default!;
    [Dependency] private RoundEndSystem _roundEnd = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private AlertLevelSystem _alertLevel = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IChatManager _chatMan = default!;
    [Dependency] private EmergencyShuttleSystem _emergency = default!;
    [Dependency] private ServerGlobalSoundSystem _sound = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private CommonNewAntagOrEvacSystem _antagEvac = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;

    private static readonly ProtoId<AlertLevelPrototype> StationAlertCritical = "DeltaBlob";
    private static readonly ProtoId<AlertLevelPrototype> StationAlertDetected = "Red";

    public override void Initialize()
    {
        base.Initialize();
        _blobRules.ActiveCaptureTick += OnActiveCaptureTick;
        _blobCores.CoreInitialized += OnCoreInitialized;
        _blobCores.CoreShuttingDown += OnCoreShuttingDown;
    }

    public override void Shutdown()
    {
        _blobRules.ActiveCaptureTick -= OnActiveCaptureTick;
        _blobCores.CoreInitialized -= OnCoreInitialized;
        _blobCores.CoreShuttingDown -= OnCoreShuttingDown;
        base.Shutdown();
    }

    private EntityQueryEnumerator<BlobRuleComponent, ActiveGameRuleComponent, GameRuleComponent> QueryActiveRules()
        => EntityQueryEnumerator<BlobRuleComponent, ActiveGameRuleComponent, GameRuleComponent>();

    [SubscribeLocalEvent]
    private void OnCaptureProgressQuery(ref BlobCaptureProgressQueryEvent args)
        => args.Progress = GetCaptureProgress(args.Core, out args.Target);

    [SubscribeLocalEvent]
    private void OnCapturedMoveQuery(ref BlobCapturedMoveQueryEvent args)
    {
        if (!_victoryCommitted || !_winningTargets.ContainsKey(args.Core) ||
            !TryGetCaptureGrid(args.Core, out var state) || state.Stage != BlobStage.TheEnd ||
            !HasComp<BlobCapturedGridComponent>(state.Grid) ||
            !TryComp<BlobCoreComponent>(args.Core, out var core) || core.Observer != args.Observer ||
            TerminatingOrDeleted(args.Observer) || EntityManager.IsQueuedForDeletion(args.Observer) ||
            !TryComp<BlobObserverComponent>(args.Observer, out var observer) || observer.Core != args.Core ||
            !TryComp(args.Observer, out TransformComponent? xform))
            return;

        var corePosition = Transform(args.Core).Coordinates;
        if (!IsCapturedGridTile(state.Grid, corePosition))
            return;

        args.Handled = true;
        if (IsCapturedGridTile(state.Grid, xform.Coordinates))
            return;

        args.Correction = IsCapturedGridTile(state.Grid, args.PreviousPosition)
            ? args.PreviousPosition
            : corePosition;
    }

    private bool IsCapturedGridTile(EntityUid grid, EntityCoordinates coordinates)
    {
        if (!_transform.IsValid(coordinates) || TerminatingOrDeleted(coordinates.EntityId) ||
            EntityManager.IsQueuedForDeletion(coordinates.EntityId))
            return false;

        if (_transform.GetGrid(coordinates) is { } parentGrid)
            return parentGrid == grid && _map.TryGetTileRef(grid, Comp<MapGridComponent>(grid), coordinates, out var tile) &&
                   !tile.Tile.IsEmpty;

        return _turf.TryGetTileRef(coordinates, out var found) && found.Value.GridUid == grid && !found.Value.Tile.IsEmpty;
    }

    private void MarkCapturedGrid(EntityUid grid, Color color)
    {
        if (TerminatingOrDeleted(grid) || EntityManager.IsQueuedForDeletion(grid) ||
            !HasComp<MapGridComponent>(grid) ||
            !HasComp<StationMemberComponent>(grid) || HasComp<BlobCapturedGridComponent>(grid))
            return;

        var capture = AddComp<BlobCapturedGridComponent>(grid);
        capture.Color = color;
        Dirty(grid, capture);
    }

    private void OnActiveCaptureTick(Entity<BlobRuleComponent> rule)
    {
        var now = _timing.CurTime;
        if (_victoryCommitted || _ticker.RunLevel != GameRunLevel.InRound ||
            now < _nextCaptureCheck && (_nextVictoryCheck is not { } deadline || now < deadline))
            return;

        _nextCaptureCheck = now + CaptureCheckInterval;
        _nextVictoryCheck = null;

        RefreshCaptureCounts();
        if (_hasLiveCore)
            EnsureOutbreakRule();

        var component = _outbreakDefeat.Rule is { } owner && IsActiveOutbreakRule(owner) &&
            TryComp<BlobRuleComponent>(owner, out var coordinator)
            ? coordinator
            : rule.Comp;
        var defeatedRule = _outbreakDefeat.Sample(_hasLiveCore);
        _sampleGrids.Clear();
        _sampleGrids.AddRange(_captureGrids.Values);
        foreach (var state in _sampleGrids)
        {
            if (!IsActiveGrid(state, out var removed))
            {
                ResetCapture(state);
                if (removed)
                    _captureGrids.Remove(state.Grid);

                continue;
            }

            if (state.Stage == BlobStage.TheEnd)
                continue;

            if (state.NeedsReset)
            {
                ResetCapture(state);
            }

            if (state.Cores.Count == 0)
            {
                ResetCapture(state);
                continue;
            }

            state.FirstCoreAt ??= now;
            if (CheckChangeStage(state, component, now))
            {
                CommitVictory(state, component);
                return;
            }

            if (state.Warning.Deadline is { } victory)
            {
                var nextCheck = victory;
                if (!state.VictoryAlarmPlayed)
                {
                    var alarmAt = victory - component.VictoryAlarmTime;
                    if (now >= alarmAt)
                    {
                        state.VictoryAlarmPlayed = true;
                        _sound.PlayGlobalOnStation(state.Grid, _audio.ResolveSound(component.VictoryWarningAudio),
                            new AudioParams { Volume = -5f });
                        _sound.StopStationEventMusic(state.Grid, StationEventMusicType.Blob);
                    }
                    else if (alarmAt < nextCheck)
                        nextCheck = alarmAt;
                }

                if (_nextVictoryCheck is not { } next || nextCheck < next)
                    _nextVictoryCheck = nextCheck;
            }

            if (!state.FixedThresholds && state.Stage == BlobStage.Default && state.FirstCoreAt is { } spawned)
            {
                var detection = spawned + component.DetectionDelay;
                if (detection < _nextCaptureCheck)
                    _nextCaptureCheck = detection;
            }
        }

        UpdateRuleStages(component);
        if (defeatedRule is { } defeated && !_outbreakDefeat.HasObservedCore && IsActiveOutbreakRule(defeated) &&
            !_victoryCommitted && _ticker.RunLevel == GameRunLevel.InRound)
            _antagEvac.SpawnNewAntagIfBelowPercent(defeated, TimeSpan.FromMinutes(5), true);
    }

    private bool CheckBlobInStation(EntityUid blobCore, TransformComponent? xform, out EntityUid stationUid)
    {
        if (_station.GetOwningStation(blobCore, xform) is not { } station)
        {
            _chatMan.SendAdminAlert(blobCore, Loc.GetString("blob-alert-out-off-station"));
            QueueDel(blobCore);
            stationUid = EntityUid.Invalid;
            return false;
        }

        stationUid = station;
        return true;
    }

    private bool CheckChangeStage(GridCapture state, BlobRuleComponent blobRuleComp, TimeSpan now)
    {
        var station = state.Station;
        var stationName = Name(station);
        var blobTilesCount = state.Cells.Count;
        var detected = blobTilesCount >= state.Detect ||
            !state.FixedThresholds && state.FirstCoreAt is { } spawned && now - spawned >= blobRuleComp.DetectionDelay;

        if ((detected || state.Stage != BlobStage.Default) && _roundEnd.ExpectedCountdownEnd != null)
        {
            if (!_emergency.EmergencyShuttleArrived)
            {
                _roundEnd.CancelRoundEndCountdown(forceRecall: true);
                _chat.DispatchStationAnnouncement(station,
                    Loc.GetString("blob-alert-recall-shuttle"),
                    Loc.GetString("Station"),
                    false,
                    null,
                    Color.Red);
            }
            else if (!state.ShuttleArrivedAnnounced)
            {
                state.ShuttleArrivedAnnounced = true;
                _chat.DispatchStationAnnouncement(station,
                    Loc.GetString("blob-alert-shuttle-arrived"),
                    Loc.GetString("Station"),
                    false,
                    null,
                    Color.OrangeRed);
            }
        }

        switch (state.Stage)
        {
            case BlobStage.Default when detected:
                state.Stage = BlobStage.Begin;

                _chat.DispatchGlobalAnnouncement(
                    Loc.GetString("blob-alert-detect"),
                    stationName,
                    true,
                    null,
                    Color.Red);

                return false;

            case BlobStage.Begin when blobTilesCount >= state.Critical:
                state.Stage = BlobStage.Critical;
                _chat.DispatchGlobalAnnouncement(
                    Loc.GetString("blob-alert-critical-cburn"),
                    stationName,
                    true,
                    blobRuleComp.CriticalAudio,
                    Color.Red);

                if (!blobRuleComp.BlobCBurnCalled)
                {
                    _ticker.StartGameRule(blobRuleComp.BlobCBurnEvent);
                    var rules = QueryActiveRules();
                    while (rules.MoveNext(out _, out var active, out _, out _))
                        active.BlobCBurnCalled = true;
                }

                return false;

            case BlobStage.Critical:
                if (state.Warning.Deadline != null)
                {
                    // Ordinary tile loss does not revoke critical mass, but losing the winning cohort can.
                    switch (state.Warning.Check(now, state.Cores, blobTilesCount >= state.Target))
                    {
                        case WarningResult.Waiting:
                            return false;
                        case WarningResult.Cancelled:
                            _chat.DispatchGlobalAnnouncement(
                                Loc.GetString("blob-alert-victory-averted"),
                                stationName,
                                true,
                                null,
                                Color.Red);
                            return false;
                    }
                }
                else
                {
                    if (blobTilesCount < state.Target)
                        return false;

                    if (!state.FixedThresholds)
                    {
                        state.Warning.Start(now, blobRuleComp.VictoryWarning, state.Cores);
                        state.VictoryAlarmPlayed = false;
                        _alertLevel.SetLevel(station, StationAlertCritical, true, true, true, true);
                        _chat.DispatchGlobalAnnouncement(
                            Loc.GetString("blob-alert-victory-warning", ("seconds", (int) Math.Ceiling(blobRuleComp.VictoryWarning.TotalSeconds))),
                            stationName,
                            true,
                            null,
                            Color.Red);
                        return false;
                    }
                }

                state.Stage = BlobStage.TheEnd;
                state.Warning.Reset();
                return true;
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnDestruction(Entity<BlobCoreComponent> ent, ref DestructionEventArgs args)
    {
        // Recheck the collective outbreak after the destroyed core is queued for deletion.
        if (_victoryCommitted || _ticker.RunLevel != GameRunLevel.InRound ||
            TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent))
            return;

        EnsureOutbreakRule();
        if (_outbreakDefeat.Rule == null)
            return;

        _outbreakDefeat.MarkDestroyed();
        _nextCaptureCheck = TimeSpan.Zero;
    }
}
