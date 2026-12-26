using Content.Arcane.Shared.Silicons.MalfAi;

namespace Content.Arcane.Client.Silicons.MalfAi;

/// <summary>Leave the APC's charge, locks and emag visuals under their normal owners.</summary>
public sealed partial class MalfAiDisplaySystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;
    private const string Layer = "malf-ai-link";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MalfAiLinkedComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MalfAiLinkedComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<MalfAiMaskedComponent, ComponentStartup>(OnMaskStartup);
        SubscribeLocalEvent<MalfAiMaskedComponent, ComponentShutdown>(OnMaskShutdown);
    }

    private void OnStartup(Entity<MalfAiLinkedComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        if (!_sprites.LayerMapTryGet((ent.Owner, sprite), Layer, out var index, false))
        {
            index = _sprites.AddLayer((ent.Owner, sprite), new SpriteSpecifier.Rsi(new("Structures/Power/apc.rsi"), "display-remote"));
            _sprites.LayerMapSet((ent.Owner, sprite), Layer, index);
            // Keep the entire charge readout visible below the warning.
            _sprites.LayerSetOffset((ent.Owner, sprite), index, new Vector2(0, 9f / EyeManager.PixelsPerMeter));
            sprite.LayerSetShader(index, SpriteSystem.UnshadedId.Id);
        }

        _sprites.LayerSetVisible((ent.Owner, sprite), index, !HasComp<MalfAiMaskedComponent>(ent.Owner));
    }

    private void OnMaskStartup(Entity<MalfAiMaskedComponent> ent, ref ComponentStartup args) =>
        SetLinkVisible(ent.Owner, false);

    private void OnMaskShutdown(Entity<MalfAiMaskedComponent> ent, ref ComponentShutdown args) =>
        SetLinkVisible(ent.Owner, true);

    private void SetLinkVisible(EntityUid uid, bool visible)
    {
        if (TryComp<SpriteComponent>(uid, out var sprite) &&
            _sprites.LayerMapTryGet((uid, sprite), Layer, out var index, false))
            _sprites.LayerSetVisible((uid, sprite), index, visible);
    }

    private void OnShutdown(Entity<MalfAiLinkedComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            _sprites.RemoveLayer((ent.Owner, sprite), Layer, false);
    }
}
