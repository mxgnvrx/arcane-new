using System.Diagnostics.CodeAnalysis;
using Content.Shared._Arcane.Administration;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction.Events;
using Content.Shared.StatusEffect;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;

namespace Content.Shared.CombatMode.Pacification;

public sealed partial class PacificationSystem
{
    private static readonly ProtoId<StatusEffectPrototype> PacifiedStatusEffect = "Pacified";
    [Dependency] private ISerializationManager _serialization = default!;
    // Pax still uses the legacy status owner; remove this dependency when that effect is migrated.
#pragma warning disable CS0618
    [Dependency] private Content.Shared.StatusEffect.StatusEffectsSystem _statusEffects = default!;
#pragma warning restore CS0618

    /// <summary>
    /// Retains a trait that would otherwise be skipped because a temporary source already supplied pacification.
    /// </summary>
    public void PreserveTraitPacification(EntityUid uid, ComponentRegistry components)
    {
        foreach (var entry in components.Values)
        {
            if (entry.Component is not PacifiedComponent definition)
                continue;
            if (!TryComp<PacifiedComponent>(uid, out var live) || GetBodyPacification(uid) != null)
                return;

            var saved = _serialization.CreateCopy(definition, notNullableOverride: true);
            SetExternalCombatOwnership((uid, live));
            RestoreBodyPacification(uid, saved);
            if (!TryComp<PunishmentRestrictionComponent>(uid, out var restriction))
                return;

            restriction.AppliedPacified = false;
            if (definition.DisallowDisarm && restriction.PreviousCanDisarm != null)
                restriction.PreviousCanDisarm = false;
            if (definition.DisallowAllCombat)
                restriction.PreviousCombatMode = false;
            return;
        }
    }

    /// <summary>
    /// Ordinary pacifism rules, also used while a punishment's component is awaiting restoration.
    /// </summary>
    public bool CanShootWhilePacified(EntityUid weapon)
    {
        return HasComp<PacifismAllowedGunComponent>(weapon) ||
            TryComp<BatteryWeaponFireModesComponent>(weapon, out var modes) &&
            modes.FireModes[modes.CurrentFireMode].PacifismAllowedMode;
    }

    public bool CanAttackWhilePacified(EntityUid user, AttackAttemptEvent args, [NotNullWhen(false)] out string? reason)
    {
        reason = null;
        if (args.Disarm || args.Target == null || user == args.Target ||
            args.Weapon != null && args.Weapon.Value.Comp.Damage.GetTotal() == FixedPoint2.Zero)
            return true;

        return PacifiedCanAttack(user, args.Target.Value, out reason);
    }

    public bool CanThrowWhilePacified(EntityUid user, EntityUid item, out string? reason)
    {
        var ev = new AttemptPacifiedThrowEvent(item, user);
        RaiseLocalEvent(item, ref ev);
        reason = ev.CancelReasonMessageId;
        return !ev.Cancelled;
    }

    private PacifiedComponent? GetBodyPacification(EntityUid uid)
    {
        if (!TryComp<PacifiedComponent>(uid, out var pacified) || pacified.PossessionOwnership == PossessionPacificationOwnership.Supplied ||
            TryComp<PunishmentRestrictionComponent>(uid, out var restriction) && restriction.AppliedPacified ||
            _statusEffects.OwnsStatusComponent<PacifiedComponent>(uid, PacifiedStatusEffect.Id))
            return null;

        return pacified;
    }

    /// <summary>
    /// Copies body-native pacification for a transformation, excluding the current session's combat override.
    /// </summary>
    public PacifiedComponent? CopyBodyPacification(EntityUid uid)
    {
        if (GetBodyPacification(uid) is not { } pacified)
            return null;

        var saved = _serialization.CreateCopy(pacified, notNullableOverride: true);
        saved.PossessionOwnership = PossessionPacificationOwnership.None;
        if (TryComp<PunishmentRestrictionComponent>(uid, out var restriction) && restriction.HardRestricted)
        {
            saved.DisallowAllCombat = restriction.PreviousAllCombat;
            saved.DisallowDisarm = restriction.PreviousDisallowDisarm;
        }

        return saved;
    }

    /// <summary>
    /// Suspends only the body's own effect. An overlapping Pax status continues until its own expiry.
    /// </summary>
    public void SuspendBodyPacification(EntityUid uid)
    {
        if (GetBodyPacification(uid) is not { } pacified)
            return;

        var borrowed = pacified.PossessionOwnership == PossessionPacificationOwnership.BorrowedFromBody;
        RemComp(uid, pacified);
        if (borrowed)
        {
            TryApplyPossessionPacification(uid);
            return;
        }

#pragma warning disable CS0618
        if (_statusEffects.HasStatusEffect(uid, PacifiedStatusEffect.Id))
#pragma warning restore CS0618
        {
            EnsureComp<PacifiedComponent>(uid);
            TryPreserveIndependentPacification(uid);
        }
    }

    /// <summary>
    /// Restores the body's own pacification without making it expire with a superimposed ban or drug effect.
    /// </summary>
    public void RestoreBodyPacification(EntityUid uid, PacifiedComponent saved)
    {
        if (TryComp<PacifiedComponent>(uid, out var live) && live.PossessionOwnership != PossessionPacificationOwnership.None)
            saved.PossessionOwnership = PossessionPacificationOwnership.BorrowedFromBody;
        _statusEffects.RelinquishStatusComponent<PacifiedComponent>(uid, PacifiedStatusEffect.Id);
        AddComp(uid, saved, overwrite: true);
        if (!TryComp<PunishmentRestrictionComponent>(uid, out var restriction) || !restriction.HardRestricted)
            return;

        restriction.PreviousAllCombat = saved.DisallowAllCombat;
        restriction.PreviousDisallowDisarm = saved.DisallowDisarm;
        SetCombatRestrictions((uid, saved), true, true);
    }

    /// <summary>
    /// Returns the body's disarm setting underneath a hard punishment.
    /// </summary>
    public bool? GetBodyCanDisarm(EntityUid uid)
    {
        return TryComp<PunishmentRestrictionComponent>(uid, out var restriction) && restriction.HardRestricted
            ? restriction.PreviousCanDisarm
            : _combatSystem.GetCanDisarm(uid);
    }

    /// <summary>
    /// Changes the underlying body setting without lifting an active hard punishment.
    /// </summary>
    public void SetBodyCanDisarm(EntityUid uid, bool? canDisarm, CombatModeComponent? combat = null)
    {
        if (TryComp<PunishmentRestrictionComponent>(uid, out var restriction) && restriction.HardRestricted)
        {
            restriction.PreviousCanDisarm = canDisarm;
            if (canDisarm != null)
                canDisarm = false;
        }
        _combatSystem.SetCanDisarm(uid, canDisarm, combat);
    }

    /// <summary>
    /// Takes cleanup responsibility only if possession is not borrowing a body-native effect.
    /// </summary>
    public bool TryApplyPossessionPacification(EntityUid uid)
    {
        if (GetBodyPacification(uid) is { } body)
        {
            body.PossessionOwnership = PossessionPacificationOwnership.BorrowedFromBody;
            return false;
        }

        _statusEffects.RelinquishStatusComponent<PacifiedComponent>(uid, PacifiedStatusEffect.Id);
        if (TryComp<PunishmentRestrictionComponent>(uid, out var restriction))
            restriction.AppliedPacified = false;
        var pacified = EnsureComp<PacifiedComponent>(uid);
        pacified.PossessionOwnership = PossessionPacificationOwnership.Supplied;
        SetExternalCombatOwnership((uid, pacified));
        return true;
    }

    /// <summary>
    /// Releases the possession effect, handing it back to a live ban or Pax if one still applies.
    /// </summary>
    public void ReleasePossessionPacification(EntityUid uid)
    {
        if (!TryComp<PacifiedComponent>(uid, out var pacified) || pacified.PossessionOwnership == PossessionPacificationOwnership.None)
            return;

        var ownership = pacified.PossessionOwnership;
        pacified.PossessionOwnership = PossessionPacificationOwnership.None;
        if (ownership != PossessionPacificationOwnership.Supplied)
            return;

        if (TryComp<PunishmentRestrictionComponent>(uid, out var restriction) && restriction.PacifismRestricted)
            restriction.AppliedPacified = true;
        else if (!TryPreserveIndependentPacification(uid))
            RemComp(uid, pacified);
    }

    /// <summary>
    /// Keeps independent Pax pacification and hands subsequent component cleanup to its status owner.
    /// </summary>
    public bool TryPreserveIndependentPacification(EntityUid uid)
    {
        // Pax still applies the legacy GenericStatusEffect key; query its owner until that effect is migrated.
#pragma warning disable CS0618
        if (!_statusEffects.TryAdoptStatusComponent<PacifiedComponent>(uid, PacifiedStatusEffect.Id))
            return false;
#pragma warning restore CS0618
        // The adopted default Pax component did not disable combat/disarm controls itself.
        // Its eventual shutdown must leave controls owned by other effects alone.
        SetExternalCombatOwnership((uid, Comp<PacifiedComponent>(uid)));
        return true;
    }

    /// <summary>
    /// The punishment owner restores combat flags; replicate this before any later Pax adoption/removal.
    /// </summary>
    public void SetExternalCombatOwnership(Entity<PacifiedComponent> ent)
    {
        ent.Comp.PreserveCombatFlagsOnShutdown = true;
        Dirty(ent);
    }

    private void NotifyPunishmentPacifiedShutdown(EntityUid uid)
    {
        if (!TryComp<PunishmentRestrictionComponent>(uid, out var restriction) || !restriction.PacifismRestricted)
            return;

        var ev = new PunishmentPacifiedShutdownEvent();
        RaiseLocalEvent(uid, ref ev);
    }

    /// <summary>
    /// Changes combat restrictions on an existing pacified body through its owning system.
    /// </summary>
    public void SetCombatRestrictions(Entity<PacifiedComponent> ent, bool disallowAllCombat, bool disallowDisarm)
    {
        ent.Comp.DisallowAllCombat = disallowAllCombat;
        ent.Comp.DisallowDisarm = disallowDisarm;
        Dirty(ent);
        _combatSystem.SetCombatToggleBlocked<PacifiedComponent>(ent.Owner, disallowAllCombat);

        if (!TryComp<CombatModeComponent>(ent, out var combat))
            return;

        if (disallowDisarm && combat.CanDisarm != null)
            _combatSystem.SetCanDisarm(ent, false, combat);
    }
}
