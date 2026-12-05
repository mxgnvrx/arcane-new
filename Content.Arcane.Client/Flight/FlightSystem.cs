// SPDX-FileCopyrightText: 2024 Adeinitas <147965189+adeinitas@users.noreply.github.com>
// SPDX-FileCopyrightText: 2024 Danger Revolution! <142105406+DangerRevolution@users.noreply.github.com>
// SPDX-FileCopyrightText: 2024 Timemaster99 <57200767+Timemaster99@users.noreply.github.com>
// SPDX-FileCopyrightText: 2024 VMSolidus <evilexecutive@gmail.com>
// SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
// SPDX-FileCopyrightText: 2025 GoobBot <uristmchands@proton.me>
// SPDX-FileCopyrightText: 2025 SX-7 <sn1.test.preria.2002@gmail.com>
// SPDX-FileCopyrightText: 2025 gluesniffler <159397573+gluesniffler@users.noreply.github.com>
// SPDX-FileCopyrightText: 2025 gluesniffler <linebarrelerenthusiast@gmail.com>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Client.GameObjects;
using Content.Arcane.Shared.Flight;
using Content.Arcane.Client.Flight.Components;

namespace Content.Arcane.Client.Flight;
public sealed partial class FlightSystem : SharedFlightSystem
{
    [SubscribeLocalEvent]
    private void OnToggleFlightVisuals(ToggleFlightVisualsEvent args)
    {
        if (!TryGetEntity(args.Uid, out var uid)
            || !TryComp<FlightComponent>(uid, out var flight))
            return;

        HandleFlightToggle(uid.Value, flight, args.IsFlying, args.IsAnimated);
    }

    [SubscribeLocalEvent]
    private void OnFlight(EntityUid uid, FlightComponent component, FlightEvent args) =>
        HandleFlightToggle(uid, component, args.IsFlying, component.IsAnimated);

    // Arcane-Start
    [SubscribeLocalEvent]
    private void OnState(Entity<FlightComponent> ent, ref AfterAutoHandleStateEvent args) =>
        HandleFlightToggle(ent, ent.Comp, ent.Comp.On, ent.Comp.IsAnimated);
    // Arcane-End

    private void HandleFlightToggle(EntityUid uid,
        FlightComponent component,
        bool isFlying,
        bool isAnimated)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite)
            || !isAnimated)
            return;

        // Arcane-Edit-Start
//        int? targetLayer = null;
//        if (component.IsLayerAnimated && component.Layer is not null)
//        {
//            targetLayer = GetAnimatedLayer(uid, component.Layer, sprite);
//            if (targetLayer == null)
//                return;
//        }
        // Arcane-Edit-End

        if (isFlying
            && isAnimated
            && component.AnimationKey != "default"
            && !HasComp<FlightVisualsComponent>(uid))
        {
            var comp = new FlightVisualsComponent
            {
                AnimateLayer = component.IsLayerAnimated,
                AnimationKey = component.AnimationKey,
                Multiplier = component.ShaderMultiplier,
                Offset = component.ShaderOffset,
                Speed = component.ShaderSpeed,
                Layer = component.Layer, // Arcane-Edit
            };
            AddComp(uid, comp);
        }
        if (!isFlying)
            RemComp<FlightVisualsComponent>(uid);
    }

    // Arcane-Edit-Start
//    public int? GetAnimatedLayer(EntityUid uid, string targetLayer, SpriteComponent? sprite = null)
//    {
//        if (!Resolve(uid, ref sprite))
//            return null;
//
//        int index = 0;
//        foreach (var layer in sprite.AllLayers)
//        {
//            // This feels like absolute shitcode, isn't there a better way to check for it?
//            if (layer.Rsi?.Path.ToString() == targetLayer)
//                return index;
//            index++;
//        }
//        return null;
//    }
    // Arcane-Edit-End
}
