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
        SubscribeLocalEvent<MalfAiDisplayComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MalfAiDisplayComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnStartup(Entity<MalfAiDisplayComponent> ent, ref ComponentStartup args)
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

        _sprites.LayerSetVisible((ent.Owner, sprite), index, true);
    }

    private void OnShutdown(Entity<MalfAiDisplayComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            _sprites.RemoveLayer((ent.Owner, sprite), Layer, false);
    }
}
