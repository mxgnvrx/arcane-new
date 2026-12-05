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

using Content.Arcane.Client.Flight.Components;
using Content.Client.Body;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Arcane.Client.Flight;

/// <summary>
/// Handles offsetting an entity while flying
/// </summary>
public sealed partial class FlyingVisualizerSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _protoMan = default!;

    [SubscribeLocalEvent]
    private void OnStartup(EntityUid uid, FlightVisualsComponent comp, ComponentStartup args)
    {
        comp.Shader = _protoMan.Index<ShaderPrototype>(comp.AnimationKey).InstanceUnique();
        UpdateShader((uid, comp)); // Arcane-Edit
        SetValues(comp, comp.Speed, comp.Offset, comp.Multiplier);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(EntityUid uid, FlightVisualsComponent comp, ComponentShutdown args)
    {
        UpdateShader((uid, comp), false); // Arcane-Edit
        comp.Shader.Dispose(); // Arcane
    }

    // Arcane-Edit-Start
//    private void AddShader(Entity<SpriteComponent?> entity, ShaderInstance? shader, bool animateLayer, int? layer)
//    {
//        if (!Resolve(entity, ref entity.Comp, false))
//            return;
//
//        //entity.Comp.PostShader = shader;
//
//        if (animateLayer && layer is not null)
//            entity.Comp.LayerSetShader(layer.Value, shader);
//
//        //entity.Comp.GetScreenTexture = shader is not null;
//        entity.Comp.RaiseShaderEvent = shader is not null;
//    }

    [SubscribeLocalEvent]
    private void OnLayersChanged(Entity<FlightVisualsComponent> ent, ref VisualBodyLayersChangedEvent args) =>
        UpdateShader(ent);

    private void UpdateShader(Entity<FlightVisualsComponent> ent, bool active = true)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        var index = 0;
        foreach (var layer in sprite.AllLayers)
        {
            if (ent.Comp.AnimateLayer && active && ent.Comp.Layer is { } path && layer.Rsi?.Path.ToString() == path)
                sprite.LayerSetShader(index, ent.Comp.Shader);
            else if (layer is SpriteComponent.Layer actual && actual.Shader == ent.Comp.Shader)
                sprite.LayerSetShader(index, (ShaderInstance?) null);

            index++;
        }

        sprite.RaiseShaderEvent = active;
    }
    // Arcane-Edit-End

    /// <summary>
    ///     This function can be used to modify the shader's values while its running.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnBeforeShaderPost(EntityUid uid, FlightVisualsComponent comp, ref BeforePostShaderRenderEvent args)
    {
        SetValues(comp, comp.Speed, comp.Offset, comp.Multiplier);
    }

    private void SetValues(FlightVisualsComponent comp, float speed, float offset, float multiplier)
    {
        comp.Shader.SetParameter("Speed", speed);
        comp.Shader.SetParameter("Offset", offset);
        comp.Shader.SetParameter("Multiplier", multiplier);
    }
}
