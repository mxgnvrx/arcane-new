using Content.Medical.Shared.Surgery;
using Content.Medical.Shared.Surgery.Steps;
using Content.Shared.Buckle.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Arcane.Shared.Surgery;

/// <summary>
/// Applies Arcane's deterministic surface and self-surgery timing policy.
/// </summary>
public sealed partial class SurgeryTimingSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;

    private const float FloorSpeedModifier = 0.5f;

    [SubscribeLocalEvent]
    private void OnTimingModifiers(Entity<SurgeryStepComponent> ent, ref SurgeryTimingModifiersEvent args)
    {
        args.SurfaceSpeedModifier ??= GetSurfaceSpeed(args.Patient);

        if (args.User == args.Patient &&
            HasComp<ArcaneRoboticSelfOperableStepComponent>(ent.Owner) &&
            HasComp<ArcaneRoboticSurgeryPartComponent>(args.Part))
        {
            args.IgnoreSelfSpeedPenalty = true;
        }
    }

    private float GetSurfaceSpeed(EntityUid patient)
    {
        if (TryComp<BuckleComponent>(patient, out var buckle) && buckle.BuckledTo is { } strap)
            return GetSupportedSpeed(strap) ?? FloorSpeedModifier;

        var xform = Transform(patient);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return FloorSpeedModifier;

        var tile = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);
        var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
        float? best = null;
        while (anchored.MoveNext(out var candidate))
        {
            if (candidate is { } surface && GetSupportedSpeed(surface) is { } speed)
                best = MathF.Max(best ?? speed, speed);
        }

        return best ?? FloorSpeedModifier;
    }

    private float? GetSupportedSpeed(EntityUid surface)
    {
        if (!TryComp<ArcaneSurgerySurfaceComponent>(surface, out var support))
            return null;

        if (support.UseOperatingTableSpeed && TryComp<OperatingTableComponent>(surface, out var operating))
            return operating.SpeedModifier;

        return support.SpeedModifier;
    }
}
