using Content.Arcane.Shared.Blob;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Arcane.Client.Blob;

public sealed partial class BlobVictoryCaptureOverlay : Overlay
{
    // The existing StrongBlobTile uses this same shield state.
    private static readonly SpriteSpecifier.Rsi BlobShield = new(new ResPath("/Textures/_Goobstation/Blob/Mobs/blob.rsi"), "blob_shield");

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    private readonly IEntityManager _entities;
    private readonly IReadOnlySet<EntityUid> _capturedGrids;
    private readonly SpriteSystem _sprites;
    private readonly TransformSystem _transform;
    private readonly SharedMapSystem _map;
    private readonly EntityLookupSystem _lookup;
    private readonly IGameTiming _timing;

    public BlobVictoryCaptureOverlay(IEntityManager entities, IReadOnlySet<EntityUid> capturedGrids)
    {
        _entities = entities;
        _capturedGrids = capturedGrids;
        _sprites = entities.System<SpriteSystem>();
        _transform = entities.System<TransformSystem>();
        _map = entities.System<SharedMapSystem>();
        _lookup = entities.System<EntityLookupSystem>();
        _timing = IoCManager.Resolve<IGameTiming>();
        ZIndex = (int) DrawDepth.BlobTiles;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.MapId == MapId.Nullspace)
            return;

        var texture = _sprites.GetFrame(BlobShield, _timing.CurTime);
        var handle = args.WorldHandle;
        foreach (var uid in _capturedGrids)
        {
            if (!_entities.TryGetComponent(uid, out MapGridComponent? grid) ||
                !_entities.TryGetComponent(uid, out BlobCapturedGridComponent? capture) || capture.Color.A == 0 ||
                !_entities.TryGetComponent(uid, out TransformComponent? xform) || xform.MapID != args.MapId)
                continue;

            var bounds = _transform.GetInvWorldMatrix(xform).TransformBox(args.WorldBounds);
            var tiles = _map.GetLocalTilesIntersecting(uid, grid, bounds);
            handle.SetTransform(_transform.GetWorldMatrix(xform));
            while (tiles.MoveNext(out var tile))
            {
                if (!tile.Tile.IsEmpty)
                    handle.DrawTextureRect(texture, _lookup.GetLocalBounds(tile, grid.TileSize), capture.Color);
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
    }
}
