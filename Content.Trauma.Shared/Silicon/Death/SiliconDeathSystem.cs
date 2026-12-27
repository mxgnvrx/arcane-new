// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.CombatMode;
using Content.Shared.Hands;
using Content.Shared.Interaction.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory.Events;
using Content.Shared.Item;
using Content.Shared.Power.Components;
using Content.Shared.PowerCell;
using Content.Shared.Radio;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Trauma.Shared.Silicon.Charge;
// Arcane-Start
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Trauma.Shared.Silicon.Components;
// Arcane-End

namespace Content.Trauma.Shared.Silicon.Death;

/// <summary>
///     Blocks discharged silicons from interacting with their environments
///     until they recharge.
/// </summary>
/// <remarks>
///     This is horrible.
/// </remarks>
public sealed partial class SiliconDeathSystem : EntitySystem
{
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private PowerCellSystem _powerCell = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!; // Arcane
    [Dependency] private SharedStunSystem _stun = default!; // Arcane

    [SubscribeLocalEvent]
    private void OnPickupAttempt(Entity<SiliconDownOnDeadComponent> ent, ref PickupAttemptEvent args)
    {
        if (ent.Comp.Dead)
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnDropAttempt(Entity<SiliconDownOnDeadComponent> ent, ref DropAttemptEvent args)
    {
        if (ent.Comp.Dead)
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnInteractionAttempt(Entity<SiliconDownOnDeadComponent> ent, ref InteractionAttemptEvent args)
    {
        // Discard all verbs on any entities that don't have a drinkable battery
        // anything that slips through the cracks should be prevented by discharged
        // silicons not having ComplexInteractionComponent
        if (ent.Comp.Dead)
            args.Cancelled |= args.Target is not { } target || !_powerCell.TryGetBatteryFromEntityOrSlot(target, out _);
    }

    [SubscribeLocalEvent]
    private void OnUnequipAttempt(Entity<SiliconDownOnDeadComponent> ent, ref IsUnequippingAttemptEvent args)
    {
        if (ent.Comp.Dead)
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnSiliconChargeStateUpdate(Entity<SiliconDownOnDeadComponent> ent, ref SiliconChargeStateUpdateEvent args)
    {
        if (!_powerCell.TryGetBatteryFromEntityOrSlot(ent.Owner, out var battery))
        {
            MakeDead(ent, null);
            return;
        }

        // Arcane-Edit-Start: The displayed zero decile still includes batteries with usable charge.
        if (args.ChargeDepleted)
            MakeDead(ent, battery);
        else
            MakeAlive(ent, battery);
        // Arcane-Edit-End
    }

    [SubscribeLocalEvent]
    private void OnRadioSendAttempt(Entity<SiliconDownOnDeadComponent> ent, ref RadioSendAttemptEvent args)
    {
        // Prevent talking on radio if depowered
        args.Cancelled |= ent.Comp.Dead;
    }

    /// <summary>
    ///     Some actions, like picking up an IPC and carrying it remove the KnockedDownComponent, if they try to stand when they
    ///     shouldn't, just knock them down again
    /// </summary>
    [SubscribeLocalEvent]
    private void OnStandAttempt(Entity<SiliconDownOnDeadComponent> ent, ref StandAttemptEvent args)
    {
        // Prevent standing up if discharged
        if (ent.Comp.Dead)
            args.Cancel();
    }

    // Arcane-Start
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<SiliconDownOnDeadComponent> ent, ref MapInitEvent args)
    {
        if (TryComp<SiliconComponent>(ent.Owner, out var silicon) && silicon.ChargeDepleted)
            _combat.SetCombatToggleBlocked<SiliconDownOnDeadComponent>(ent.Owner, true);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<SiliconDownOnDeadComponent> ent, ref ComponentShutdown args)
    {
        _combat.SetCombatToggleBlocked<SiliconDownOnDeadComponent>(ent.Owner, false);
    }
    // Arcane-End

    // Arcane-Start: Buckling owns the body's posture until the strap is removed.
    [SubscribeLocalEvent]
    private void OnUnbuckled(Entity<SiliconDownOnDeadComponent> ent, ref UnbuckledEvent args)
    {
        if (TerminatingOrDeleted(ent))
            return;

        if (ent.Comp.Dead)
            ApplyDischargeKnockdown(ent);
        else if (ent.Comp.RecoverOnUnbuckle)
        {
            ent.Comp.RecoverOnUnbuckle = false;
            Dirty(ent);
            RecoverPosture(ent);
        }
    }

    private void ApplyDischargeKnockdown(Entity<SiliconDownOnDeadComponent> ent)
    {
        _standing.Down(ent);
        EnsureComp<KnockedDownComponent>(ent);
    }

    private void RecoverPosture(Entity<SiliconDownOnDeadComponent> ent)
    {
        if (!_standing.IsDown(ent.Owner))
            return;

        // The original knockdown may have expired while standing was blocked by the empty cell.
        var knockdown = EnsureComp<KnockedDownComponent>(ent);
        if (knockdown.AutoStand && knockdown.DoAfterId == null && !_stun.StandingBlocked((ent.Owner, knockdown)))
            RemComp<KnockedDownComponent>(ent);
    }
    // Arcane-End

    private void MakeDead(Entity<SiliconDownOnDeadComponent> ent, Entity<BatteryComponent>? battery)
    {
        if (ent.Comp.Dead)
            return;

        _combat.SetCombatToggleBlocked<SiliconDownOnDeadComponent>(ent.Owner, true); // Arcane-Edit: Direct action disable > compose power and pacification restrictions

        // Arcane-Edit-Start: A chair or bed controls the pose until unbuckling.
        ent.Comp.RecoverOnUnbuckle = false;
        if (!_buckle.IsBuckled(ent))
            ApplyDischargeKnockdown(ent);
        // Arcane-Edit-End

        /* TODO NUBODY: reimplement this slop in the future if there's an api made
        if (TryComp(ent, out HumanoidProfileComponent? humanoid)
        {
            var layers = HumanoidVisualLayersExtension.Sublayers(HumanoidVisualLayers.HeadSide);
            _humanoid.SetLayersVisibility((ent, humanoid), layers, false);
        }
        */

        ent.Comp.Dead = true;
        ent.Comp.CanUseComplexInteractions = HasComp<ComplexInteractionComponent>(ent);
        Dirty(ent, ent.Comp);

        // Remove ComplexInteractionComponent
        RemComp<ComplexInteractionComponent>(ent);

        var ev = new SiliconChargeDeathEvent(ent, battery);
        RaiseLocalEvent(ent, ref ev);
    }

    private void MakeAlive(Entity<SiliconDownOnDeadComponent> ent, Entity<BatteryComponent>? battery)
    {
        // Arcane-Edit-Start: Recharging releases only the block owned by power depletion.
        _combat.SetCombatToggleBlocked<SiliconDownOnDeadComponent>(ent.Owner, false);
        if (!ent.Comp.Dead)
            return;
        // Arcane-Edit-End

        // Arcane-Edit-Start: Allow StandAttempt before removing the discharge knockdown.
        ent.Comp.Dead = false;
        var buckled = _buckle.IsBuckled(ent);
        // The IPC may have been strapped in after it already collapsed on the floor.
        ent.Comp.RecoverOnUnbuckle = buckled && HasComp<KnockedDownComponent>(ent);
        Dirty(ent, ent.Comp);

        if (!buckled)
            RecoverPosture(ent);
        // Arcane-Edit-End

        // Restore ComplexInteractionComponent
        if (ent.Comp.CanUseComplexInteractions)
            EnsureComp<ComplexInteractionComponent>(ent);

        var ev = new SiliconChargeAliveEvent(ent, battery);
        RaiseLocalEvent(ent, ref ev);
    }
}

/// <summary>
///     An event raised after a Silicon has gone down due to charge.
/// </summary>
[ByRefEvent]
public readonly record struct SiliconChargeDeathEvent(EntityUid Silicon, Entity<BatteryComponent>? Battery);

/// <summary>
///     An event raised after a Silicon has reawoken due to an increase in charge.
/// </summary>
[ByRefEvent]
public readonly record struct SiliconChargeAliveEvent(EntityUid Silicon, Entity<BatteryComponent>? Battery);
