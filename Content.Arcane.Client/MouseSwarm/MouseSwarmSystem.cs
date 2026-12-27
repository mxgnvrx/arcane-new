using Content.Arcane.Shared.MouseSwarm;
using Content.Client.Movement.Systems;
using Content.Shared.Movement.Components;

namespace Content.Arcane.Client.MouseSwarm;

public sealed partial class MouseSwarmSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private ClientSpriteMovementSystem _movement = default!;

    private const string LayerPrefix = "mouse-swarm-";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MouseSwarmComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MouseSwarmComponent, AfterAutoHandleStateEvent>(OnHandleState);
        SubscribeLocalEvent<MouseSwarmComponent, ComponentShutdown>(OnShutdown);
        _movement.MovementSpriteUpdated += OnMovementSpriteUpdated;
    }

    public override void Shutdown()
    {
        _movement.MovementSpriteUpdated -= OnMovementSpriteUpdated;
        base.Shutdown();
    }

    private void OnShutdown(Entity<MouseSwarmComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            ClearLayers((ent.Owner, sprite));
    }

    private void ClearLayers(Entity<SpriteComponent> ent)
    {
        for (var i = 0; _sprite.RemoveLayer(ent.AsNullable(), LayerPrefix + i, false); i++) { }
    }

    private void OnStartup(Entity<MouseSwarmComponent> ent, ref ComponentStartup args)
    {
        UpdateLayers(ent);
    }

    private void OnHandleState(Entity<MouseSwarmComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        UpdateLayers(ent);
    }

    private void UpdateLayers(Entity<MouseSwarmComponent> ent)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        var spriteEnt = (ent.Owner, sprite);
        ClearLayers(spriteEnt);
        var moving = TryComp<SpriteMovementComponent>(ent, out var movement) && movement.IsMoving;

        for (var i = 0; i < ent.Comp.Members.Count; i++)
        {
            var member = ent.Comp.Members[i];
            var index = _sprite.AddLayer(spriteEnt, new SpriteSpecifier.Rsi(member.Sprite, member.State));
            _sprite.LayerMapSet(spriteEnt, LayerPrefix + i, index);
            _sprite.LayerSetOffset(spriteEnt, index, member.Offset);
            if (moving && _sprite.TryGetLayer(spriteEnt, index, out var layer, false))
                SetMemberMovement(layer, member, true);
        }
    }

    private void OnMovementSpriteUpdated(EntityUid uid, bool moving)
    {
        if (TryComp<MouseSwarmComponent>(uid, out var swarm))
            UpdateMemberMovement((uid, swarm), moving);
    }

    private void UpdateMemberMovement(Entity<MouseSwarmComponent> ent, bool moving)
    {
        if (ent.Comp.Members.Count == 0 || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        for (var i = 0; i < ent.Comp.Members.Count; i++)
        {
            if (_sprite.TryGetLayer((ent.Owner, sprite), LayerPrefix + i, out var layer, false))
                SetMemberMovement(layer, ent.Comp.Members[i], moving);
        }
    }

    private void SetMemberMovement(SpriteComponent.Layer layer, MouseSwarmMember member, bool moving)
    {
        // Reuse the absorbed mouse's movement animation instead of assuming RSI state names.
        if (moving && member.Prototype is { } id && ProtoMan.TryIndex(id, out var prototype)
            && prototype.TryComp(out SpriteMovementComponent? movement, Factory))
        {
            foreach (var (key, idle) in movement.NoMovementLayers)
            {
                if (idle.State != member.State || !movement.MovementLayers.TryGetValue(key, out var active)
                    || active.State is not { } state || active.RsiPath != null || active.TexturePath != null
                    || layer.ActualRsi?.TryGetState(state, out _) != true)
                    continue;

                _sprite.LayerSetRsiState(layer, state);
                return;
            }
        }

        _sprite.LayerSetRsiState(layer, member.State);
    }
}
