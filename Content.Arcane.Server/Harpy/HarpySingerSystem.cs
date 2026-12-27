// SPDX-FileCopyrightText: 2024 Aidenkrz <aiden@djkraz.com>
// SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
// SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
// SPDX-FileCopyrightText: 2025 JohnOakman <sremy2012@hotmail.fr>
// SPDX-FileCopyrightText: 2025 Piras314 <p1r4s@proton.me>
// SPDX-FileCopyrightText: 2025 deltanedas <39013340+deltanedas@users.noreply.github.com>
// SPDX-FileCopyrightText: 2025 deltanedas <@deltanedas:kde.org>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Arcane.Shared.Harpy;
using Content.Server.Instruments;
using Content.Shared.Actions;
using Content.Shared.ActionBlocker;
using Content.Shared.Bed.Sleep;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.ForceSay;
using Content.Shared.FixedPoint;
using Content.Shared.Instruments;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Mobs;
using Content.Shared.Popups;
using Content.Shared.Speech.Components;
using Content.Shared.Speech.Muting;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Content.Shared.Zombies;
using Content.Trauma.Shared.Silicon.Death;
using Robust.Shared.Prototypes;

namespace Content.Arcane.Server.Harpy;

public sealed partial class HarpySingerSystem : EntitySystem
{
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    [SubscribeLocalEvent]
    private void OnStartup(EntityUid uid, HarpySingerComponent component, ComponentStartup args)
    {
        _actionsSystem.AddAction(uid, ref component.MidiAction, component.MidiActionId?.Id);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(EntityUid uid, HarpySingerComponent component, ComponentShutdown args)
    {
        _actionsSystem.RemoveAction(uid, component.MidiAction);
    }

    [SubscribeLocalEvent]
    private void OnEquip(GotEquippedEvent args)
    {
        // Check if an item that makes the singer mumble is equipped to their face
        // (not their pockets!). As of writing, this should just be the muzzle.
        if (HasComp<MumbleAccentComponent>(args.Equipment) && args.Slot == "mask")
        {
            CloseMidiUi(args.EquipTarget);
        }
    }

    [SubscribeLocalEvent]
    private void OnMobStateChangedEvent(EntityUid uid, InstrumentComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState is MobState.Critical or MobState.Dead)
            CloseMidiUi(args.Target);
    }

    [SubscribeLocalEvent]
    private void OnPowerDrained(Entity<HarpySingerComponent> ent, ref SiliconChargeDeathEvent args)
    {
        CloseMidiUi(ent.Owner);
    }

    [SubscribeLocalEvent]
    private void OnZombified(ref EntityZombifiedEvent args)
    {
        CloseMidiUi(args.Target);
    }

    [SubscribeLocalEvent]
    private void OnStunned(EntityUid uid, InstrumentComponent component, ref StunnedEvent args)
    {
        CloseMidiUi(uid);
    }

    [SubscribeLocalEvent]
    private void OnSleep(EntityUid uid, InstrumentComponent component, ref SleepStateChangedEvent args)
    {
        if (args.FellAsleep)
            CloseMidiUi(uid);
    }

    [SubscribeLocalEvent]
    private void OnMuted(Entity<MutedStatusEffectComponent> ent, ref StatusEffectAppliedEvent args)
    {
        if (HasComp<HarpySingerComponent>(args.Target) &&
            _ui.IsUiOpen(args.Target, InstrumentUiKey.Key, args.Target) &&
            !_blocker.CanSpeak(args.Target))
            CloseMidiUi(args.Target);
    }

    /// <summary>
    /// Uses the same configured damage threshold as force speech so that singing interruption
    /// remains consistent with the existing force-speech behavior.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnBeforeDamageChanged(EntityUid uid, HarpySingerComponent component, BeforeDamageChangedEvent args)
    {
        if (!component.ShutUpDamageThreshold.HasValue || !args.Damage.AnyPositive())
            return;

        var totalApplicableDamage = FixedPoint2.Zero;
        foreach (var (_, value) in args.Damage.GetDamagePerGroup(_prototype))
            totalApplicableDamage += value;

        if (totalApplicableDamage >= component.ShutUpDamageThreshold)
            CloseMidiUi(uid);
    }

    private void CloseMidiUi(EntityUid uid) => _ui.CloseUi(uid, InstrumentUiKey.Key, uid);

    private bool CanSing(EntityUid uid)
    {
        if (!_blocker.CanSpeak(uid) || HasComp<ZombieComponent>(uid) ||
            TryComp<SiliconDownOnDeadComponent>(uid, out var power) && power.Dead)
            return false;

        return !_inventorySystem.TryGetSlotEntity(uid, "mask", out var mask) ||
               !HasComp<MumbleAccentComponent>(mask);
    }

    [SubscribeLocalEvent]
    private void OnBoundUIClosed(EntityUid uid, HarpySingerComponent component, BoundUIClosedEvent args)
    {
        if (args.UiKey is not InstrumentUiKey.Key || args.Actor != uid)
            return;

        TryComp(uid, out AppearanceComponent? appearance);
        _appearance.SetData(uid, HarpyVisualLayers.Singing, SingingVisualLayer.False, appearance);
    }

    [SubscribeLocalEvent(before: [typeof(InstrumentSystem)])]
    private void OnBoundUIOpened(EntityUid uid, HarpySingerComponent component, BoundUIOpenedEvent args)
    {
        if (args.UiKey is not InstrumentUiKey.Key)
            return;

        if (args.Actor != uid || !CanSing(uid))
        {
            _ui.CloseUi(uid, args.UiKey, args.Actor);
            if (args.Actor == uid)
                _popupSystem.PopupEntity(Loc.GetString("no-sing-while-no-speak"), uid, uid, PopupType.Medium);
            return;
        }

        TryComp(uid, out AppearanceComponent? appearance);
        _appearance.SetData(uid, HarpyVisualLayers.Singing, SingingVisualLayer.True, appearance);
    }
}
