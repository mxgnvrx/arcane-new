using Content.Arcane.Shared.EnvironmentThemes;
using Content.Client.Doors;
using Content.Client.IconSmoothing;
using Content.Client.IconSmoothing.Smoothings;
using Content.Shared.Doors.Components;

namespace Content.Arcane.Client.EnvironmentThemes;

/// <summary>
/// Keeps a themed secret door's wall disguise above its body and below other door overlays.
/// </summary>
public sealed partial class SecretDoorThemeVisualizerSystem : EntitySystem
{
    [Dependency] private AnimationPlayerSystem _animations = default!;
    [Dependency] private IconSmoothSystem _iconSmooth = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private readonly Dictionary<EntityUid, EnvironmentThemeSecretDoorProfile> _profiles = [];

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<EnvironmentThemeBaselineComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<EnvironmentThemeBaselineComponent, AnimationCompletedEvent>(OnAnimationCompleted,
            after: [typeof(DoorSystem)]);
    }

    /// <summary>
    /// Refreshes an existing disguise after <see cref="DoorSystem"/> has applied appearance data.
    /// </summary>
    public void RefreshAppearance(Entity<SpriteComponent> entity, AppearanceComponent appearance)
    {
        if (_profiles.TryGetValue(entity.Owner, out var profile))
            UpdateVisibility(entity, ResolveDoorState(entity.Owner, appearance), profile);
    }

    private void OnShutdown(Entity<EnvironmentThemeBaselineComponent> entity, ref ComponentShutdown args)
    {
        _profiles.Remove(entity);
    }

    private void OnAnimationCompleted(Entity<EnvironmentThemeBaselineComponent> entity, ref AnimationCompletedEvent args)
    {
        if (args.Key != DoorComponent.CloseKey || !_profiles.TryGetValue(entity.Owner, out var profile)
            || !profile.WaitForClosingAnimation || !TryComp<SpriteComponent>(entity, out var sprite))
            return;

        UpdateVisibility((entity.Owner, sprite), ResolveDoorState(entity.Owner), profile);
    }

    /// <summary>
    /// Installs the disguise corners before the door's atlas or visibility can change.
    /// </summary>
    public bool TryPrepareDisguise(Entity<SpriteComponent> entity, EnvironmentThemeSecretDoorProfile profile)
    {
        if (!TryComp<IconSmoothComponent>(entity, out var smooth))
            return false;

        CornerSpriteSmoothing disguise = profile.AltMask is { } altMask
            ? new CardinalCornerSpriteSmoothing { AltMask = new(altMask) }
            : new CornerSpriteSmoothing();
        disguise.Base = profile.Base;
        disguise.LegacyFrameOrder = profile.LegacyFrameOrder;
        disguise.Mask = new(profile.Mask);
        disguise.RsiPath = profile.WallRsi;
        disguise.Index = 1;
        return _iconSmooth.TryReplaceSmoothingStates((entity.Owner, smooth, entity.Comp), [disguise]);
    }

    /// <summary>
    /// Restores native visibility or shows the prepared disguise without waiting for an appearance change event.
    /// </summary>
    public void UpdateDisguise(Entity<SpriteComponent> entity, EnvironmentThemeSecretDoorProfile? profile)
    {
        if (profile == null)
        {
            if (_profiles.Remove(entity.Owner))
                _sprite.LayerSetVisible(entity.AsNullable(), DoorVisualLayers.Base, true);
            return;
        }

        _profiles[entity.Owner] = profile;
        UpdateVisibility(entity, ResolveDoorState(entity.Owner), profile);
    }

    private DoorState ResolveDoorState(EntityUid uid, AppearanceComponent? appearance = null)
    {
        if (_appearance.TryGetData<DoorState>(uid, DoorVisuals.State, out var state, appearance))
            return state;

        return TryComp<DoorComponent>(uid, out var door) ? door.State : DoorState.Closed;
    }

    private void UpdateVisibility(Entity<SpriteComponent> entity, DoorState state, EnvironmentThemeSecretDoorProfile profile)
    {
        var concealed = state is DoorState.Closed or DoorState.Welded;
        // The native door can reach Closed before its visual closing animation ends.
        if (concealed && profile.WaitForClosingAnimation && _animations.HasRunningAnimation(entity.Owner, DoorComponent.CloseKey))
            concealed = false;
        _sprite.LayerSetVisible(entity.AsNullable(), DoorVisualLayers.Base, !concealed);
        if (!TryComp<IconSmoothComponent>(entity, out var smooth))
            return;

        foreach (var definition in smooth.States)
        {
            foreach (var key in definition.EnumerateLayerKeys())
            {
                _sprite.LayerSetVisible(entity.AsNullable(), key, concealed);
            }
        }
    }
}
