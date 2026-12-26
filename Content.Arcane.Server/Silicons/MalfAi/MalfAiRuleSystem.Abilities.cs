using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power;
using Content.Server.Power.Components;
using Content.Server.Silicons.StationAi;
using Content.Server.Wires;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Emp;
using Content.Shared.Light.Components;
using Content.Shared.StationAi;
using Content.Shared.SurveillanceCamera.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedDoorSystem _doors = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;

    private void InitializeAbilities()
    {
        SubscribeLocalEvent<MalfAiLockdownComponent, DoorBoltsChangedEvent>(OnBoltsChanged);
    }

    private int SecondsLeft(TimeSpan ready) => Math.Max(0, (int) Math.Ceiling((ready - Timing.CurTime).TotalSeconds));

    internal void FillNetworkState(MalfAiRuleComponent rule, MalfAiRoleComponent role, MalfAiState state)
    {
        state.Finalizing = rule.Finalizing;
        state.FinaleCount = rule.FinaleLinks.Count;
        state.FinaleLimit = rule.FinaleLimit;
        state.RetryRemaining = SecondsLeft(rule.FinaleReady);
        state.Completed = role.Completed;
        state.LightsCost = rule.LightsCost;
        state.LockdownCost = rule.LockdownCost;
        state.CamerasCost = rule.CamerasCost;
        state.LightsRemaining = SecondsLeft(role.LightsReady);
        state.LockdownRemaining = SecondsLeft(role.LockdownReady);
        state.CamerasRemaining = SecondsLeft(role.CamerasReady);
        state.LightsDuration = rule.LightsDuration.TotalSeconds;
        state.LightsCooldown = EffectiveCooldown(rule.LightsCooldown, role).TotalSeconds;
        state.LockdownDuration = rule.LockdownDuration.TotalSeconds;
        state.LockdownCooldown = EffectiveCooldown(rule.LockdownCooldown, role).TotalSeconds;
        state.CamerasCooldown = EffectiveCooldown(rule.CamerasCooldown, role).TotalSeconds;
        state.CameraLimit = rule.CameraLimit;
        state.CameraRadius = rule.CameraRadius;
        foreach (var (uid, sector) in rule.Sectors)
        {
            if (!IsRemoving(uid))
                state.Sectors.Add(sector with { Selected = rule.FinaleLinks.Contains(uid) });
        }
    }

    internal void TryUseAbility(MalfAiRuleComponent rule, EntityUid brain, MalfAiModule module, NetEntity apc)
    {
        if (!TryActive(brain, out var current, out var role) || current != rule ||
            role.Specialization == MalfAiSpecialization.None)
            return;

        if (!TryGetEntity(apc, out var resolved) || resolved is not { } target ||
            !rule.Links.ContainsKey(target) || !HasComp<MalfAiLinkedComponent>(target) || !Online(rule, target))
        {
            _popup.PopupCursor(Loc.GetString("malf-ai-ability-failed"), brain);
            return;
        }

        var now = Timing.CurTime;
        int cost;
        switch (module)
        {
            case MalfAiModule.Lights when role.Cpu >= rule.LightsCost && now >= role.LightsReady &&
                                          AffectReceivers(rule, target, lights: true):
                role.LightsReady = now + EffectiveCooldown(rule.LightsCooldown, role);
                cost = rule.LightsCost;
                break;
            case MalfAiModule.Lockdown when role.Cpu >= rule.LockdownCost && now >= role.LockdownReady &&
                                            ActiveLinks(rule) >= rule.LockdownUnlock &&
                                            AffectReceivers(rule, target, lights: false):
                role.LockdownReady = now + EffectiveCooldown(rule.LockdownCooldown, role);
                cost = rule.LockdownCost;
                break;
            case MalfAiModule.Cameras when role.Cpu >= rule.CamerasCost && now >= role.CamerasReady &&
                                           RestoreCameras(rule, target):
                role.CamerasReady = now + EffectiveCooldown(rule.CamerasCooldown, role);
                cost = rule.CamerasCost;
                break;
            default:
                _popup.PopupCursor(Loc.GetString("malf-ai-ability-failed"), brain);
                return;
        }

        role.Cpu -= cost;
        rule.Window?.StateDirty();
        _popup.PopupCursor(Loc.GetString("malf-ai-ability-used", ("cost", cost)), brain);
    }

    private bool AffectReceivers(MalfAiRuleComponent rule, EntityUid apc, bool lights)
    {
        if (!TryComp<ApcPowerProviderComponent>(apc, out var provider))
            return false;

        var changed = false;
        var grid = Transform(apc).GridUid;
        foreach (var receiver in provider.LinkedReceivers)
        {
            var uid = receiver.Owner;
            if (receiver.Provider != provider || IsRemoving(uid) || Paused(uid) ||
                !Transform(uid).Anchored || Transform(uid).GridUid != grid || !_power.IsPoweredCalculate(receiver))
                continue;

            if (lights)
            {
                if (!TryComp<PoweredLightComponent>(uid, out var light) || !light.CurrentLit ||
                    HasComp<BlinkingPoweredLightComponent>(uid))
                    continue;

                var blink = AddComp<BlinkingPoweredLightComponent>(uid);
                blink.StopBlinkingTime = Timing.CurTime + rule.LightsDuration;
                Dirty(uid, blink);
                rule.Lights[uid] = (apc, blink);
            }
            else
            {
                if (!TryComp<AirlockComponent>(uid, out var airlock) || !airlock.Safety ||
                    !TryComp<DoorComponent>(uid, out var door) || !door.PerformCollisionCheck ||
                    !TryComp<DoorBoltComponent>(uid, out var bolt) || _doors.IsBolted(uid) ||
                    HasComp<MalfAiLockdownComponent>(uid) || bolt.BoltWireCut || !_ai.IsMachineVisible(uid) ||
                    rule.Brain is not { } brain || !_access.IsAllowed(brain, uid))
                    continue;

                // Bolting during closing cancels the normal partial-close collision check.
                var closed = door.State == DoorState.Closed;
                if (closed ? !_doors.TrySetBoltDown((uid, bolt), true, brain) :
                    door.State != DoorState.Open || !_doors.TryClose(uid, door, brain))
                    continue;

                var effect = AddComp<MalfAiLockdownComponent>(uid);
                effect.Apc = apc;
                effect.Until = Timing.CurTime + rule.LockdownDuration;
                effect.Bolted = closed;
                rule.Doors[uid] = effect;
            }

            changed = true;
        }

        if (lights && changed)
            _sparks.DoSparks(apc);
        return changed;
    }

    private bool RestoreCameras(MalfAiRuleComponent rule, EntityUid apc)
    {
        var origin = Transform(apc);
        var count = 0;
        foreach (var (uid, camera) in _lookup.GetEntitiesInRange<SurveillanceCameraComponent>(origin.Coordinates, rule.CameraRadius))
        {
            if (camera.Mobile || camera.Active || IsRemoving(uid) || Paused(uid) || !HasComp<EmpDisabledComponent>(uid) ||
                !TryComp<StationAiVisionComponent>(uid, out var vision) || !vision.Enabled ||
                !TryComp<ApcPowerReceiverComponent>(uid, out var receiver) || !_power.IsPoweredCalculate(receiver) ||
                TryComp<WiresComponent>(uid, out var wires) &&
                wires.WiresList.Exists(w => w.IsCut && w.Action is AiVisionWireAction or PowerWireAction))
                continue;

            var xform = Transform(uid);
            if (!xform.Anchored || xform.GridUid != origin.GridUid ||
                (xform.LocalPosition - origin.LocalPosition).LengthSquared() > rule.CameraRadius * rule.CameraRadius)
                continue;

            // Use the normal EMP expiry event. Never force vision or bypass the camera's activation checks.
            RemComp<EmpDisabledComponent>(uid);
            if (++count >= rule.CameraLimit)
                break;
        }

        return count > 0;
    }

    private void OnBoltsChanged(Entity<MalfAiLockdownComponent> ent, ref DoorBoltsChangedEvent args)
    {
        // Once someone lifts our bolts, any subsequent lockdown belongs to them.
        if (!args.BoltsDown)
            RemComp<MalfAiLockdownComponent>(ent);
    }

    private void TickAbilities(MalfAiRuleComponent rule, MalfAiRoleComponent role)
    {
        if (rule.Window != null)
        {
            var cooldown = SecondsLeft(role.LightsReady) + SecondsLeft(role.LockdownReady) +
                           SecondsLeft(role.CamerasReady) + SecondsLeft(rule.FinaleReady);
            if (rule.LastCooldown != cooldown)
                rule.Window.StateDirty();
            rule.LastCooldown = cooldown;
        }

        foreach (var (uid, effect) in rule.Lights)
        {
            if (effect.Blink.Deleted)
                rule.Lights.Remove(uid);
        }

        foreach (var (uid, effect) in rule.Doors)
        {
            if (effect.Deleted || IsRemoving(uid) || Timing.CurTime >= effect.Until ||
                !TryComp<ApcPowerReceiverComponent>(uid, out var receiver) || receiver.Provider?.Owner != effect.Apc ||
                !_power.IsPoweredCalculate(receiver) || !TryComp<DoorComponent>(uid, out var door) ||
                !TryComp<DoorBoltComponent>(uid, out var bolt) || bolt.BoltWireCut || !_ai.IsMachineVisible(uid) ||
                (!effect.Bolted && _doors.IsBolted(uid, bolt)))
            {
                EndLockdown(rule, uid, effect);
                continue;
            }

            if (effect.Bolted || door.State == DoorState.Closing)
                continue;

            if (door.State == DoorState.Closed && rule.Brain is { } brain && _access.IsAllowed(brain, uid) &&
                _doors.TrySetBoltDown((uid, bolt), true, brain))
                effect.Bolted = true;
            else
                EndLockdown(rule, uid, effect);
        }
    }

    private void EndLockdown(MalfAiRuleComponent rule, EntityUid uid, MalfAiLockdownComponent effect)
    {
        rule.Doors.Remove(uid);
        if (effect.Deleted || IsRemoving(uid))
            return;

        RemComp<MalfAiLockdownComponent>(uid);
        // Cutting the bolt wire pins even already lowered bolts independently of the lockdown.
        if (effect.Bolted && TryComp<DoorBoltComponent>(uid, out var bolt) && !bolt.BoltWireCut)
            _doors.TrySetBoltDown((uid, bolt), false, requirePower: false);
    }

    private void ClearEffects(MalfAiRuleComponent rule, EntityUid? apc = null)
    {
        foreach (var (uid, effect) in rule.Doors)
        {
            if (apc == null || effect.Apc == apc)
                EndLockdown(rule, uid, effect);
        }

        foreach (var (uid, effect) in rule.Lights)
        {
            if (apc != null && effect.Apc != apc)
                continue;

            rule.Lights.Remove(uid);
            if (!effect.Blink.Deleted && !IsRemoving(uid))
                RemComp<BlinkingPoweredLightComponent>(uid);
        }
    }
}
