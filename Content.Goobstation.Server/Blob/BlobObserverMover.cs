// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Threading;
using System.Threading.Tasks;
using Content.Goobstation.Shared.Blob;
using Content.Goobstation.Shared.Blob.Components;
using Content.Shared.ActionBlocker;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.Map;
using Robust.Shared.Timing;

using Content.Arcane.Common.Blob; // Arcane

namespace Content.Goobstation.Server.Blob;

public sealed class BlobObserverMover : Job<object>
{
    public BlobObserverMover(EntityManager entityManager, SharedTransformSystem transform, BlobObserverSystem observerSystem, double maxTime, CancellationToken cancellation = default) : base(maxTime, cancellation)
    {
        _observerSystem = observerSystem;
        _transform = transform;
        _entityManager = entityManager;
    }

    public BlobObserverMover(EntityManager entityManager, SharedTransformSystem transform, BlobObserverSystem observerSystem, double maxTime, IStopwatch stopwatch, CancellationToken cancellation = default) : base(maxTime, stopwatch, cancellation)
    {
        _observerSystem = observerSystem;
        _transform = transform;
        _entityManager = entityManager;
    }
    public EntityCoordinates OldPosition; // Arcane
    public EntityCoordinates NewPosition;
    public Entity<BlobObserverComponent> Observer;

    private BlobObserverSystem _observerSystem;
    private SharedTransformSystem _transform;
    //private ActionBlockerSystem _blocker;
    private EntityManager _entityManager;


    protected override async Task<object?> Process()
    {
        try
        {
            // Arcane-Start
            if (!_entityManager.TryGetComponent<BlobObserverComponent>(Observer.Owner, out var currentObserver) ||
                !ReferenceEquals(currentObserver, Observer.Comp) || _entityManager.IsQueuedForDeletion(Observer.Owner))
                return default;
            // Arcane-End

            if (Observer.Comp.Core == null)
            {
                return default;
            }

            // Arcane-Start
            var captureMove = new BlobCapturedMoveQueryEvent(Observer.Owner, Observer.Comp.Core.Value, OldPosition);
            _entityManager.EventBus.RaiseEvent(EventSource.Local, ref captureMove);
            if (captureMove.Handled)
            {
                if (captureMove.Correction is { } correction)
                    _transform.SetCoordinates(Observer, correction);
                return default;
            }
            // Arcane-End

            var newPos = _transform.ToMapCoordinates(NewPosition);

            var (nearestEntityUid, nearestDistance) = _observerSystem.CalculateNearestBlobTileDistance(newPos);

            if (nearestEntityUid == null)
                return default;

            if (nearestDistance > 5f)
            {
                if (_entityManager.Deleted(Observer.Comp.Core.Value) ||
                    !_entityManager.TryGetComponent<TransformComponent>(Observer.Comp.Core.Value, out var xform))
                {
                    _entityManager.QueueDeleteEntity(Observer);
                    return default;
                }

                _transform.SetCoordinates(Observer, xform.Coordinates);
                return default;
            }

            if (nearestDistance > 3f)
            {
                var nearestEntityPos = _transform.GetMapCoordinates(nearestEntityUid.Value);

                var direction = (nearestEntityPos.Position - newPos.Position);
                var newPosition = newPos.Offset(direction * 0.1f);

                _transform.SetMapCoordinates(Observer, newPosition);
                return default;
            }

            return default;
        }
        finally
        {
            Observer.Comp.IsProcessingMoveEvent = false;
        }
    }
}
