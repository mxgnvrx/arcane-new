using Content.Arcane.Shared.Administration;
using Content.Server._Arcane.Administration;
using Content.Server.Administration.Managers;
using Content.Server.Antag.Components;
using Content.Server.Chemistry.Components;
using Content.Shared._Arcane.Administration;
using Content.Shared.Administration.Components;
using Content.Shared.CombatMode;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Revolutionary;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Arcane.Server.Administration;

/// <summary>
/// Applies punishment bans to controlled bodies and restores only state owned by the punishment.
/// </summary>
public sealed partial class PunishmentRestrictionSystem : EntitySystem
{
    private static readonly TimeSpan ExpirationCheckInterval = TimeSpan.FromSeconds(1);

    [Dependency] private IBanManager _ban = default!;
    [Dependency] private SharedPunishmentRestrictionSystem _restrictions = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private PacificationSystem _pacification = default!;
    [Dependency] private IGameTiming _timing = default!;

    private bool _updatingRestrictions;
    private TimeSpan _nextExpirationCheck;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<PlayerPunishmentBansChangedEvent>(OnPunishmentBansChanged);
        SubscribeLocalEvent<PunishmentRestrictionComponent, ComponentShutdown>(OnRestrictionShutdown);
        SubscribeLocalEvent<PunishmentRestrictionComponent, PunishmentPacifiedShutdownEvent>(OnPacifiedShutdown);
        SubscribeLocalEvent<DisarmProneComponent, ComponentShutdown>(OnDisarmProneShutdown);
        SubscribeLocalEvent<PunishmentRestrictionComponent, PunishmentInteractionAttemptEvent>(OnServerInteractionAttempt);
        SubscribeLocalEvent<PunishmentRestrictionComponent, AttemptConvertRevolutionaryEvent>(OnAttemptConvertRev);
        SubscribeLocalEvent<RestorePunishmentComponentsEvent>(OnRestoreComponents);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_ban.NextPunishmentExpiration is not { } expiration)
            return;
        if (_timing.CurTime < _nextExpirationCheck)
            return;
        _nextExpirationCheck = _timing.CurTime + ExpirationCheckInterval;

        var now = DateTimeOffset.UtcNow;
        if (now >= expiration)
            _ban.ExpirePunishmentBans(now);
    }

    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        SyncRestrictions(args.Entity, args.Player);
    }

    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        if (!TerminatingOrDeleted(args.Entity) && TryComp<PunishmentRestrictionComponent>(args.Entity, out var restriction))
            RemoveRestrictions((args.Entity, restriction));
    }

    private void OnPunishmentBansChanged(ref PlayerPunishmentBansChangedEvent args)
    {
        if (args.Session.AttachedEntity is { } entity)
            SyncRestrictions(entity, args.Session);
    }

    /// <summary>
    /// Reconciles the body's restrictions after session, ban, pardon, or round lifecycle events.
    /// </summary>
    public void SyncRestrictions(EntityUid entity, ICommonSession session)
    {
        if (TerminatingOrDeleted(entity))
            return;

        var dclass = _ban.IsDClassBanned(session);
        var hard = dclass || _ban.IsHardPacifismBanned(session);
        var pacifism = hard || _ban.IsPacifismBanned(session);
        if (!pacifism)
        {
            if (TryComp<PunishmentRestrictionComponent>(entity, out var previous))
                RemoveRestrictions((entity, previous));
            return;
        }

        var restriction = EnsureComp<PunishmentRestrictionComponent>(entity);
        if (hard && !restriction.HardRestricted)
            SaveCombatState(entity, restriction);
        else if (!hard && restriction.HardRestricted)
            RemoveHardRestrictions((entity, restriction));

        restriction.DClassRestricted = dclass;
        restriction.PacifismRestricted = true;
        restriction.HardRestricted = hard;
        EnsureRestrictions((entity, restriction));
        Dirty(entity, restriction);

        if (!hard)
            return;

        foreach (var held in _hands.EnumerateHeld(entity))
        {
            if (_restrictions.IsRestrictedSharedItem(held) || IsRestrictedServerItem(held))
                _hands.TryDrop(entity, held, checkActionBlocker: false);
        }
    }

    private void EnsureRestrictions(Entity<PunishmentRestrictionComponent> ent)
    {
        if (ent.Comp.HardRestricted)
            _combat.SetCombatToggleBlocked<PunishmentRestrictionComponent>(ent.Owner, true);

        if (!EnsureComp<PacifiedComponent>(ent, out var pacified))
        {
            ent.Comp.AppliedPacified = true;
            _pacification.SetExternalCombatOwnership((ent.Owner, pacified));
        }

        if (!ent.Comp.HardRestricted)
            return;

        _pacification.SetCombatRestrictions((ent.Owner, pacified), true, true);
        if (!EnsureComp<DisarmProneComponent>(ent, out _))
            ent.Comp.AppliedDisarmProne = true;
        if (!EnsureComp<AntagImmuneComponent>(ent, out _))
            ent.Comp.AppliedAntagImmune = true;
    }

    private void SaveCombatState(EntityUid entity, PunishmentRestrictionComponent restriction)
    {
        restriction.SavedCombatState = true;
        if (TryComp<PacifiedComponent>(entity, out var pacified))
        {
            restriction.PreviousAllCombat = pacified.DisallowAllCombat;
            restriction.PreviousDisallowDisarm = pacified.DisallowDisarm;
        }

        if (!TryComp<CombatModeComponent>(entity, out var combat))
            return;

        restriction.PreviousCanDisarm = combat.CanDisarm;
        restriction.PreviousCombatMode = combat.IsInCombatMode;
    }

    private void RestoreCombatState(Entity<PunishmentRestrictionComponent> ent)
    {
        if (!ent.Comp.SavedCombatState)
            return;

        if (TryComp<CombatModeComponent>(ent, out var combat))
        {
            _combat.SetCanDisarm(ent, ent.Comp.PreviousCanDisarm, combat);
            _combat.SetInCombatMode(ent, ent.Comp.PreviousCombatMode && !_combat.IsCombatModeSuppressed(ent.Owner), combat);
        }

        ent.Comp.SavedCombatState = false;
    }

    private void RemoveHardRestrictions(Entity<PunishmentRestrictionComponent> ent, bool restoreCombat = true)
    {
        if (!ent.Comp.HardRestricted)
            return;

        var updating = _updatingRestrictions;
        _updatingRestrictions = true;
        try
        {
            if (ent.Comp.AppliedDisarmProne)
                RemComp<DisarmProneComponent>(ent);
            if (ent.Comp.AppliedAntagImmune)
                RemComp<AntagImmuneComponent>(ent);
            ent.Comp.AppliedDisarmProne = false;
            ent.Comp.AppliedAntagImmune = false;

            if (TryComp<PacifiedComponent>(ent, out var pacified))
                _pacification.SetCombatRestrictions((ent.Owner, pacified), ent.Comp.PreviousAllCombat, ent.Comp.PreviousDisallowDisarm);
            _combat.SetCombatToggleBlocked<PunishmentRestrictionComponent>(ent.Owner, false);
            if (restoreCombat)
                RestoreCombatState(ent);
        }
        finally
        {
            _updatingRestrictions = updating;
        }
    }

    private void RemoveRestrictions(Entity<PunishmentRestrictionComponent> ent)
    {
        _updatingRestrictions = true;
        try
        {
            var removePacified = ent.Comp.AppliedPacified && !_pacification.TryPreserveIndependentPacification(ent);
            // Pacified shutdown can reset disarm flags even when default pacifism never changed them.
            if (removePacified && !ent.Comp.SavedCombatState)
                SaveCombatState(ent, ent.Comp);

            RemoveHardRestrictions(ent, restoreCombat: false);
            if (removePacified)
            {
                RemComp<PacifiedComponent>(ent);
            }
            RestoreCombatState(ent);
            RemComp<PunishmentRestrictionComponent>(ent);
        }
        finally
        {
            _updatingRestrictions = false;
        }
    }

    private void OnRestrictionShutdown(Entity<PunishmentRestrictionComponent> ent, ref ComponentShutdown args)
    {
        _combat.SetCombatToggleBlocked<PunishmentRestrictionComponent>(ent.Owner, false);
        ent.Comp.DClassRestricted = false;
        ent.Comp.PacifismRestricted = false;
        ent.Comp.HardRestricted = false;
        ent.Comp.RestoreQueued = false;
    }

    private void OnPacifiedShutdown(Entity<PunishmentRestrictionComponent> ent, ref PunishmentPacifiedShutdownEvent args)
    {
        // A replacement may be body-native; it does not inherit ownership from the removed component.
        ent.Comp.AppliedPacified = false;
        QueueComponentRestore(ent.Owner, false);
    }

    private void OnDisarmProneShutdown(Entity<DisarmProneComponent> ent, ref ComponentShutdown args)
    {
        QueueComponentRestore(ent.Owner, true);
    }

    private void QueueComponentRestore(EntityUid entity, bool requiresHard)
    {
        if (_updatingRestrictions || TerminatingOrDeleted(entity) ||
            !TryComp<PunishmentRestrictionComponent>(entity, out var restriction) ||
            !restriction.PacifismRestricted || requiresHard && !restriction.HardRestricted || restriction.RestoreQueued)
            return;

        // Defer repair until the engine has finished removing the component, within the same event tick.
        restriction.RestoreQueued = true;
        QueueLocalEvent(new RestorePunishmentComponentsEvent(entity));
    }

    private void OnRestoreComponents(RestorePunishmentComponentsEvent args)
    {
        if (TerminatingOrDeleted(args.Entity) || !TryComp<PunishmentRestrictionComponent>(args.Entity, out var restriction))
            return;

        restriction.RestoreQueued = false;
        if (restriction.PacifismRestricted)
            EnsureRestrictions((args.Entity, restriction));
    }

    private bool IsRestrictedServerItem(EntityUid target)
    {
        return HasComp<ChemMasterComponent>(target) || HasComp<ReagentDispenserComponent>(target) ||
            HasComp<SolutionHeaterComponent>(target);
    }

    private void OnServerInteractionAttempt(Entity<PunishmentRestrictionComponent> ent, ref PunishmentInteractionAttemptEvent args)
    {
        if (IsRestrictedServerItem(args.Target))
            args.Cancelled = true;
    }

    private void OnAttemptConvertRev(Entity<PunishmentRestrictionComponent> ent, ref AttemptConvertRevolutionaryEvent args)
    {
        if (ent.Comp.HardRestricted)
            args.Cancelled = true;
    }

    private sealed class RestorePunishmentComponentsEvent(EntityUid entity) : EntityEventArgs
    {
        public readonly EntityUid Entity = entity;
    }
}
