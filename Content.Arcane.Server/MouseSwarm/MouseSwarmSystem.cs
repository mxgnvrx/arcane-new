using System.Linq;
using Content.Arcane.Shared.MouseSwarm;
using Content.Medical.Common.Body;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Damage;
using Content.Medical.Shared.Traumas;
using Content.Medical.Shared.Wounds;
using Content.Server.Destructible;
using Content.Server.Popups;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Arcane.Server.MouseSwarm;

public sealed partial class MouseSwarmSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private BodySystem _body = default!;
    [Dependency] private WoundSystem _wounds = default!;
    [Dependency] private TraumaSystem _trauma = default!;
    [Dependency] private BloodstreamSystem _bloodstream = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;

    private readonly List<(EntProtoId Proto, EntityUid Host, MapCoordinates Coords, EntityUid? Map)> _pendingDrops = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MouseSwarmComponent, DamageChangedEvent>(OnDamageChanged,
            before: [typeof(MobThresholdSystem), typeof(DestructibleSystem)]);
        SubscribeLocalEvent<BodyPartComponent, DamageDealtEvent>(OnPartDamageDealt,
            before: [typeof(WoundSystem), typeof(PartDamageSystem)], after: [typeof(DamageableSystem)]);
        SubscribeLocalEvent<MouseSwarmComponent, MouseSwarmActionEvent>(OnSwarm);
        SubscribeLocalEvent<MouseSwarmComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _pendingDrops.Clear());
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pendingDrops.Count == 0)
            return;

        foreach (var (proto, host, coords, map) in _pendingDrops)
        {
            EntityUid dropped;
            if (!TerminatingOrDeleted(host) && !EntityManager.IsQueuedForDeletion(host)
                && TryGetLiveMap(_transform.GetMapCoordinates(host).MapId, out _))
                dropped = SpawnNextToOrDrop(proto, host);
            else if (TryGetLiveMap(coords.MapId, out var savedMap) && savedMap == map)
                dropped = Spawn(proto, coords);
            else
                continue; // The original map may have been deleted before this deferred drop.

            _mobState.ChangeMobState(dropped, MobState.Dead);
        }

        _pendingDrops.Clear();
    }

    private bool TryGetLiveMap(MapId id, out EntityUid map)
    {
        map = _map.GetMapOrInvalid(id);
        return map != EntityUid.Invalid && !TerminatingOrDeleted(map) && !EntityManager.IsQueuedForDeletion(map);
    }

    private void OnPartDamageDealt(Entity<BodyPartComponent> part, ref DamageDealtEvent args)
    {
        if (_body.GetBody(part) is not { } body || !TryComp<MouseSwarmComponent>(body, out var swarm)
            || swarm.Members.Count == 0 || !args.ModifiedDamage.AnyPositive()
            || !TryComp<DamageableComponent>(body, out var damageable))
            return;

        if (!TryLoseMembers((body, swarm), damageable))
            return;

        // The injury belongs to the lost mouse, not its replacement. Copy the event's
        // damage so other hits using the same specifier still create wounds normally.
        args.Damage = new DamageSpecifier(args.Damage)
        {
            Flags = args.Damage.Flags | DamageSpecifier.DamageFlags.NoWounds | DamageSpecifier.DamageFlags.NoBleeding,
        };
    }

    private void OnDamageChanged(Entity<MouseSwarmComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased && !HasComp<BodyComponent>(ent))
            TryLoseMembers(ent, args.Damageable);
    }

    /// <summary>
    /// Removes members for this hit and returns whether a fresh mouse replaces the injured one.
    /// </summary>
    private bool TryLoseMembers(Entity<MouseSwarmComponent> ent, DamageableComponent damageable)
    {
        if (TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent)
            || ent.Comp.Members.Count == 0
            || !_mobState.IsAlive(ent)
            || !TryComp<MobThresholdsComponent>(ent, out var thresholds))
            return false;

        if (!_thresholds.TryGetThresholdForState(ent, MobState.Critical, out var limit, thresholds)
            && !_thresholds.TryGetThresholdForState(ent, MobState.Dead, out limit, thresholds))
            return false;

        if (limit.Value <= 0)
            return false;

        var vital = _thresholds.CheckVitalDamage((ent.Owner, damageable));
        if (vital < limit.Value)
            return false;

        var killed = (int) MathF.Floor((vital / limit.Value).Float());
        var overflow = killed > ent.Comp.Members.Count;
        killed = Math.Min(killed, ent.Comp.Members.Count);

        var coords = _transform.GetMapCoordinates(ent);
        _map.TryGetMap(coords.MapId, out var map);
        for (var i = 0; i < killed; i++)
        {
            var member = ent.Comp.Members[^1];
            ent.Comp.Members.RemoveAt(ent.Comp.Members.Count - 1);

            if (member.Prototype is { } proto)
                _pendingDrops.Add((proto, ent.Owner, coords, map));
        }
        Dirty(ent);

        if (TryComp<MeleeWeaponComponent>(ent, out var melee))
        {
            melee.Damage -= ent.Comp.DamagePerMember * (float) killed;
            Dirty(ent, melee);
        }

        if (!overflow)
            ResetInjuries(ent, damageable);

        _popup.PopupEntity(Loc.GetString("mouse-swarm-lost"), ent, ent);
        return !overflow;
    }

    /// <summary>
    /// Resets the outgoing mouse's injuries without rejuvenating the body or clearing unrelated effects.
    /// </summary>
    private void ResetInjuries(EntityUid body, DamageableComponent damageable)
    {
        _damageable.ClearAllDamage((body, damageable));

        foreach (var bone in _body.GetOrgans<BoneComponent>(body))
            _trauma.SetBoneIntegrity(bone.AsNullable(), bone.Comp.IntegrityCap);

        if (_wounds.TryGetBodyWounds(body, out var wounds))
        {
            // Healing and trauma removal can query the same cached wound list.
            foreach (var wound in wounds.ToArray())
            {
                foreach (var trauma in _trauma.GetAllWoundTraumas(wound.Owner).ToArray())
                {
                    if (trauma.Comp.TraumaTarget is { } target && _body.GetBody(target) == body
                        && TryComp<InternalChildOrganComponent>(target, out var organ))
                    {
                        // Remove only modifiers owned by this injury, never other organ effects.
                        foreach (var modifier in organ.IntegrityModifiers.Keys.Where(key => key.Item2 == trauma.Owner).ToArray())
                            _trauma.TryRemoveOrganDamageModifier((target, organ), modifier.Item2, modifier.Item1);
                    }

                    if (!TerminatingOrDeleted(trauma))
                        _trauma.RemoveTrauma(trauma);
                }

                if (!TerminatingOrDeleted(wound) && wound.Comp.WoundSeverityPoint > 0)
                    _wounds.SetWoundSeverity(wound, 0);

                if (!TerminatingOrDeleted(wound))
                    Del(wound);
            }
        }

        if (!TryComp<BloodstreamComponent>(body, out var blood))
            return;

        if (blood.BleedAmountNotFromWounds > 0)
            _bloodstream.TryModifyBleedAmount((body, blood), -blood.BleedAmountNotFromWounds);

        // Recompute the aggregate before the next bloodstream tick can apply old bleed damage.
        if (HasComp<BodyComponent>(body))
        {
            var update = new BloodstreamUpdateEvent();
            RaiseLocalEvent(body, ref update);
        }

        if (_bloodstream.GetBloodLevel((body, blood)) < 1f
            && _solutions.ResolveSolution(body, blood.BloodSolutionName, ref blood.BloodSolution, out var solution)
            && solution.AvailableVolume > 0
            && _bloodstream.TryRegulateBloodLevel((body, blood), FixedPoint2.Min(blood.BloodReferenceSolution.Volume, solution.AvailableVolume)))
        {
            _solutions.UpdateChemicals(blood.BloodSolution.Value, needsReactionsProcessing: false);
        }
    }

    private void OnSwarm(Entity<MouseSwarmComponent> ent, ref MouseSwarmActionEvent args)
    {
        if (args.Handled || TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent)
            || !_mobState.IsAlive(ent))
            return;

        var target = args.Target;
        if (target == ent.Owner
            || TerminatingOrDeleted(target)
            || EntityManager.IsQueuedForDeletion(target)
            || !TryComp<MouseSwarmComponent>(target, out var targetSwarm)
            || HasComp<ActorComponent>(target)
            || _mind.TryGetMind(target, out _, out _)
            || !_mobState.IsAlive(target)
            || _container.IsEntityInContainer(target))
        {
            _popup.PopupEntity(Loc.GetString("mouse-swarm-invalid"), ent, ent);
            return;
        }

        var added = 1 + targetSwarm.Members.Count;
        if (ent.Comp.Members.Count + added > ent.Comp.MaxMembers)
        {
            _popup.PopupEntity(Loc.GetString("mouse-swarm-full"), ent, ent);
            return;
        }

        args.Handled = true;

        ent.Comp.Members.Add(RandomMember(ent.Comp, targetSwarm.Sprite, targetSwarm.State, MetaData(target).EntityPrototype?.ID));
        foreach (var member in targetSwarm.Members)
            ent.Comp.Members.Add(RandomMember(ent.Comp, member.Sprite, member.State, member.Prototype));
        Dirty(ent);

        if (TryComp<MeleeWeaponComponent>(ent, out var melee))
        {
            for (var i = 0; i < added; i++)
                melee.Damage += ent.Comp.DamagePerMember;
            Dirty(ent, melee);
        }

        _popup.PopupEntity(Loc.GetString("mouse-swarm-absorbed", ("target", target)), ent, ent);
        QueueDel(target);
    }

    private MouseSwarmMember RandomMember(MouseSwarmComponent comp, ResPath sprite, string state, EntProtoId? prototype)
    {
        var offset = new Vector2(
            _random.NextFloat(-comp.MaxOffset, comp.MaxOffset),
            _random.NextFloat(-comp.MaxOffset, comp.MaxOffset));
        return new MouseSwarmMember(sprite, state, offset, prototype);
    }

    private void OnShutdown(Entity<MouseSwarmComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent) || ent.Comp.Members.Count == 0
            || !TryComp<MeleeWeaponComponent>(ent, out var melee)
            || melee.LifeStage >= ComponentLifeStage.Stopping)
            return;

        melee.Damage -= ent.Comp.DamagePerMember * ent.Comp.Members.Count;
        Dirty(ent, melee);
    }
}
