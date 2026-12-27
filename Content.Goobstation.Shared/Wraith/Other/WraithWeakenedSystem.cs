// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.StatusEffectNew;
// Arcane-Start
using Content.Shared.CombatMode;
using Content.Shared.StatusEffectNew.Components;
// Arcane-End

namespace Content.Goobstation.Shared.Wraith.Other;

/// <summary>
/// Disables actions for the entity
/// </summary>
public sealed partial class WraithWeakenedSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!; // Arcane

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<WraithWeakenedComponent, StatusEffectAppliedEvent>(OnStatusEffectAdded);
        SubscribeLocalEvent<WraithWeakenedComponent, StatusEffectRemovedEvent>(OnStatusEffectEnded);
        // Arcane-Start
        SubscribeLocalEvent<WraithWeakenedComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<WraithWeakenedComponent, ComponentShutdown>(OnShutdown);
        // Arcane-End
    }

    private void OnStatusEffectAdded(Entity<WraithWeakenedComponent> ent, ref StatusEffectAppliedEvent args)
    {
        var ev = new WraithWeakenedAddedEvent();
        RaiseLocalEvent(args.Target, ref ev);

        _combat.SetCombatToggleBlocked<WraithWeakenedComponent>(args.Target, true, ent.Owner, suppressCombatMode: false); // Arcane
        DisableActions(args.Target);
    }

    private void OnStatusEffectEnded(Entity<WraithWeakenedComponent> ent, ref StatusEffectRemovedEvent args)
    {
        var ev = new WraithWeakenedRemovedEvent();
        RaiseLocalEvent(args.Target, ref ev);

        _combat.SetCombatToggleBlocked<WraithWeakenedComponent>(args.Target, false, ent.Owner); // Arcane
        DisableActions(args.Target, true);
    }

    // Arcane-Start: Preserve the toggle while any applied weakening effect still owns it.
    private void OnStartup(Entity<WraithWeakenedComponent> ent, ref ComponentStartup args)
    {
        if (TryComp<StatusEffectComponent>(ent.Owner, out var effect) && effect.Applied && effect.AppliedTo is { } target)
            _combat.SetCombatToggleBlocked<WraithWeakenedComponent>(target, true, ent.Owner, suppressCombatMode: false);
    }

    private void OnShutdown(Entity<WraithWeakenedComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<StatusEffectComponent>(ent.Owner, out var effect) && effect.Applied && effect.AppliedTo is { } target)
            _combat.SetCombatToggleBlocked<WraithWeakenedComponent>(target, false, ent.Owner);
    }
    // Arcane-End

    private void DisableActions(EntityUid uid, bool enabled = false)
    {
        if (!TryComp<ActionsComponent>(uid, out var actions))
            return;

        var combatToggle = CompOrNull<CombatModeComponent>(uid)?.CombatToggleActionEntity; // Arcane
        // Arcane-Edit-Start: The combat toggle has independent source ownership.
        foreach (var action in actions.Actions)
        {
            if (action == combatToggle)
                continue;

            _actions.SetEnabled(action, enabled);
        }
        // Arcane-Edit-End
    }
}
