using Content.Arcane.Shared.Blob;

namespace Content.Arcane.Client.Blob;

public sealed partial class BlobVictoryCaptureVisualsSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    private readonly HashSet<EntityUid> _grids = new();
    private BlobVictoryCaptureOverlay? _overlay;

    [SubscribeLocalEvent]
    private void OnCapturedStartup(Entity<BlobCapturedGridComponent> ent, ref ComponentStartup args)
    {
        if (!_grids.Add(ent.Owner) || _overlay != null)
            return;

        _overlay = new BlobVictoryCaptureOverlay(EntityManager, _grids);
        _overlays.AddOverlay(_overlay);
    }

    [SubscribeLocalEvent]
    private void OnCapturedShutdown(Entity<BlobCapturedGridComponent> ent, ref ComponentShutdown args)
    {
        if (_grids.Remove(ent.Owner) && _grids.Count == 0)
            RemoveOverlay();
    }

    private void RemoveOverlay()
    {
        if (_overlay == null)
            return;

        _overlays.RemoveOverlay(_overlay);
        _overlay.Dispose();
        _overlay = null;
    }

    public override void Shutdown()
    {
        RemoveOverlay();
        _grids.Clear();
        base.Shutdown();
    }
}
