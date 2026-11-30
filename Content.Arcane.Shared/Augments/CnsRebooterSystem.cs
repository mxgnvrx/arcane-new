using Content.Medical.Common.Body;
using Content.Shared.Body;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Robust.Shared.Timing;

namespace Content.Arcane.Shared.Augments;

public sealed partial class CnsRebooterSystem : EntitySystem
{
    [Dependency] private BodySystem _body = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedStaminaSystem _stamina = default!;
    [Dependency] private StatusEffectsSystem _status = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CnsRebooterComponent, OrganEnabledEvent>(OnEnabled);
        SubscribeLocalEvent<CnsRebooterComponent, OrganDisabledEvent>(OnDisabled);
        SubscribeLocalEvent<CnsRebooterUserComponent, StunnedEvent>(OnStunned);
        SubscribeLocalEvent<CnsRebooterUserComponent, KnockedDownEvent>(OnKnockedDown);
        SubscribeLocalEvent<CnsRebooterUserComponent, KnockDownAttemptEvent>(OnKnockdownAttempt);
        SubscribeLocalEvent<CnsRebooterUserComponent, BeforeStatusEffectAddedEvent>(OnBeforeStatus);
        SubscribeLocalEvent<CnsRebooterUserComponent, ModifySlowOnDamageSpeedEvent>(OnModifySlowdown);
    }

    private void OnEnabled(Entity<CnsRebooterComponent> ent, ref OrganEnabledEvent args)
        => SetBodyEnabled(ent, args.Body, true);

    private void OnDisabled(Entity<CnsRebooterComponent> ent, ref OrganDisabledEvent args)
        => SetBodyEnabled(ent, args.Body, false);

    private void SetBodyEnabled(Entity<CnsRebooterComponent> ent, EntityUid body, bool enabled)
    {
        if (_timing.ApplyingState)
            return;

        if (enabled)
        {
            var user = EnsureComp<CnsRebooterUserComponent>(body);
            user.Implant = ent;
            Dirty(body, user);
        }
        else
        {
            ent.Comp.RebootAt = null;
            ent.Comp.ProtectedUntil = null;
            Dirty(ent);
            if (TryComp<CnsRebooterUserComponent>(body, out var user) && user.Implant == ent.Owner)
                RemComp<CnsRebooterUserComponent>(body);
            _movement.RefreshMovementSpeedModifiers(body);
        }
    }

    private void OnStunned(Entity<CnsRebooterUserComponent> ent, ref StunnedEvent args)
    {
        ScheduleReboot(ent);
    }

    private void OnKnockedDown(Entity<CnsRebooterUserComponent> ent, ref KnockedDownEvent args)
    {
        if (TryComp<KnockedDownComponent>(ent, out var knockedDown) && knockedDown.AutoStand)
            ScheduleReboot(ent);
    }

    private void ScheduleReboot(Entity<CnsRebooterUserComponent> ent)
    {
        if (_timing.ApplyingState
            || !TryComp<CnsRebooterComponent>(ent.Comp.Implant, out var implant)
            || implant.RebootAt != null)
            return;

        implant.RebootAt = _timing.CurTime + implant.RebootDelay;
        Dirty(ent.Comp.Implant, implant);
    }

    private bool IsProtected(Entity<CnsRebooterUserComponent> ent)
    {
        return TryComp<CnsRebooterComponent>(ent.Comp.Implant, out var implant)
            && _timing.CurTime < implant.ProtectedUntil;
    }

    private void OnKnockdownAttempt(Entity<CnsRebooterUserComponent> ent, ref KnockDownAttemptEvent args)
    {
        if ((args.AutoStand || args.Drop) && IsProtected(ent))
            args.Cancelled = true;
    }

    private void OnBeforeStatus(Entity<CnsRebooterUserComponent> ent, ref BeforeStatusEffectAddedEvent args)
    {
        if (args.Effect == SharedStunSystem.StunId && IsProtected(ent))
            args.Cancelled = true;
    }

    private void OnModifySlowdown(Entity<CnsRebooterUserComponent> ent, ref ModifySlowOnDamageSpeedEvent args)
    {
        if (IsProtected(ent))
            args.Speed = 1f;
    }

    public override void Update(float frameTime)
    {
        if (_timing.ApplyingState)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CnsRebooterComponent, OrganComponent>();
        while (query.MoveNext(out var uid, out var implant, out var organ))
        {
            if (!HasComp<EnabledOrganComponent>(uid) || _body.GetBody(uid) is not {} body)
                continue;

            if (implant.CooldownUntil is {} readyAt && now >= readyAt)
            {
                implant.CooldownUntil = null;
                Dirty(uid, implant);
                _popup.PopupClient(Loc.GetString("cns-rebooter-ready"), body, body);
            }

            if (implant.ProtectedUntil is {} protectedUntil && now >= protectedUntil)
            {
                implant.ProtectedUntil = null;
                RestoreStamina(body);
                _movement.RefreshMovementSpeedModifiers(body);
                Dirty(uid, implant);
            }

            if (implant.RebootAt is not {} rebootAt || now < rebootAt)
                continue;

            implant.RebootAt = null;
            if (implant.CooldownUntil != null)
            {
                Dirty(uid, implant);
                continue;
            }

            implant.ProtectedUntil = now + implant.ProtectionDuration;
            implant.CooldownUntil = now + implant.Cooldown;
            Dirty(uid, implant);
            _status.TryRemoveStatusEffect(body, SharedStunSystem.StunId);
            _stun.SetKnockdownTime(body, TimeSpan.Zero);
            _stun.SetAutoStand(body, true);
            RestoreStamina(body);
            _movement.RefreshMovementSpeedModifiers(body);
            _popup.PopupClient(Loc.GetString("cns-rebooter-activated"), body, body);
        }
    }

    private void RestoreStamina(EntityUid body)
    {
        if (!TryComp<StaminaComponent>(body, out var stamina))
            return;

        _stamina.ExitStamCrit(body, stamina);
        _stamina.TakeStaminaDamage(body, -stamina.StaminaDamage, stamina, visual: false, ignoreResist: true);
    }
}
