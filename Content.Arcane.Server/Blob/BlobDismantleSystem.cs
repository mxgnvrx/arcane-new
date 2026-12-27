using System.Linq;
using Content.Arcane.Shared.Blob;
using Content.Goobstation.Shared.Blob;
using Content.Goobstation.Shared.Blob.Components;
using Content.Shared.Actions.Components;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;

namespace Content.Arcane.Server.Blob;

/// <summary>
/// Owns voluntary blob dismantling and its conservative partial refunds.
/// </summary>
public sealed partial class BlobDismantleSystem : EntitySystem
{
    [Dependency] private BlobCoreSystem _core = default!;
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private Dictionary<ProtoId<BlobTilePrototype>, int> _refunds = new();

    public override void Initialize()
    {
        base.Initialize();

        RefreshRefunds(reset: true);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => RefreshRefunds(reset: true));
    }

    [SubscribeLocalEvent]
    private void OnDismantle(Entity<BlobCoreComponent> core, ref BlobDismantleTileActionEvent args)
    {
        var user = args.Performer;
        if (args.Handled || !_core.IsCoreObserver(core, user))
            return;

        if (_core.GetTargetTile(args.Target, core.Owner) is not { } tile || tile.Owner == core.Owner
            || HasComp<BlobCoreComponent>(tile) || !core.Comp.BlobTiles.Contains(tile)
            || !_core.TryGetAnchorTile(tile, out _) || args.Downgrade && tile.Comp.Tile == BlobCoreActionSystem.GrowthTile)
        {
            _popup.PopupEntity(Loc.GetString("blob-remove-tile-invalid"), user, user, PopupType.Large);
            return;
        }

        if (TryComp<BlobNodeComponent>(tile, out var node)
            && (IsLiveEntity(node.BlobFactory) || IsLiveEntity(node.BlobResource)))
        {
            _popup.PopupEntity(Loc.GetString("blob-remove-linked-specials"), user, user, PopupType.Large);
            return;
        }

        if (TryComp<BlobFactoryComponent>(tile, out var factory)
            && (IsLiveMinion(factory.Blobbernaut) || factory.BlobPods.Any(pod => IsLiveMinion(pod))))
        {
            _popup.PopupEntity(Loc.GetString("blob-remove-active-factory"), user, user, PopupType.Large);
            return;
        }

        var coords = Transform(tile).Coordinates;
        if (args.Downgrade)
        {
            args.Handled = _core.TransformBlobTile(tile.AsNullable(), core.AsNullable(), null,
                BlobCoreActionSystem.GrowthTile, coords, doEffects: false) != null;
            return;
        }

        var refund = GetRemovalRefund(tile.Comp.Tile);
        if (refund > 0 && core.Comp.CurrentPoints > int.MaxValue - refund)
            return;

        QueueDel(tile);
        if (refund > 0 && _core.ChangeBlobPoint(core, refund))
            _popup.PopupCoordinates(Loc.GetString("blob-get-resource", ("point", refund)), coords, user, PopupType.Large);

        args.Handled = true;
    }

    private bool IsLiveEntity(EntityUid? uid)
        => uid is { } entity && !TerminatingOrDeleted(entity) && !EntityManager.IsQueuedForDeletion(entity);

    private bool IsLiveMinion(EntityUid? uid)
        => uid is { } entity && IsLiveEntity(entity) && !_mob.IsDead(entity);

    /// <summary>
    /// Returns half the lowest configured cost of this structure, or zero if it can be created for free.
    /// </summary>
    public int GetRemovalRefund(ProtoId<BlobTilePrototype> tile) => _refunds.GetValueOrDefault(tile);

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<BlobTilePrototype>() || args.WasModified<BlobChemPrototype>() || args.WasModified<EntityPrototype>())
            RefreshRefunds(reset: false);
    }

    private void RefreshRefunds(bool reset)
    {
        var tiles = ProtoMan.EnumeratePrototypes<BlobTilePrototype>().ToArray();
        var chems = ProtoMan.EnumeratePrototypes<BlobChemPrototype>().ToArray();
        var floors = new Dictionary<ProtoId<BlobTilePrototype>, int>();

        void IncludeCost(ProtoId<BlobTilePrototype> tile, int cost)
        {
            cost = Math.Max(0, cost);
            floors[tile] = floors.TryGetValue(tile, out var existing) ? Math.Min(existing, cost) : cost;
        }

        // A creation path's produced tile must match the configured type before it can establish a positive floor.
        void IncludeCreation(ProtoId<BlobTilePrototype> tile, int cost)
        {
            if (!ProtoMan.TryIndex(tile, out var prototype) || !ProtoMan.TryIndex(prototype.Entity, out var entity)
                || !entity.TryComp<BlobTileComponent>(out var blob, Factory))
                return;

            IncludeCost(blob.Tile, blob.Tile == tile ? cost : 0);
        }

        int MinimumCost(ProtoId<BlobTilePrototype> tile, bool special)
        {
            if (chems.Length == 0 || !ProtoMan.HasIndex(tile))
                return 0;

            var minimum = int.MaxValue;
            foreach (var chem in chems)
            {
                var cost = special && !chem.ChargeSpecialTileCosts ? 0 : _core.GetTileCost(chem, tile);
                minimum = Math.Min(minimum, cost);
            }
            return minimum;
        }

        // Manual growth and downgrade both create normal tiles, and cores can be created without tile purchases.
        IncludeCreation(BlobCoreActionSystem.GrowthTile, 0);
        foreach (var tile in tiles)
        {
            if (tile.Upgrade is { } upgrade)
                IncludeCreation(upgrade, MinimumCost(upgrade, special: false));

            if (!ProtoMan.TryIndex(tile.Entity, out var entity) || !entity.TryComp<BlobTileComponent>(out var blob, Factory))
                continue;

            IncludeCreation(blob.SpreadTile, 0);
            if (!entity.TryComp<BlobCoreComponent>(out var core, Factory))
                continue;

            IncludeCost(blob.Tile, 0);
            foreach (var actionId in core.ActionPrototypes)
            {
                if (!ProtoMan.TryIndex(actionId, out var action)
                    || !action.TryComp<WorldTargetActionComponent>(out var target, Factory)
                    || target.Event is not BlobTransformTileActionEvent transform)
                    continue;

                IncludeCreation(transform.TileType, transform.TileType == BlobCoreActionSystem.GrowthTile
                    ? 0 : MinimumCost(transform.TileType, special: true));
            }
        }

        // A chemistry may replace the component determining the tile type or its free spread result.
        var blobTileName = Factory.CompName<BlobTileComponent>();
        foreach (var chem in chems)
        {
            if (chem.AddedComponents?.TryGetValue(blobTileName, out var addition) == true
                && addition.Component is BlobTileComponent spread)
            {
                IncludeCost(spread.Tile, 0);
                IncludeCreation(spread.SpreadTile, 0);
            }
        }

        var refunds = new Dictionary<ProtoId<BlobTilePrototype>, int>(tiles.Length);
        foreach (var tile in tiles)
        {
            ProtoId<BlobTilePrototype> id = tile.ID;
            var refund = floors.GetValueOrDefault(id) / 2;
            // Do not increase refunds for structures purchased before a prototype reload.
            refunds[id] = reset ? refund : Math.Min(refund, _refunds.GetValueOrDefault(id));
        }
        _refunds = refunds;
    }
}
