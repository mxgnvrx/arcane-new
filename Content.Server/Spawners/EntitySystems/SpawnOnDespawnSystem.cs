using Content.Server.Spawners.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;

namespace Content.Server.Spawners.EntitySystems;

public sealed partial class SpawnOnDespawnSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SpawnOnDespawnComponent, TimedDespawnEvent>(OnDespawn);
    }

    private void OnDespawn(EntityUid uid, SpawnOnDespawnComponent comp, ref TimedDespawnEvent args)
    {
        if (!TryComp(uid, out TransformComponent? xform))
            return;

        // Arcane-Edit-Start: Let the source validate its lifetime and confirm the actual spawn.
        var attempt = new SpawnOnDespawnAttemptEvent();
        RaiseLocalEvent(uid, ref attempt);
        if (attempt.Cancelled)
            return;

        var spawned = Spawn(comp.Prototype, xform.Coordinates);
        var ev = new SpawnOnDespawnSpawnedEvent(spawned);
        RaiseLocalEvent(uid, ref ev);
        // Arcane-Edit-End
    }

    public void SetPrototype(Entity<SpawnOnDespawnComponent> entity, EntProtoId prototype)
    {
        entity.Comp.Prototype = prototype;
    }
}

// Arcane-Start
/// <summary>
/// Raised on the despawning entity before its configured successor spawns.
/// </summary>
[ByRefEvent]
public record struct SpawnOnDespawnAttemptEvent(bool Cancelled = false);

/// <summary>
/// Raised on the despawning entity after its configured successor has spawned.
/// </summary>
[ByRefEvent]
public readonly record struct SpawnOnDespawnSpawnedEvent(EntityUid Spawned);
// Arcane-End
