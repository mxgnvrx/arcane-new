using System;
using Content.Arcane.Shared.Flight;
using Content.Client.Body;
using Content.Shared.Body;
using Content.Shared.Clothing;
using Content.Shared.Hands;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Utility;

namespace Content.Arcane.Client.Flight;

/// <summary>
/// Animates the two Milira marking layers created when the body opens or folds its wings.
/// </summary>
public sealed partial class MiliraWingAnimationSystem : EntitySystem
{
    private const string AnimationKey = "MiliraWingsTransition";
    private const string MainState = "milira_wings";
    private const string BehindState = "milira_wings_behind";

    private static readonly ResPath OpenRsi = new("/Textures/_Arcane/Mobs/Species/Milira/wings_open.rsi");
    private static readonly ResPath FoldedRsi = new("/Textures/_Arcane/Mobs/Species/Milira/wings.rsi");

    [Dependency] private AnimationPlayerSystem _animations = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FlightComponent, VisualBodyLayersChangedEvent>(OnLayersChanged);
        SubscribeLocalEvent<HeldVisualsUpdatedEvent>(OnHeldVisualsUpdated);
        SubscribeLocalEvent<EquipmentVisualsUpdatedEvent>(OnEquipmentVisualsUpdated);
        SubscribeLocalEvent<MiliraWingAnimationComponent, OrganRemovedFromEvent>(OnOrganRemoved);
        SubscribeLocalEvent<MiliraWingAnimationComponent, AnimationCompletedEvent>(OnAnimationCompleted);
    }

    private void OnLayersChanged(Entity<FlightComponent> ent, ref VisualBodyLayersChangedEvent args)
    {
        if (TerminatingOrDeleted(ent) || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        Entity<SpriteComponent?> target = (ent.Owner, sprite);
        var open = TryGetWingLayers(target, true, out var main, out var behind);
        if (!open && !TryGetWingLayers(target, false, out main, out behind))
        {
            _animations.Stop((ent.Owner, null), AnimationKey);
            return;
        }

        main = BringForegroundForward(target, MainLayer(open), main);
        _sprite.LayerMapTryGet(target, BehindLayer(open), out behind, false);

        if (!TryComp<MiliraWingAnimationComponent>(ent, out var pose))
        {
            EnsureComp<MiliraWingAnimationComponent>(ent).Open = open;
            return;
        }

        var changedPose = pose.Open != open;
        if (!changedPose && !_animations.HasRunningAnimation(ent.Owner, AnimationKey))
            return;

        pose.Open = open;
        if (changedPose)
            _animations.Stop((ent.Owner, null), AnimationKey);

        RSI.StateId mainState = open ? "milira_wings_unfold" : "milira_wings_fold";
        RSI.StateId behindState = open ? "milira_wings_unfold_behind" : "milira_wings_fold_behind";
        var sheet = _resources.GetResource<RSIResource>(OpenRsi).RSI;
        if (!sheet.TryGetState(mainState, out var transition) || !sheet.TryGetState(behindState, out _))
            return;

        if (sprite.LayerData[main].State != mainState)
            _sprite.LayerSetRsi(target, main, sheet, mainState);
        if (sprite.LayerData[behind].State != behindState)
            _sprite.LayerSetRsi(target, behind, sheet, behindState);
        _sprite.LayerSetAutoAnimated(target, main, false);
        _sprite.LayerSetAutoAnimated(target, behind, false);

        if (!changedPose)
            return;

        var animation = new Animation { Length = TimeSpan.FromSeconds(transition.AnimationLength) };
        animation.AnimationTracks.Add(CreateTrack(MainLayer(open), mainState));
        animation.AnimationTracks.Add(CreateTrack(BehindLayer(open), behindState));
        _animations.Play(ent.Owner, animation, AnimationKey);
    }

    private void OnHeldVisualsUpdated(HeldVisualsUpdatedEvent args)
    {
        if (args.RevealedLayers.Count > 0)
            UpdateForegroundOrder(args.User);
    }

    private void OnEquipmentVisualsUpdated(EquipmentVisualsUpdatedEvent args)
    {
        if (args.RevealedLayers.Count > 0)
            UpdateForegroundOrder(args.Equipee);
    }

    private void UpdateForegroundOrder(EntityUid uid)
    {
        if (!TryComp<MiliraWingAnimationComponent>(uid, out var pose) ||
            !TryComp<SpriteComponent>(uid, out var sprite))
            return;

        Entity<SpriteComponent?> target = (uid, sprite);
        var key = MainLayer(pose.Open);
        if (_sprite.LayerMapTryGet(target, key, out var index, false))
            BringForegroundForward(target, key, index);
    }

    private int BringForegroundForward(Entity<SpriteComponent?> target, string key, int index)
    {
        if (index == target.Comp!.LayerData.Count - 1 ||
            !_sprite.RemoveLayer(target, index, out var layer))
            return index;

        index = _sprite.AddLayer(target, layer);
        _sprite.LayerMapSet(target, key, index);
        return index;
    }

    private void OnOrganRemoved(Entity<MiliraWingAnimationComponent> ent, ref OrganRemovedFromEvent args)
    {
        if (args.Organ.Comp.Category?.Id != "Wings")
            return;

        _animations.Stop((ent.Owner, null), AnimationKey);
        RemComp<MiliraWingAnimationComponent>(ent);
    }

    private void OnAnimationCompleted(Entity<MiliraWingAnimationComponent> ent, ref AnimationCompletedEvent args)
    {
        if (args.Key != AnimationKey || !args.Finished || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        var open = ent.Comp.Open;
        Entity<SpriteComponent?> target = (ent.Owner, sprite);
        if (!TryGetWingLayers(target, open, out var main, out var behind))
            return;

        var sheet = _resources.GetResource<RSIResource>(open ? OpenRsi : FoldedRsi).RSI;
        _sprite.LayerSetRsi(target, main, sheet, MainState);
        _sprite.LayerSetRsi(target, behind, sheet, BehindState);
        _sprite.LayerSetAutoAnimated(target, main, true);
        _sprite.LayerSetAutoAnimated(target, behind, true);
    }

    // VisualBodySystem maps marking layers as "<marking ID>-<RSI state>".
    private static string MainLayer(bool open) => open ? "MiliraWingsOpen-" + MainState : "MiliraWings-" + MainState;

    private static string BehindLayer(bool open) =>
        open ? "MiliraWingsOpenBehind-" + BehindState : "MiliraWingsBehind-" + BehindState;

    private bool TryGetWingLayers(Entity<SpriteComponent?> target, bool open, out int main, out int behind)
    {
        var hasMain = _sprite.LayerMapTryGet(target, MainLayer(open), out main, false);
        var hasBehind = _sprite.LayerMapTryGet(target, BehindLayer(open), out behind, false);
        return hasMain && hasBehind;
    }

    private static AnimationTrackSpriteFlick CreateTrack(string layer, RSI.StateId state)
    {
        var track = new AnimationTrackSpriteFlick { LayerKey = layer };
        track.KeyFrames.Add(new AnimationTrackSpriteFlick.KeyFrame(state, 0));
        return track;
    }
}
