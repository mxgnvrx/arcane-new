// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.Blob.Components;
using Content.Shared.Damage;
using Content.Shared.Destructible;
using Content.Shared.Trigger.Components.Effects;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;

using Content.Shared.Damage.Systems; // Arcane

namespace Content.Goobstation.Shared.Blob;

public sealed partial class BlobFactorySystem : EntitySystem
{
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private DamageableSystem _damage = default!; // Arcane
    [Dependency] private EntityQuery<BlobCoreComponent> _coreQuery = default!;
    [Dependency] private EntityQuery<BlobTileComponent> _tileQuery = default!;

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<BlobFactoryComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Blobbernaut is not { } mob || TerminatingOrDeleted(mob))
            return;

        if (!TryComp<BlobbernautComponent>(mob, out var comp))
            return;

        DebugTools.Assert(comp.Factory == ent.Owner, $"{ToPrettyString(mob)} had wrong factory {ToPrettyString(comp.Factory)}, expected {ToPrettyString(ent)}");
        comp.Factory = null;
    }

    public bool ProduceBlobbernaut(Entity<BlobFactoryComponent> ent)
    {
        // Arcane-Edit-Start: Reject pending deletion of the factory or its core.
        if (ent.Comp.HasBlobbernaut || TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent)
            || !_tileQuery.TryComp(ent, out var tile) || tile.Core is not { } coreUid
            || TerminatingOrDeleted(coreUid) || EntityManager.IsQueuedForDeletion(coreUid)
            || !_coreQuery.TryComp(coreUid, out var core))
        // Arcane-Edit-End
            return false;

        var coords = Transform(ent).Coordinates;
        var mob = PredictedSpawnAtPosition(ent.Comp.BlobbernautId, coords);
        ent.Comp.Blobbernaut = mob;
        ent.Comp.HasBlobbernaut = true;
        Dirty(ent);

        var chem = ProtoMan.Index(core.CurrentChem);
        if (TryComp<BlobbernautComponent>(mob, out var comp))
        {
            comp.Factory = ent;
            comp.CurrentChem = core.CurrentChem;
            Dirty(mob, comp);
            // Arcane-Start
            if (chem.BlobbernautDamageModifiers is { } modifiers)
                _damage.SetDamageModifierSetId(mob, modifiers);
            // Arcane-End
        }
        if (TryComp<MeleeWeaponComponent>(mob, out var melee))
        {
            melee.Damage = chem.Damage * 0.8f;
            Dirty(mob, melee);
        }
        return true;
    }

    // Arcane-Start
    /// <summary>
    /// Associates a pod with its core and initializes its smoke with the core's chemistry.
    /// </summary>
    public void InitializePod(Entity<BlobPodComponent> pod, Entity<BlobCoreComponent> core)
    {
        pod.Comp.Core = core;
        FillSmokeGas(pod, core.Comp.CurrentChem);
    }
    // Arcane-End

    private void FillSmokeGas(Entity<BlobPodComponent> ent, ProtoId<BlobChemPrototype> id)
    {
        var chem = ProtoMan.Index(id);
        var blobGas = EnsureComp<SmokeOnTriggerComponent>(ent);
        blobGas.Solution = chem.SmokeSolution; // hopefully nothing ever changes this :D
        Dirty(ent, blobGas);
    }

    [SubscribeLocalEvent]
    private void OnPulse(Entity<BlobFactoryComponent> ent, ref BlobSpecialPulseEvent args)
    {
        // Arcane-Edit-Start: A dismantled factory or dead core cannot produce another pod this tick.
        if (!_tileQuery.TryComp(ent, out var tile) || tile.Core != args.Core.Owner
            || TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent)
            || TerminatingOrDeleted(args.Core) || EntityManager.IsQueuedForDeletion(args.Core))
        // Arcane-Edit-End
            return;

        // forget dead pods
        var oldPodCount = ent.Comp.BlobPods.Count;
        ent.Comp.BlobPods.RemoveAll(b => TerminatingOrDeleted(b) || !_mob.IsAlive(b));
        if (oldPodCount != ent.Comp.BlobPods.Count)
            Dirty(ent);

        if (ent.Comp.BlobPods.Count >= (args.Chem.PodSpawnLimit ?? ent.Comp.SpawnLimit)) // Arcane-Edit: base limit > effective chemistry limit
            return;

        if (ent.Comp.Accumulator < ent.Comp.AccumulateToSpawn)
        {
            ent.Comp.Accumulator++;
            Dirty(ent);
            return;
        }

        var xform = Transform(ent);

        var pod = PredictedSpawnAtPosition(ent.Comp.Pod, xform.Coordinates);
        ent.Comp.BlobPods.Add(pod);
        Dirty(ent);
        var blobPod = EnsureComp<BlobPodComponent>(pod);
        InitializePod((pod, blobPod), args.Core); // Arcane-Edit: inline chemistry initialization > reusable pod initialization

        ent.Comp.Accumulator = 0;
    }
}
