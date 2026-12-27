// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Blob.Components;
using Content.Shared.Alert;
using Content.Shared.Actions;
using Content.Shared.ActionBlocker;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;

// Arcane-Start
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;
using Content.Shared.Station.Systems;
// Arcane-End

namespace Content.Goobstation.Shared.Blob;

public abstract partial class BlobObserverSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private BlobCoreSystem _core = default!;
    [Dependency] private BlobFactorySystem _factory = default!;
    [Dependency] private BlobNodeSystem _node = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedActionsSystem _action = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] protected SharedTransformSystem Xform = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private SharedViewSubscriberSystem _viewSub = default!;
    [Dependency] private EntityQuery<BlobCoreComponent> _coreQuery = default!;
    [Dependency] private EntityQuery<BlobTileComponent> _tileQuery = default!;
    [Dependency] private StationSystem _station = default!; // Arcane

    private static readonly ProtoId<AlertPrototype> BlobHealth = "BlobHealth";
    private static readonly ProtoId<BlobTilePrototype> CoreTile = "Core";

    private HashSet<Entity<BlobTileComponent>> _tiles = new();

    [SubscribeLocalEvent]
    private void OnGetUsedEntity(Entity<BlobObserverComponent> ent, ref GetUsedEntityEvent args)
    {
        if (ent.Comp.VirtualItem.Valid)
            args.Used = ent.Comp.VirtualItem;
    }

    [SubscribeLocalEvent(before: [typeof(SharedActionsSystem)])]
    private void OnPlayerAttached(Entity<BlobObserverComponent> ent, ref PlayerAttachedEvent args)
    {
        UpdateActions(args.Player, ent);
        if (ent.Comp.Core is { } core)
            _core.UpdateAllAlerts(core);
    }

    [SubscribeLocalEvent(before: [typeof(SharedActionsSystem)])]
    private void OnPlayerDetached(Entity<BlobObserverComponent> ent, ref PlayerDetachedEvent args)
    {
        if (ent.Comp.Core is { } core && !TerminatingOrDeleted(core))
        {
            _viewSub.RemoveViewSubscriber(core, args.Player);
        }
    }

    [SubscribeLocalEvent]
    private void OnBlobSwapChem(Entity<BlobCoreComponent> ent, ref BlobSwapChemActionEvent args)
    {
        var user = args.Performer;
        if (!TryComp<BlobObserverComponent>(user, out var comp))
            return;

        _ui.TryToggleUi(user, BlobChemSwapUiKey.Key, user);
        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnChemSelected(Entity<BlobObserverComponent> ent, ref BlobSetChemMessage args)
    {
        if (ent.Comp.Core is not { } core ||
            !_coreQuery.TryComp(core, out var coreComp) ||
            coreComp.CurrentChem == args.Chem ||
            !ProtoMan.HasIndex(args.Chem) || // Arcane: Reject a missing chemistry before charging for it
            !_core.TryUseAbility((core, coreComp), coreComp.SwapChemCost))
            return;

        _core.ChangeChem((core, coreComp), args.Chem);
    }

    // Arcane-Start
    /// <summary>
    /// Finds an owned, distinct node on the same actual station grid as the current core.
    /// </summary>
    private bool TryGetOwnedNode(Entity<BlobCoreComponent> core, EntityCoordinates coordinates,
        out Entity<BlobNodeComponent> node, out TileRef coreTile, out TileRef nodeTile)
    {
        node = default;
        coreTile = default;
        nodeTile = default;
        if (_core.GetTargetTile(coordinates, core.Owner) is not { } tile || tile.Owner == core.Owner
            || tile.Comp.Tile != BlobNodeSystem.NodeTile || _coreQuery.HasComp(tile)
            || !TryComp<BlobNodeComponent>(tile, out var nodeComp) || !HasComp<BlobNodeComponent>(core)
            || !_core.TryGetAnchorTile(core, out coreTile) || !_core.TryGetAnchorTile(tile, out nodeTile)
            || coreTile.GridUid != nodeTile.GridUid || coreTile.GridIndices == nodeTile.GridIndices
            || _station.GetOwningStation(core.Owner) is not { } station || TerminatingOrDeleted(station)
            || EntityManager.IsQueuedForDeletion(station) || !TryComp<StationDataComponent>(station, out var stationData)
            || !stationData.OwnedGrids.Contains(coreTile.GridUid) || HasComp<FTLComponent>(coreTile.GridUid)
            || Transform(core.Owner).MapUid is not { } map || TerminatingOrDeleted(map) || EntityManager.IsQueuedForDeletion(map)
            || HasComp<FTLMapComponent>(map))
            return false;

        node = (tile.Owner, nodeComp);
        return true;
    }

    private bool MoveAnchored(EntityUid entity, TileRef destination)
    {
        if (TerminatingOrDeleted(entity) || EntityManager.IsQueuedForDeletion(entity))
            return false;

        return Xform.AnchorEntity((entity, Transform(entity), MetaData(entity)), destination)
            && _core.TryGetAnchorTile(entity, out var actual)
            && actual.GridUid == destination.GridUid && actual.GridIndices == destination.GridIndices;
    }
    // Arcane-End

    [SubscribeLocalEvent]
    private void OnSplitCore(Entity<BlobCoreComponent> ent, ref BlobSplitCoreActionEvent args)
    {
        if (args.Handled || !_core.IsCoreObserver(ent, args.Performer)) // Arcane-Edit: Handled > handled or wrong observer.
            return;

        var user = args.Performer;
        if (!ent.Comp.CanSplit)
        {
            _popup.PopupEntity(Loc.GetString("blob-cant-split"), user, user, PopupType.Large);
            return;
        }

        if (!TryGetOwnedNode(ent, args.Target, out var tile, out _, out _)) // Arcane-Edit: Any node except core > owned anchored node on current station.
        {
            _popup.PopupEntity(Loc.GetString("blob-target-node-blob-invalid"), user, user, PopupType.Large);
            args.Handled = true;
            return;
        }

        if (!_core.TryUseAbility(ent.AsNullable(), ent.Comp.SplitCoreCost))
        {
            args.Handled = true;
            return;
        }

        var nodePosition = Transform(tile).Coordinates; // Arcane: Use the node's actual anchored position.
        QueueDel(tile);
        var coreTile = ProtoMan.Index(CoreTile);
        var newCore = PredictedSpawnAtPosition(coreTile.Entity, nodePosition); // Arcane-Edit: Click position > anchored node position.

        ent.Comp.CanSplit = false;
        DirtyField(ent, ent.Comp, nameof(BlobCoreComponent.CanSplit));
        _action.RemoveAction(args.Action.AsNullable());

        if (_coreQuery.TryComp(newCore, out var newComp))
        {
            newComp.CanSplit = false;
            newComp.BlobTiles.Add(newCore);
            DirtyField(newCore, newComp, nameof(BlobCoreComponent.CanSplit));
        }

        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnSwapCore(Entity<BlobCoreComponent> core, ref BlobSwapCoreActionEvent args)
    {
        if (args.Handled || !_core.IsCoreObserver(core, args.Performer)) // Arcane-Edit: Handled > handled or wrong observer.
            return;

        var user = args.Performer;
        if (!TryGetOwnedNode(core, args.Target, out var node, out var coreTile, out var nodeTile) || !TryComp<BlobNodeComponent>(core, out var coreNode)) // Arcane-Edit: Any node component > owned live node and existing core node.
        {
            _popup.PopupEntity(Loc.GetString("blob-target-node-blob-invalid"), user, user, PopupType.Large);
            args.Handled = true;
            return;
        }

        var cost = core.Comp.SwapCoreCost; // Arcane: Retain the exact charge for rollback.
        if (!_core.TryUseAbility(core.AsNullable(), cost)) // Arcane-Edit: configured cost > captured cost
        {
            args.Handled = true;
            return;
        }

        // Swap positions of blob's core and node.
        // Arcane-Edit-Start: Restore both exact anchors if either move fails, and only refund a fully restored swap.
        if (!MoveAnchored(core.Owner, nodeTile) || !MoveAnchored(node.Owner, coreTile))
        {
            var restoredCore = MoveAnchored(core.Owner, coreTile);
            var restoredNode = MoveAnchored(node.Owner, nodeTile);
            if (restoredCore && restoredNode)
                _core.ChangeBlobPoint(core, cost);
            else
                Log.Error($"Failed to restore blob core {core.Owner} and node {node.Owner} after relocation.");

            _popup.PopupEntity(Loc.GetString("blob-target-node-blob-invalid"), user, user, PopupType.Large);
            args.Handled = true;
            return;
        }
        // Arcane-Edit-End

        // And then swap their linked special tiles
        _node.SwapSpecials(node, (core.Owner, coreNode)); // Arcane-Edit: EnsureComp > existing core node.

        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnCreateBlobbernaut(Entity<BlobCoreComponent> core, ref BlobCreateBlobbernautActionEvent args)
    {
        if (args.Handled || !_core.IsCoreObserver(core, args.Performer)) // Arcane-Edit: Handled > handled or wrong observer.
            return;

        var user = args.Performer;
        if (_core.GetTargetTile(args.Target, core.Owner) is not { } tile || !TryComp<BlobFactoryComponent>(tile, out var factory)) // Arcane-Edit: Any factory > owned live factory.
        {
            _popup.PopupEntity(Loc.GetString("blob-target-factory-blob-invalid"), user, user, PopupType.LargeCaution);
            return;
        }

        if (factory.HasBlobbernaut)
        {
            _popup.PopupEntity(Loc.GetString("blob-target-already-produce-blobbernaut"), user, user, PopupType.LargeCaution);
            return;
        }

        if (!_core.TryUseAbility(core.AsNullable(), core.Comp.BlobbernautCost, args.Target.AlignWithClosestGridTile()))
            return;

        // TODO: only consume points if it succeeds...
        if (!_factory.ProduceBlobbernaut((tile, factory)))
            return;

        _popup.PopupEntity(Loc.GetString("blob-spent-resource", ("point", core.Comp.BlobbernautCost)),
            tile,
            user,
            PopupType.LargeCaution);

        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnBlobToCore(Entity<BlobCoreComponent> ent, ref BlobToCoreActionEvent args)
    {
        if (args.Handled)
            return;

        Xform.SetCoordinates(args.Performer, Transform(ent).Coordinates);
        args.Handled = true;
    }

    private void UpdateActions(ICommonSession player, Entity<BlobObserverComponent> ent)
    {
        if (ent.Comp.Core is not { } core || !_coreQuery.TryComp(core, out var coreComp))
        {
            Log.Error($"Tried to update actions for blob observer {ToPrettyString(ent)} with no core!");
            return;
        }

        _action.GrantActions(ent.Owner, coreComp.Actions, core);
        _viewSub.AddViewSubscriber(core, player); // keep the core in pvs, TODO: just a single override for the core should be enough?
    }

    public (EntityUid? nearestEntityUid, float nearestDistance) CalculateNearestBlobTileDistance(MapCoordinates position)
    {
        var nearestDistance = float.MaxValue;
        EntityUid? nearest = null;

        _tiles.Clear();
        _lookup.GetEntitiesInRange(position, 5f, _tiles);
        foreach (var tile in _tiles)
        {
            var tileCords = Xform.GetMapCoordinates(tile.Owner);
            var distance = Vector2.Distance(position.Position, tileCords.Position);

            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            nearest = tile;
        }

        return (nearest, nearestDistance);
    }
}
