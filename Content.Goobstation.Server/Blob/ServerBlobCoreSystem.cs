// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.Blob.Objectives;
using Content.Goobstation.Shared.Blob;
using Content.Goobstation.Shared.Blob.Components;
using Content.Shared.Objectives.Components;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.CPUJob.JobQueues.Queues;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Content.Arcane.Common.Blob; // Arcane

namespace Content.Goobstation.Server.Blob;

public sealed partial class ServerBlobCoreSystem : BlobCoreSystem
{
    [Dependency] private MetaDataSystem _meta = default!;

    // Arcane-Start
    /// <summary>
    /// Notifies listeners after core achievements have been evaluated and before cleanup is queued.
    /// </summary>
    public event Action<Entity<BlobCoreComponent>>? CoreShuttingDown;
    // Arcane-End

    private const double KillCoreJobTime = 0.5;
    private readonly JobQueue _killCoreJobQueue = new(KillCoreJobTime);

    public sealed class KillBlobCore(
        ServerBlobCoreSystem system,
        Entity<BlobCoreComponent> ent, // Arcane-Edit: No station-level cleanup in this job.
        double maxTime,
        CancellationToken cancellation = default)
        : Job<object>(maxTime, cancellation)
    {
        protected override async Task<object?> Process()
        {
            system.DestroyBlobCore(ent); // Arcane-Edit: Capture state is tracked per grid.
            return null;
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _killCoreJobQueue.Process();
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<BlobCoreComponent> ent, ref ComponentShutdown args)
    {
        // Arcane-Start
        var shuttingDown = new BlobCoreShutdownEvent();
        RaiseLocalEvent(ent, ref shuttingDown);
        CoreShuttingDown?.Invoke(ent);
        // Arcane-End
        CreateKillBlobCoreJob(ent);
    }

    #region Objective

    [SubscribeLocalEvent]
    private void OnBlobCaptureInfoAdd(Entity<BlobCaptureConditionComponent> ent, ref ObjectiveAssignedEvent args)
    {
        if (!TryComp<BlobObserverComponent>(args.Mind.OwnedEntity, out var observer))
        {
            args.Cancelled = true;
            return;
        }

        // Arcane-Edit-Start: Preserve the objective if the core is on a non-capturable grid.
        var query = new BlobCaptureProgressQueryEvent(observer.Core);
        RaiseLocalEvent(ref query);
        ent.Comp.Target = query.Target;
        // Arcane-Edit-End
    }

    [SubscribeLocalEvent]
    private void OnBlobCaptureInfo(Entity<BlobCaptureConditionComponent> ent, ref ObjectiveAfterAssignEvent args)
    {
        UpdateCaptureDescription(ent); // Arcane-Edit
    }

    [SubscribeLocalEvent]
    private void OnBlobCaptureProgress(Entity<BlobCaptureConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        // Arcane-Edit-Start: Report the same shared grid progress used by the game rule.
        args.Progress = 0f;
        if (!TryComp<BlobObserverComponent>(args.Mind.OwnedEntity, out var observer))
            return;

        var query = new BlobCaptureProgressQueryEvent(observer.Core);
        RaiseLocalEvent(ref query);
        args.Progress = query.Progress;
        if (query.Target != ent.Comp.Target)
        {
            ent.Comp.Target = query.Target;
            UpdateCaptureDescription(ent);
        }
        // Arcane-Edit-End
    }
    // Arcane-Start
    private void UpdateCaptureDescription(Entity<BlobCaptureConditionComponent> ent)
        => _meta.SetEntityDescription(ent, ent.Comp.Target > 0
            ? Loc.GetString("objective-condition-blob-capture-description", ("count", ent.Comp.Target))
            : Loc.GetString("objective-condition-blob-capture-pending"));
    // Arcane-End
    #endregion

    private void CreateKillBlobCoreJob(Entity<BlobCoreComponent> core)
    {
        QueueDel(core.Comp.Observer);

        var job = new KillBlobCore(this, core, KillCoreJobTime); // Arcane-Edit
        _killCoreJobQueue.EnqueueJob(job);
    }

    private void DestroyBlobCore(Entity<BlobCoreComponent> core) // Arcane-Edit: Capture state is handled on core shutdown.
    {
        foreach (var tile in core.Comp.BlobTiles.AsParallel())
        {
            if (!TileQuery.TryComp(tile, out var tileComp) || tileComp.Core != core.Owner) // Arcane-Edit: Do not clear another core's tile.
                continue;

            tileComp.Core = null;
            tileComp.Color = Color.White;
            Dirty(tile, tileComp);
        }

        // Arcane-Edit: Station alerts and victory state are reconciled by the Arcane capture owner.
    }
}
