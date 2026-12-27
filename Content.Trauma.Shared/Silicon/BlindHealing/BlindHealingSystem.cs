// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Administration.Logs;
/* // Arcane-Edit-Start
using Content.Shared.Damage.Components;
*/ // Arcane-Edit-End
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Eye.Blinding.Components;
/* // Arcane-Edit-Start
using Content.Shared.Eye.Blinding.Systems;
*/ // Arcane-Edit-End
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Whitelist;
// Arcane-Start
using Content.Medical.Common.Body;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Traumas;
using Content.Shared.Body;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Tiles;
using Content.Trauma.Shared.EntityEffectOnUse;
using Content.Trauma.Shared.ReduceStackSizeOnUse;
// Arcane-End

namespace Content.Trauma.Shared.Silicon.BlindHealing;

public sealed partial class BlindHealingSystem : EntitySystem
{
    /* // Arcane-Edit-Start
    [Dependency] private BlindableSystem _blindable = default!;
    */ // Arcane-Edit-End
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private ISharedAdminLogManager _adminLog = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStackSystem _stack = default!;
    // Arcane-Start
    [Dependency] private BodySystem _body = default!;
    [Dependency] private TraumaSystem _trauma = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private INetManager _net = default!;
    // Arcane-End

    public override void Initialize()
    {
        base.Initialize();

        // Arcane-Edit-Start: Repair takes precedence over the use-in-hand glass shattering effect.
        SubscribeLocalEvent<BlindHealingComponent, UseInHandEvent>(OnUse,
            before: [typeof(EntityEffectOnUseSystem), typeof(ReduceStackSizeOnUseSystem)]);
        // Arcane-Edit-End
        SubscribeLocalEvent<BlindHealingComponent, AfterInteractEvent>(OnInteract, before: [typeof(FloorTileSystem)]); // Arcane-Edit: Unordered > repair first
        SubscribeLocalEvent<BlindHealingComponent, HealingDoAfterEvent>(OnHealingFinished);
    }

    private void OnHealingFinished(Entity<BlindHealingComponent> ent, ref HealingDoAfterEvent args)
    {
        // Arcane-Edit-Start: Repair the same damaged optical organ and spend one glass sheet.
        if (_net.IsClient || args.Cancelled || args.Handled || args.Target is not { } target ||
            EntityManager.IsQueuedForDeletion(ent.Owner) ||
            !CanAttemptRepair(ent, args.User, target) || !TryGetDamagedOptics(target, out var eyes) ||
            GetNetEntity(eyes.Owner) != args.Optics || !TryComp<StackComponent>(ent, out var stack))
            return;

        var str = Loc.GetString("comp-repairable-repair", ("target", target), ("tool", ent));
        if (!_stack.TryUse((ent.Owner, stack), 1) ||
            !_trauma.TryRemoveOrganDamageModifier(eyes.AsNullable(), target, EyesSystem.DirectEyeDamageModifier))
            return;

        args.Handled = true;
        _adminLog.Add(LogType.Healed, $"{args.User:user} repaired {target:target}'s vision");
        _popup.PopupEntity(str, target, args.User);
        // Arcane-Edit-End
    }

    private bool TryHealBlindness(Entity<BlindHealingComponent> ent, EntityUid user, EntityUid target)
    {
        if (!CanAttemptRepair(ent, user, target)) // Arcane-Edit: Inline repair eligibility > CanAttemptRepair
            return false;

        // Arcane-Start: The organ's damage sources are authoritative server state.
        // On both sides reserve the interaction instead of shattering glass when trying to repair.
        if (_net.IsClient || EntityManager.IsQueuedForDeletion(ent.Owner) || !TryGetDamagedOptics(target, out var eyes) ||
            !TryComp<StackComponent>(ent, out var stack) || (!stack.Unlimited && stack.Count <= 0))
            return true;
        // Arcane-End

        var delay = ent.Comp.DoAfterDelay;
        if (user == target)
            delay *= ent.Comp.SelfHealPenalty;
        var args = new DoAfterArgs(
            EntityManager,
            user,
            delay,
            new HealingDoAfterEvent(GetNetEntity(eyes.Owner)), // Arcane-Edit: HealingDoAfterEvent() > HealingDoAfterEvent(GetNetEntity(eyes.Owner))
            ent,
            target: target,
            used: ent)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnWeightlessMove = false,
        };

        // Arcane-Edit-Start
        _doAfter.TryStartDoAfter(args);
        return true;
        // Arcane-Edit-End
    }

    // Arcane-Start
    private bool CanAttemptRepair(Entity<BlindHealingComponent> ent, EntityUid user, EntityUid target)
        => !TerminatingOrDeleted(ent) && !TerminatingOrDeleted(target) &&
            (user != target || ent.Comp.AllowSelfHeal) && _hands.IsHolding(user, ent.Owner) &&
            _whitelist.IsWhitelistPass(ent.Comp.Whitelist, target) &&
            TryComp<BlindableComponent>(target, out var blindable) && blindable.EyeDamage > 0;

    private bool TryGetDamagedOptics(EntityUid target, out Entity<InternalChildOrganComponent> eyes)
    {
        eyes = default;
        if (EntityManager.IsQueuedForDeletion(target) ||
            _body.GetOrgan(target, EyesSystem.EyesCategory) is not { } uid || TerminatingOrDeleted(uid) ||
            EntityManager.IsQueuedForDeletion(uid) ||
            _body.GetBody(uid) != target || !HasComp<EyesComponent>(uid) || !HasComp<InorganicComponent>(uid) ||
            !TryComp<InternalChildOrganComponent>(uid, out var organ) ||
            organ.OrganIntegrity <= 0 || organ.OrganIntegrity >= organ.IntegrityCap ||
            !organ.IntegrityModifiers.TryGetValue((EyesSystem.DirectEyeDamageModifier, target), out var opticalDamage) ||
            opticalDamage <= 0)
            return false;

        eyes = (uid, organ);
        return true;
    }
    // Arcane-End

    private void OnInteract(Entity<BlindHealingComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || args.Target is not { } target || !args.CanReach)
            return;

        args.Handled = TryHealBlindness(ent, args.User, target);
    }

    private void OnUse(Entity<BlindHealingComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = TryHealBlindness(ent, args.User, target: args.User);
    }
}

[Serializable, NetSerializable]
// Arcane-Edit-Start
public sealed partial class HealingDoAfterEvent : DoAfterEvent
{
    public readonly NetEntity Optics;

    public HealingDoAfterEvent(NetEntity optics)
    {
        Optics = optics;
    }

    public override DoAfterEvent Clone() => new HealingDoAfterEvent(Optics);
}
// Arcane-Edit-End
