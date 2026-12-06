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
using Robust.Shared.GameStates;
using Robust.Shared.Timing;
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
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FlightComponent, VisualBodyLayersChangedEvent>(OnLayersChanged);
        SubscribeLocalEvent<FlightComponent, AfterAutoHandleStateEvent>(OnFlightStateChanged);
        SubscribeLocalEvent<HeldVisualsUpdatedEvent>(OnHeldVisualsUpdated);
        SubscribeLocalEvent<EquipmentVisualsUpdatedEvent>(OnEquipmentVisualsUpdated);
        SubscribeLocalEvent<MiliraWingAnimationComponent, OrganRemovedFromEvent>(OnOrganRemoved);
        SubscribeLocalEvent<MiliraWingAnimationComponent, AnimationCompletedEvent>(OnAnimationCompleted);
    }

    private void OnLayersChanged(Entity<FlightComponent> ent, ref VisualBodyLayersChangedEvent args) =>
        SyncWingVisuals(ent);

    private void OnFlightStateChanged(Entity<FlightComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (ent.Comp.ToggleMiliraWingsAction != null)
            SyncWingVisuals(ent);
    }

    private void SyncWingVisuals(Entity<FlightComponent> ent)
    {
        if (TerminatingOrDeleted(ent) || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        Entity<SpriteComponent?> target = (ent.Owner, sprite);
        var open = ent.Comp.MiliraWingPose != MiliraWingPose.Folded;
        if (!TryGetWingLayers(target, open, out var main, out var behind))
        {
            // The component and its visual organ may be applied in either order.
            _animations.Stop((ent.Owner, null), AnimationKey);
            return;
        }

        main = BringForegroundForward(target, MainLayer(open), main);
        _sprite.LayerMapTryGet(target, BehindLayer(open), out behind, false);

        var hadPose = TryComp<MiliraWingAnimationComponent>(ent, out var pose);
        var wasOpen = pose?.Open == true;
        pose ??= EnsureComp<MiliraWingAnimationComponent>(ent);
        pose.Open = open;

        if (open)
        {
            _animations.Stop((ent.Owner, null), AnimationKey);
            if (ent.Comp.MiliraWingPose == MiliraWingPose.Flying)
            {
                var sheet = _resources.GetResource<RSIResource>(OpenRsi).RSI;
                SetLayerState(target, main, sheet, MainState, autoAnimate: true);
                SetLayerState(target, behind, sheet, BehindState, autoAnimate: true);
            }
            else
            {
                UpdateOpenPose(ent.Comp, target, main, behind);
            }
            return;
        }

        var changedPose = hadPose && wasOpen;
        if (!changedPose && !_animations.HasRunningAnimation(ent.Owner, AnimationKey))
            return;

        var foldSheet = _resources.GetResource<RSIResource>(OpenRsi).RSI;
        RSI.StateId mainState = "milira_wings_fold";
        RSI.StateId behindState = "milira_wings_fold_behind";
        if (!foldSheet.TryGetState(mainState, out var transition) || !foldSheet.TryGetState(behindState, out _))
            return;

        SetLayerState(target, main, foldSheet, mainState, autoAnimate: false);
        SetLayerState(target, behind, foldSheet, behindState, autoAnimate: false);

        if (!changedPose)
            return;

        var animation = new Animation { Length = TimeSpan.FromSeconds(transition.AnimationLength) };
        animation.AnimationTracks.Add(CreateTrack(MainLayer(false), mainState));
        animation.AnimationTracks.Add(CreateTrack(BehindLayer(false), behindState));
        _animations.Play(ent.Owner, animation, AnimationKey);
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = EntityQueryEnumerator<MiliraWingAnimationComponent, FlightComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var pose, out var flight, out var sprite))
        {
            if (!pose.Open || flight.MiliraWingPose != MiliraWingPose.Opening)
                continue;

            Entity<SpriteComponent?> target = (uid, sprite);
            if (TryGetWingLayers(target, true, out var main, out var behind))
                UpdateOpenPose(flight, target, main, behind);
        }
    }

    private void UpdateOpenPose(FlightComponent flight, Entity<SpriteComponent?> target, int main, int behind)
    {
        var sheet = _resources.GetResource<RSIResource>(OpenRsi).RSI;
        var progress = flight.MiliraWingPose == MiliraWingPose.Opening && flight.ActivationDelay > 0f
            ? (float) ((_timing.CurTime - flight.MiliraWingOpeningStarted).TotalSeconds / flight.ActivationDelay)
            : 1f;

        // Freeze at the last unfolding frame while grounded. Stretch opening to
        // the authoritative do-after so pre-opening never skips part of the animation.
        SetUnfoldFrame(target, main, sheet, "milira_wings_unfold", progress);
        SetUnfoldFrame(target, behind, sheet, "milira_wings_unfold_behind", progress);
    }

    private void SetUnfoldFrame(Entity<SpriteComponent?> target, int index, RSI sheet, RSI.StateId state, float progress)
    {
        if (!sheet.TryGetState(state, out var unfold))
            return;

        SetLayerState(target, index, sheet, state, autoAnimate: false);
        var length = unfold.AnimationLength;
        _sprite.LayerSetAnimationTime(target, index, Math.Clamp(progress * length, 0f, Math.Max(0f, length - 0.001f)));
    }

    private void SetLayerState(Entity<SpriteComponent?> target, int index, RSI sheet, RSI.StateId state, bool autoAnimate)
    {
        var layer = target.Comp!.LayerData[index];
        if (layer.ActualRsi != sheet || layer.State != state)
            _sprite.LayerSetRsi(target, index, sheet, state);
        _sprite.LayerSetAutoAnimated(target, index, autoAnimate);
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

        Entity<SpriteComponent?> target = (ent.Owner, sprite);
        if (ent.Comp.Open || !TryGetWingLayers(target, false, out var main, out var behind))
            return;

        var sheet = _resources.GetResource<RSIResource>(FoldedRsi).RSI;
        SetLayerState(target, main, sheet, MainState, autoAnimate: true);
        SetLayerState(target, behind, sheet, BehindState, autoAnimate: true);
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
