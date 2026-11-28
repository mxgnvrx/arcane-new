using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Conditions;
using Content.Medical.Shared.Surgery.Steps;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;

namespace Content.Arcane.Shared.Surgery;

/// <summary>
/// Applies the same engineering-tool validation in the surgery window and at step execution.
/// </summary>
public sealed partial class RoboticSurgerySystem : EntitySystem
{
    [Dependency] private SharedToolSystem _tools = default!;

    [SubscribeLocalEvent]
    private void OnEngineeringAccess(Entity<ArcaneRoboticSurgeryConditionComponent> ent, ref SurgeryValidEvent args)
    {
        if (!HasComp<ArcaneRoboticSurgeryPartComponent>(args.Part) ||
            ent.Comp.RequiresUnscrewedShell && !HasComp<ArcaneRoboticShellUnscrewedComponent>(args.Part))
        {
            args.Cancelled = true;
        }
    }

    [SubscribeLocalEvent]
    private void OnEngineeringStep(Entity<ArcaneEngineeringSurgeryStepComponent> ent, ref SurgeryCanPerformStepEvent args)
    {
        if (args.IsInvalid)
            return;

        if (!_tools.HasQuality(args.Tool, ent.Comp.Quality))
        {
            args.Invalid = StepInvalidReason.MissingTool;
            var quality = ProtoMan.Index(ent.Comp.Quality);
            args.Popup = Loc.GetString("arcane-surgery-engineering-tool-required", ("tool", Loc.GetString(quality.Name)));
            return;
        }

        if (ent.Comp.RequireActiveTool && (!TryComp<ItemToggleComponent>(args.Tool, out var toggle) || !toggle.Activated))
        {
            args.Invalid = StepInvalidReason.ToolInvalid;
            args.Popup = Loc.GetString("surgery-tool-turn-on");
        }
    }
}
