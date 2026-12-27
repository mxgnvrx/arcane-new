using Content.Goobstation.Common.Blob;
using Content.Goobstation.Server.Blob;
using Content.Goobstation.Server.Blob.NPC.BlobPod;
using Content.Goobstation.Shared.Blob;
using Content.Goobstation.Shared.Blob.Components;
using Content.Medical.Common.Body;
using Content.Medical.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;

namespace Content.Arcane.Server.Blob;

public sealed partial class BlobVictoryCaptureSystem
{
    [Dependency] private ServerBlobPodSystem _blobPods = default!;
    [Dependency] private BlobFactorySystem _factory = default!;
    [Dependency] private BodyPartSystem _parts = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobStateSystem _mobs = default!;

    /// <summary>
    /// Selects the same representative core for takeover appearance and pod chemistry.
    /// </summary>
    private Entity<BlobCoreComponent>? FindWinningCore(EntityUid grid, IReadOnlySet<EntityUid> winningCores)
    {
        Entity<BlobCoreComponent>? winningCore = null;
        foreach (var uid in winningCores)
        {
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                !TryComp<BlobCoreComponent>(uid, out var comp) || Transform(uid).GridUid != grid)
                continue;

            if (winningCore is not { } selected || uid.Id < selected.Owner.Id)
                winningCore = (uid, comp);
        }
        return winningCore;
    }

    /// <summary>
    /// Converts eligible occupants of the winning grid synchronously after the caller commits victory.
    /// </summary>
    internal void ConvertStationOccupants(EntityUid grid, Entity<BlobCoreComponent> core)
    {
        if (!_captureGrids.TryGetValue(grid, out var state) || state.FixedThresholds || !IsActiveGrid(state) ||
            TerminatingOrDeleted(core) || EntityManager.IsQueuedForDeletion(core) || Transform(core).GridUid != grid)
            return;

        // Snapshot potential targets before any conversion events mutate entity/component membership.
        var occupants = new List<EntityUid>();
        var query = EntityQueryEnumerator<HumanoidProfileComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.GridUid == grid)
                occupants.Add(uid);
        }

        foreach (var target in occupants)
        {
            if (TerminatingOrDeleted(core) || EntityManager.IsQueuedForDeletion(core) || Transform(core).GridUid != grid)
                break;

            if (TerminatingOrDeleted(target) || EntityManager.IsQueuedForDeletion(target) ||
                !TryComp(target, out TransformComponent? xform) || xform.GridUid != grid ||
                !HasComp<HumanoidProfileComponent>(target) || !_mobs.IsAlive(target) ||
                HasComp<BlobCarrierComponent>(target) ||
                HasComp<BlobMobComponent>(target) ||
                HasComp<ZombieBlobComponent>(target) ||
                _factions.IsMember(target, ServerZombieBlobSystem.BlobFaction) ||
                !_inventory.HasSlot(target, ServerBlobPodSystem.HeadSlot) ||
                _parts.FindBodyPart(target, BodyPartType.Head) == null ||
                !IsEligibleStationCell(grid, xform.Coordinates))
                continue;

            _inventory.TryGetSlotEntity(target, ServerBlobPodSystem.HeadSlot, out var helmet);
            if (HasComp<BlobMobComponent>(helmet))
                continue;

            var coords = xform.Coordinates;
            EntityUid? pod = null;
            var converted = false;
            try
            {
                var spawned = SpawnAtPosition(BlobFactoryComponent.DefaultPod, coords);
                pod = spawned;
                if (!TryComp<BlobPodComponent>(spawned, out var spore) ||
                    !_inventory.CanEquipWithoutActor(target, spawned, ServerBlobPodSystem.HeadSlot, out _, assumeEmpty: true) ||
                    TerminatingOrDeleted(target) || EntityManager.IsQueuedForDeletion(target) ||
                    xform.GridUid != grid || xform.Coordinates != coords || !_mobs.IsAlive(target) ||
                    HasComp<ZombieBlobComponent>(target))
                    continue;

                _factory.InitializePod((spawned, spore), core);
                converted = _blobPods.Zombify((spawned, spore), target, broadcastEffects: false);
            }
            catch (Exception e)
            {
                Log.Error($"Blob victory conversion failed for {target}: {e}");
            }
            finally
            {
                // A failed attempt must not leave an independently roaming pod.
                if (!converted && pod is { } failed && !TerminatingOrDeleted(failed))
                    Del(failed);
            }
        }
    }
}
