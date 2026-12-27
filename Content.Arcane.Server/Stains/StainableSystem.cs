using Content.Shared.Forensics.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Forensics.Components;
using Content.Arcane.Shared.Stains;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Arcane.Server.Stains;

public sealed partial class StainableSystem : SharedStainableSystem
{
    private static readonly ProtoId<TagPrototype> DnaSolutionScannable = "DNASolutionScannable";

    [Dependency] private ForensicsSystem _forensics = default!;
    [Dependency] private TagSystem _tag = default!;

    protected override void StainForensics(Entity<StainableComponent> ent, Entity<SolutionComponent> solution)
    {
        _tag.AddTag(ent.Owner, DnaSolutionScannable);
    }

    protected override void WashingForensics(Entity<StainableComponent> ent, Entity<SolutionComponent> solution, EntityUid washingMachine)
    {
        if (!TryComp<ForensicsComponent>(washingMachine, out var forensics))
            return;

        forensics.DNAs.UnionWith(_forensics.GetSolutionsDNA(solution.Comp.Solution));
        Dirty(washingMachine, forensics);
    }
}
