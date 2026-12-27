using Content.Client.Clothing;
using Content.Client.Clothing.Systems;
using Content.Client.Items.Systems;
using Content.Shared.Clothing;
using Content.Shared.Hands;
using Content.Arcane.Shared.Stains;
using Robust.Client.GameObjects;
using Robust.Shared.Reflection;
using System.Linq;

namespace Content.Arcane.Client.Stains;

public sealed partial class StainableSystem : SharedStainableSystem
{
    [Dependency] private IReflectionManager _reflection = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private ItemSystem _items = default!;

    private string _layerPrefix = string.Empty;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StainableComponent, AppearanceChangeEvent>(OnAppearanceChanged);
        SubscribeLocalEvent<StainableComponent, ChameleonSpriteUpdatedEvent>(OnChameleonSpriteUpdated);
        SubscribeLocalEvent<StainableComponent, GetEquipmentVisualsEvent>(OnClothingVisuals, after: [typeof(ClientClothingSystem)]);
        SubscribeLocalEvent<StainableComponent, GetInhandVisualsEvent>(OnItemVisuals, after: [typeof(ItemSystem)]);

        _layerPrefix = _reflection.GetEnumReference(StainVisualLayers.Layer);
    }

    private void OnAppearanceChanged(Entity<StainableComponent> ent, ref AppearanceChangeEvent args)
    {
        if (args.Sprite is {} sprite)
            UpdateIconVisuals(ent, sprite, false);

        var color = GetStainColor(ent);
        if (ent.Comp.LastVisualColor == color)
            return;

        ent.Comp.LastVisualColor = color;
        _items.VisualsChanged(ent.Owner);
    }

    private void OnChameleonSpriteUpdated(Entity<StainableComponent> ent, ref ChameleonSpriteUpdatedEvent args)
    {
        // The event can also be raised when the disguise has no sprite to copy.
        if (!args.Disguise.TryComp(out SpriteComponent? _, Factory) || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        UpdateIconVisuals(ent, sprite, true);
    }

    private void UpdateIconVisuals(Entity<StainableComponent> ent, SpriteComponent sprite, bool spriteReplaced)
    {
        // After CopyFrom the old indices refer to the disguise's layers, not the old stains.
        if (!spriteReplaced)
        {
            foreach (var layer in ent.Comp.RevealedIconVisuals.OrderByDescending(index => index))
                sprite.RemoveLayer(layer);
        }

        ent.Comp.RevealedIconVisuals.Clear();

        foreach (var (_, layer) in UpdateVisuals(ent, ent.Comp.IconVisuals))
        {
            var layerId = sprite.AddLayer(layer);
            ent.Comp.RevealedIconVisuals.Add(layerId);
        }
    }

    private void OnClothingVisuals(Entity<StainableComponent> ent, ref GetEquipmentVisualsEvent args)
    {
        if (!ent.Comp.ClothingVisuals.TryGetValue(args.Slot, out var layers))
            return;

        foreach (var (key, layer) in UpdateVisuals(ent, layers, args.Slot))
            args.Layers.Add((key, layer));
    }

    private void OnItemVisuals(Entity<StainableComponent> ent, ref GetInhandVisualsEvent args)
    {
        if (!ent.Comp.ItemVisuals.TryGetValue(args.Location, out var layers))
            return;

        foreach (var (key, layer) in UpdateVisuals(ent, layers, args.Location))
            args.Layers.Add((key, layer));
    }

    private Color GetStainColor(Entity<StainableComponent> ent)
        => _appearance.TryGetData<Color>(ent.Owner, StainVisuals.Color, out var color)
            ? color
            : Color.Transparent;

    private IEnumerable<(string, PrototypeLayerData)> UpdateVisuals(Entity<StainableComponent> ent, List<PrototypeLayerData> layers, object? identifier = null)
    {
        var color = GetStainColor(ent);
        if (color.A <= 0f)
            yield break;

        var prefix = identifier == null
            ? $"{_layerPrefix}"
            : $"{identifier}-{_layerPrefix}";

        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            var key = $"{prefix}-{i}";

            layer.Color = color;

            yield return (key, layer);
        }
    }
}
