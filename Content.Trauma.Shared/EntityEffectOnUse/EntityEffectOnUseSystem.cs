// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Interaction.Events;
using Content.Shared.EntityEffects;
using Content.Trauma.Shared.ReduceStackSizeOnUse; // Arcane

namespace Content.Trauma.Shared.EntityEffectOnUse;

public sealed partial class EntityEffectOnUseSystem : EntitySystem
{
    [Dependency] private SharedEntityEffectsSystem _effects = default!;

    [SubscribeLocalEvent(before: new[] { typeof(ReduceStackSizeOnUseSystem) })] // Arcane-Edit: SubscribeLocalEvent > before ReduceStackSizeOnUseSystem
    private void EffectsOnUse(Entity<EntityEffectOnUseComponent> ent, ref UseInHandEvent args)
    {
        // Arcane-Start: Do not run effects when another interaction has consumed the use.
        if (args.Handled)
            return;
        // Arcane-End

        if (ent.Comp.ApplyToUser)
        {
            _effects.ApplyEffects(args.User, ent.Comp.Effects);
            return;
        }
        _effects.ApplyEffects(ent, ent.Comp.Effects);
    }
}
