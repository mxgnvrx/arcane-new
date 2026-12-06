using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Timing;

namespace Content.Arcane.Shared.Flight;

[Serializable, NetSerializable]
public enum MiliraWingPose : byte
{
    Folded,
    Opening,
    Open,
    Flying,
}

public sealed partial class ToggleMiliraWingsEvent : InstantActionEvent { }

[Serializable, NetSerializable]
public sealed partial class MiliraWingOpeningDoAfterEvent : SimpleDoAfterEvent { }

public abstract partial class SharedFlightSystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private IGameTiming _timing = default!;

    [SubscribeLocalEvent]
    private void OnToggleMiliraWings(EntityUid uid, FlightComponent component, ToggleMiliraWingsEvent args)
    {
        if (!_net.IsServer || args.Handled || component.ToggleMiliraWingsAction == null || component.On ||
            !CanUseMiliraWings(uid))
            return;

        if (component.MiliraWingOpening is { } opening)
        {
            _doAfter.Cancel(opening);
            args.Handled = true;
            return;
        }

        if (component.MiliraWingPose == MiliraWingPose.Open)
        {
            SetMiliraWingsHeldOpen(component, false);
            SetMiliraWingPose(uid, component, MiliraWingPose.Folded);
            args.Handled = true;
            return;
        }

        args.Handled = TryStartMiliraWingOpening(uid, component, holdOpen: true);
    }

    private bool TryToggleMiliraFlight(EntityUid uid, FlightComponent component)
    {
        if (component.On)
        {
            ToggleActive(uid, false, component);
            return true;
        }

        if (!CanUseMiliraWings(uid))
            return false;

        if (component.MiliraWingOpening != null)
        {
            // Keep the original deadline instead of starting a second action.
            component.MiliraTakeoffQueued = true;
            return true;
        }

        if (component.MiliraWingPose == MiliraWingPose.Open)
        {
            ToggleActive(uid, true, component);
            return true;
        }

        return TryStartMiliraWingOpening(uid, component, holdOpen: false);
    }

    private bool CanUseMiliraWings(EntityUid uid) => CanFly(uid) && _actionBlocker.CanInteract(uid, null);

    private bool TryStartMiliraWingOpening(EntityUid uid, FlightComponent component, bool holdOpen)
    {
        var opening = new DoAfterArgs(
            EntityManager,
            uid,
            TimeSpan.FromSeconds(component.ActivationDelay),
            new MiliraWingOpeningDoAfterEvent(),
            uid)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
        };
        if (!_doAfter.TryStartDoAfter(opening, out DoAfterId? id))
            return false;

        component.MiliraWingOpening = id;
        component.MiliraWingOpeningStarted = _timing.CurTime;
        component.ActivationPending = true;
        component.MiliraTakeoffQueued = !holdOpen;
        SetMiliraWingsHeldOpen(component, holdOpen);
        SetMiliraWingPose(uid, component, MiliraWingPose.Opening);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnMiliraWingOpeningComplete(EntityUid uid, FlightComponent component, ref MiliraWingOpeningDoAfterEvent args)
    {
        if (!_net.IsServer || component.MiliraWingOpening != args.DoAfter.Id)
            return;

        var takeoff = component.MiliraTakeoffQueued;
        component.MiliraWingOpening = null;
        component.ActivationPending = false;
        component.MiliraTakeoffQueued = false;
        if (!args.Cancelled && takeoff && CanUseMiliraWings(uid))
        {
            ToggleActive(uid, true, component);
            return;
        }

        var stayOpen = !args.Cancelled && component.HoldMiliraWingsOpen;
        SetMiliraWingsHeldOpen(component, stayOpen);
        SetMiliraWingPose(uid, component, stayOpen ? MiliraWingPose.Open : MiliraWingPose.Folded);
    }

    private void SetMiliraWingsHeldOpen(FlightComponent component, bool open)
    {
        component.HoldMiliraWingsOpen = open;
        _actionsSystem.SetToggled(component.ToggleMiliraWingsActionEntity, open);
    }

    private void SetMiliraWingPose(EntityUid uid, FlightComponent component, MiliraWingPose pose)
    {
        if (component.MiliraWingPose == pose)
            return;

        var wasFolded = component.MiliraWingPose == MiliraWingPose.Folded;
        component.MiliraWingPose = pose;
        if (component.OpenWingsEffect is { } effect && wasFolded != (pose == MiliraWingPose.Folded))
        {
            if (pose == MiliraWingPose.Folded)
                _statusEffects.TryRemoveStatusEffect(uid, effect);
            else
                _statusEffects.TrySetStatusEffectDuration(uid, effect);
        }
        Dirty(uid, component);
    }

    private void ShutdownMiliraWings(EntityUid uid, FlightComponent component)
    {
        var opening = component.MiliraWingOpening;
        component.MiliraWingOpening = null;
        component.MiliraTakeoffQueued = false;
        component.HoldMiliraWingsOpen = false;
        _actionsSystem.RemoveAction(uid, component.ToggleMiliraWingsActionEntity);
        if (TerminatingOrDeleted(uid))
            return;

        _doAfter.Cancel(opening);
        SetMiliraWingPose(uid, component, MiliraWingPose.Folded);
    }
}
