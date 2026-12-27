// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Medical.Common.Body;
using Content.Medical.Shared.Body;
using Content.Shared.Body;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Popups;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Medical.Shared.Augments;

public sealed partial class AugmentToolPanelSystem : EntitySystem
{
    [Dependency] private AugmentPowerCellSystem _augmentPowerCell = default!;
    [Dependency] private AugmentSystem _augment = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ItemToggleSystem _toggle = default!;
    /* // Arcane-Edit-Start: Use the storage system to resolve the containing storage.
    [Dependency] private SharedContainerSystem _container = default!;
    */ // Arcane-Edit-End
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private EntityQuery<BodyPartComponent> _partQuery = default!;
    [Dependency] private EntityQuery<ChildOrganComponent> _childQuery = default!;
    [Dependency] private EntityQuery<HandsComponent> _handsQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AugmentToolPanelComponent, OrganDisabledEvent>(OnOrganDisabled);
        SubscribeLocalEvent<AugmentToolPanelActiveItemComponent, ContainerGettingRemovedAttemptEvent>(OnDropAttempt);
        Subs.BuiEvents<AugmentToolPanelComponent>(AugmentToolPanelUiKey.Key, subs =>
        {
            subs.Event<AugmentToolPanelSwitchMessage>(OnSwitchTool);
        });
    }

    private void OnDropAttempt(Entity<AugmentToolPanelActiveItemComponent> ent, ref ContainerGettingRemovedAttemptEvent args)
    {
        if (_timing.ApplyingState)
            return;

        // you can never drop an active tool panel item, it has to be retracted with the action
        args.Cancel();
    }

    private void OnOrganDisabled(Entity<AugmentToolPanelComponent> augment, ref OrganDisabledEvent args)
    {
        // items automatically retract if you lose power / get your arm cut off
        SwitchTool(augment, null, args.Body);
    }

    private void OnSwitchTool(Entity<AugmentToolPanelComponent> augment, ref AugmentToolPanelSwitchMessage args)
    {
        // Arcane-Edit-Start: Verify the actor and selected tool before consuming power.
        if (_augment.GetBody(augment) is not {} body || args.Actor != body)
            return;

        EntityUid? tool = null;
        if (args.DesiredTool != null &&
            (!TryGetEntity(args.DesiredTool, out tool) || tool is not {} selected || !IsStoredTool(augment, selected)))
            return;

        if (!_augmentPowerCell.TryUseChargeBody(body, augment.Comp.SwitchCharge))
            return;

        SwitchTool(augment, tool, body);
        // Arcane-Edit-End
    }

    // Arcane-Start
    private bool IsStoredTool(EntityUid augment, EntityUid tool)
    {
        return !TerminatingOrDeleted(tool) &&
            _storage.TryGetContainingStorage(tool, out var storage) &&
            storage.Value.Owner == augment;
    }
    // Arcane-End

    /// <summary>
    /// Switches to a tool using a hand derived from the augment's arm.
    /// </summary>
    private void SwitchTool(Entity<AugmentToolPanelComponent> augment, EntityUid? tool, EntityUid body) // Arcane-Edit: public > private
    {
        if (!_handsQuery.TryComp(body, out var handsComp))
            return;

        if (_childQuery.Comp(augment).Parent is not {} partUid || TerminatingOrDeleted(partUid))
            return;

        // the arm's symmetry is the same as the hand
        var part = _partQuery.Comp(partUid);
        var location = part.Symmetry switch
        {
            BodyPartSymmetry.None => HandLocation.Middle,
            BodyPartSymmetry.Left => HandLocation.Left,
            BodyPartSymmetry.Right => HandLocation.Right,
            _ => HandLocation.Middle,
        };

        foreach (var (hand, handLocation) in handsComp.Hands)
        {
            if (handLocation.Location == location)
            {
                SwitchTool(augment, tool, body, hand);
                return;
            }
        }

        // no hand found rip bozo
        _popup.PopupEntity(Loc.GetString("augment-tool-panel-no-hand"), body, body, PopupType.LargeCaution);
    }

    /// <summary>
    /// Switches to a tool using the specified hand.
    /// </summary>
    private void SwitchTool(Entity<AugmentToolPanelComponent> augment, EntityUid? desiredTool, EntityUid body, string hand) // Arcane-Edit: public > private
    {
        if (_hands.GetHeldItem(body, hand) is {} item)
        {
            // if we have a tool that's currently out, deposit it back into the storage
            if (RemComp<AugmentToolPanelActiveItemComponent>(item))
            {
                if (!_storage.PlayerInsertEntityInWorld(augment.Owner, body, item))
                {
                    Log.Error($"Inserting tool {ToPrettyString(item)} back into {ToPrettyString(augment)} failed");
                    // prevent exploits
                    EnsureComp<AugmentToolPanelActiveItemComponent>(item);
                    return;
                }

                if (desiredTool == null) // don't double popup, only show it when deselecting
                    _popup.PopupEntity(Loc.GetString("augment-tool-panel-retracted", ("item", item)), body, body);
            }
            else
            {
                _popup.PopupEntity(Loc.GetString("augment-tool-panel-hand-full"), body, body, PopupType.SmallCaution);
                return;
            }

            // no longer holding a tool, stop drawing power
            _toggle.TryDeactivate(augment.Owner, user: body);
        }

        if (desiredTool is not {} tool)
            return;

        // Arcane-Edit-Start: Recheck storage membership after retracting the previous tool.
        if (!IsStoredTool(augment, tool))
            return;
        // Arcane-Edit-End

        if (!_hands.TryPickup(body, tool, hand))
        {
            _popup.PopupEntity(Loc.GetString("augment-tool-panel-cannot-pick-up"), body, body, PopupType.SmallCaution);
            return;
        }

        EnsureComp<AugmentToolPanelActiveItemComponent>(tool);
        _toggle.TryActivate(augment.Owner, user: body);
        _popup.PopupEntity(Loc.GetString("augment-tool-panel-selected", ("item", tool)), body, body);
    }
}
