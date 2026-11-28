using Content.Arcane.Shared.Surgery;
using Content.Medical.Common.Body;
using Content.Medical.Common.CCVar;
using Content.Medical.Common.Targeting;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Conditions;
using Content.Medical.Shared.Targeting;
using Content.Shared.ActionBlocker;
using Content.Shared.Body;
using Content.Shared.Buckle;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Radio.EntitySystems;
using Content.Shared.Repairable;
using Content.Shared.Wires;
using Robust.Shared.Configuration;

namespace Content.Arcane.Server.Surgery;

/// <summary>
/// Routes a world click to the current step of a chart-selected procedure.
/// The Medical surgery system owns step validation, timing and effects.
/// </summary>
public sealed partial class ArcaneSurgeryWorldSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private BodySystem _body = default!;
    [Dependency] private IConfigurationManager _configuration = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTargetingSystem _targeting = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private SurgerySystem _surgery = default!;

    public override void Initialize()
    {
        Subs.BuiEvents<SurgeryTargetComponent>(SurgeryUIKey.Key, subs =>
        {
            subs.Event<ArcaneSurgeryPlanBuiMsg>(OnPlan);
            subs.Event<BoundUIClosedEvent>(OnClosed);
        });

        SubscribeLocalEvent<SurgeryTargetComponent, InteractUsingEvent>(
            OnInteractUsing, after: [typeof(SharedWiresSystem)], before: [typeof(RepairableSystem), typeof(EncryptionKeySystem)]);
        SubscribeLocalEvent<SurgeryTargetComponent, InteractHandEvent>(OnInteractHand, before: [typeof(SharedBuckleSystem)]);
    }

    private void OnPlan(Entity<SurgeryTargetComponent> patient, ref ArcaneSurgeryPlanBuiMsg message)
    {
        var surgeon = message.Actor;
        if (!CanUseChart(patient, surgeon))
            return;

        if (message.Part == NetEntity.Invalid && message.Surgery == null)
        {
            ClearPlan(patient, surgeon);
            return;
        }

        if (!TryGetEntity(message.Part, out var part) || part is not { } selected ||
            !TryComp(selected, out BodyPartComponent? bodyPart) || _body.GetBody(selected) != patient.Owner)
            return;

        var operation = message.Surgery;
        TargetBodyPart? target;
        if (operation is { } id)
        {
            if (!IsAvailable(patient, selected, surgeon, id, out var procedure))
                return;
            target = GetTarget(bodyPart, procedure);
        }
        else
        {
            target = ToTarget(bodyPart.PartType, bodyPart.Symmetry);
        }

        if (target is { } hudPart)
            _targeting.SetTarget(surgeon, hudPart);

        var plan = EnsureComp<ArcaneSurgeryPlanComponent>(surgeon);
        if (plan.Patient == patient.Owner && plan.Part == selected && plan.Surgery == operation)
            return;

        plan.Patient = patient.Owner;
        plan.Part = selected;
        plan.Surgery = operation;
        Dirty(surgeon, plan);
    }

    private void OnClosed(Entity<SurgeryTargetComponent> patient, ref BoundUIClosedEvent args)
        => ClearPlan(patient, args.Actor);

    private void ClearPlan(EntityUid patient, EntityUid surgeon)
    {
        if (TryComp(surgeon, out ArcaneSurgeryPlanComponent? plan) && plan.Patient == patient)
            RemComp<ArcaneSurgeryPlanComponent>(surgeon);
    }

    private void OnInteractUsing(EntityUid uid, SurgeryTargetComponent component, InteractUsingEvent args)
    {
        if (!args.Handled && TryStartPlannedStep(uid, args.User, args.Used))
            args.Handled = true;
    }

    private void OnInteractHand(EntityUid uid, SurgeryTargetComponent component, InteractHandEvent args)
    {
        if (!args.Handled && TryStartPlannedStep(uid, args.User, args.User))
            args.Handled = true;
    }

    private bool TryStartPlannedStep(EntityUid patient, EntityUid surgeon, EntityUid used)
    {
        if (!TryComp(surgeon, out ArcaneSurgeryPlanComponent? plan) || plan.Patient != patient ||
            plan.Part is not { } part ||
            _hands.GetActiveItemOrSelf(surgeon) != used ||
            !CanUseChart(patient, surgeon) || _body.GetBody(part) != patient ||
            !TryComp(part, out BodyPartComponent? bodyPart) ||
            (used != surgeon && !_actionBlocker.CanUseHeldEntity(surgeon, used)))
            return false;

        EntityUid? procedure = null;
        if (plan.Surgery is { } id)
        {
            if (!IsAvailable(patient, part, surgeon, id, out var operation))
                return false;
            procedure = operation;
        }

        // Never operate on a superseded part if the regular HUD switched before the chart
        // got a chance to send the corresponding plan change.
        var selectedTarget = procedure is { } selected
            ? GetTarget(bodyPart, selected)
            : ToTarget(bodyPart.PartType, bodyPart.Symmetry);
        if (selectedTarget is { } expected &&
            TryComp(surgeon, out TargetingComponent? targeting) &&
            _body.ConvertTargetBodyPart(targeting.Target) != _body.ConvertTargetBodyPart(expected))
            return false;

        if (procedure is { } chosen)
            return GetStep(patient, part, surgeon, chosen) is { } planned &&
                _surgery.TryDoSurgeryStep(patient, part, surgeon, planned.Procedure, planned.Step, out _);

        // A part-only selection can share an unambiguous prerequisite. Never pick
        // between distinct effects (or take the empty-hand interaction without a plan).
        if (used == surgeon)
            return false;

        (EntProtoId Procedure, EntProtoId Step)? unique = null;
        foreach (var candidate in _surgery.AllSurgeries)
        {
            if (!IsAvailable(patient, part, surgeon, candidate, out var possible) ||
                HasComp<SurgeryPartRemovedConditionComponent>(possible) ||
                GetStep(patient, part, surgeon, possible) is not { } next ||
                _surgery.GetSingleton(next.Step) is not { } step ||
                !_surgery.CanPerformStepWithHeld(surgeon, patient, part, step, false, out _))
                continue;

            if (unique != null && unique != next)
            {
                _popup.PopupEntity(Loc.GetString("arcane-surgery-world-select-procedure"), patient, surgeon);
                return true;
            }

            unique = next;
        }

        return unique is { } only &&
            _surgery.TryDoSurgeryStep(patient, part, surgeon, only.Procedure, only.Step, out _);
    }

    private (EntProtoId Procedure, EntProtoId Step)? GetStep(EntityUid patient, EntityUid part, EntityUid surgeon, EntityUid operation)
    {
        if (_surgery.GetNextStep(patient, part, operation, surgeon) is not { } next ||
            Prototype(next.Surgery.Owner) is not { } owner)
            return null;

        // Negative indices encode "ignore prerequisites" in Medical's existing step query.
        var index = next.Step < 0 ? -next.Step - 1 : next.Step;
        return (new EntProtoId(owner.ID), next.Surgery.Comp.Steps[index]);
    }

    private bool CanUseChart(EntityUid patient, EntityUid surgeon)
        => _ui.IsUiOpen(patient, SurgeryUIKey.Key, surgeon) &&
            (surgeon != patient || _configuration.GetCVar(SurgeryCVars.CanOperateOnSelf)) &&
            _actionBlocker.CanInteract(surgeon, patient) &&
            _interaction.InRangeUnobstructed(surgeon, patient);

    private bool IsAvailable(EntityUid patient, EntityUid part, EntityUid surgeon, EntProtoId id, out EntityUid procedure)
    {
        procedure = default;
        if (_surgery.GetSingleton(id) is not { } operation || !HasComp<SurgeryComponent>(operation))
            return false;

        var check = new SurgeryValidEvent(patient, part, surgeon);
        RaiseLocalEvent(operation, ref check);
        procedure = operation;
        return !check.Cancelled;
    }

    private TargetBodyPart? GetTarget(BodyPartComponent bodyPart, EntityUid procedure)
        => TryComp(procedure, out SurgeryPartRemovedConditionComponent? missing)
            ? missing.Category.Id switch
            {
                "Torso" => TargetBodyPart.Chest,
                "Head" => TargetBodyPart.Head,
                "Tail" => TargetBodyPart.Tail,
                "Wings" => TargetBodyPart.Wings,
                "ArmLeft" => TargetBodyPart.LeftArm,
                "ArmRight" => TargetBodyPart.RightArm,
                "HandLeft" => TargetBodyPart.LeftHand,
                "HandRight" => TargetBodyPart.RightHand,
                "LegLeft" => TargetBodyPart.LeftLeg,
                "LegRight" => TargetBodyPart.RightLeg,
                "FootLeft" => TargetBodyPart.LeftFoot,
                "FootRight" => TargetBodyPart.RightFoot,
                _ => null,
            }
            : ToTarget(bodyPart.PartType, bodyPart.Symmetry);

    private static TargetBodyPart? ToTarget(BodyPartType type, BodyPartSymmetry side) => (type, side) switch
    {
        (BodyPartType.Head, _) => TargetBodyPart.Head,
        (BodyPartType.Torso, _) => TargetBodyPart.Chest,
        (BodyPartType.Tail, _) => TargetBodyPart.Tail,
        (BodyPartType.Wings, _) => TargetBodyPart.Wings,
        (BodyPartType.Arm, BodyPartSymmetry.Left) => TargetBodyPart.LeftArm,
        (BodyPartType.Arm, BodyPartSymmetry.Right) => TargetBodyPart.RightArm,
        (BodyPartType.Hand, BodyPartSymmetry.Left) => TargetBodyPart.LeftHand,
        (BodyPartType.Hand, BodyPartSymmetry.Right) => TargetBodyPart.RightHand,
        (BodyPartType.Leg, BodyPartSymmetry.Left) => TargetBodyPart.LeftLeg,
        (BodyPartType.Leg, BodyPartSymmetry.Right) => TargetBodyPart.RightLeg,
        (BodyPartType.Foot, BodyPartSymmetry.Left) => TargetBodyPart.LeftFoot,
        (BodyPartType.Foot, BodyPartSymmetry.Right) => TargetBodyPart.RightFoot,
        _ => null,
    };
}
