using Content.Arcane.Common.CCVar;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Light.Components;
using Content.Server.Power;
using Content.Server.Power.Components;
using Content.Server.Silicons.StationAi;
using Content.Server.Wires;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Emp;
using Content.Shared.Light.Components;
using Content.Shared.Power;
using Content.Shared.Station.Components;
using Content.Shared.StationAi;
using Content.Shared.SurveillanceCamera.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedDoorSystem _doors = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;

    private void InitializeAbilities()
    {
        InitializeNetworkBreakers();
        SubscribeLocalEvent<MalfAiLockdownComponent, DoorBoltsChangedEvent>(OnBoltsChanged);
    }

    private int SecondsLeft(TimeSpan ready) => Math.Max(0, (int) Math.Ceiling((ready - Timing.CurTime).TotalSeconds));

    private int DecoySecondsLeft(MalfAiRuleComponent rule, MalfAiRoleComponent role) =>
        SecondsLeft(rule.Decoy is { } decoy && decoy.Until > role.DecoyReady ? decoy.Until : role.DecoyReady);

    internal static void SpendCpu(MalfAiRuleComponent rule, MalfAiRoleComponent role, int cost)
    {
        role.Cpu -= cost;
        rule.CpuSpent += cost;
    }

    internal void FillNetworkState(MalfAiRuleComponent rule, MalfAiRoleComponent role, MalfAiState state)
    {
        var mask = MaskSettings(rule, role);
        var lockdown = LockdownSettings(rule, role);
        if (role.Specialization == MalfAiSpecialization.Expansion)
        {
            state.ProtocolCaptureDuration = EffectiveCaptureDuration(rule, role, preview: true);
            state.ProtocolAcceleratedDuration = EffectiveAcceleratedDuration(rule, role, preview: true);
            state.ProtocolIncomeInterval = EffectiveIncomeInterval(rule, role, preview: true);
        }
        else if (role.Specialization is MalfAiSpecialization.Stealth or MalfAiSpecialization.Control)
        {
            var preview = role.Specialization == MalfAiSpecialization.Stealth
                ? MaskSettings(rule, role, preview: true)
                : LockdownSettings(rule, role, preview: true);
            state.ProtocolAbilityCost = preview.Cost;
            state.ProtocolDuration = preview.Duration.TotalSeconds;
            state.ProtocolCooldown = preview.Cooldown.TotalSeconds;
        }

        state.Finalizing = rule.Finalizing;
        state.SiegeUnlocked = rule.Finalizing && rule.FinaleStage >= 1;
        state.SiegeUsed = rule.SiegeUsed;
        state.FinaleCount = rule.FinaleLinks.Count;
        state.FinaleLimit = rule.FinaleLimit;
        state.RetryRemaining = SecondsLeft(rule.FinaleReady);
        state.Completed = role.Completed;
        state.BorgPending = rule.Borg is { Linked: false };
        state.BorgLinked = rule.Borg is { Linked: true };
        state.BorgRemaining = SecondsLeft(rule.BorgReady);
        state.LightsCost = rule.LightsCost;
        state.LockdownCost = lockdown.Cost;
        state.CamerasCost = rule.CamerasCost;
        state.DecoyCost = rule.DecoyCost;
        state.MaskCost = mask.Cost;
        state.SpoofCost = rule.SpoofCost;
        state.LightsRemaining = SecondsLeft(role.LightsReady);
        state.LockdownRemaining = SecondsLeft(role.LockdownReady);
        state.CamerasRemaining = SecondsLeft(role.CamerasReady);
        state.DecoyRemaining = DecoySecondsLeft(rule, role);
        state.MaskRemaining = SecondsLeft(role.MaskReady);
        state.SpoofRemaining = SecondsLeft(role.SpoofReady);
        state.LightsDuration = rule.LightsDuration.TotalSeconds;
        state.LightsCooldown = EffectiveCooldown(rule.LightsCooldown, role).TotalSeconds;
        state.LockdownDuration = lockdown.Duration.TotalSeconds;
        state.LockdownCooldown = lockdown.Cooldown.TotalSeconds;
        state.CamerasCooldown = EffectiveCooldown(rule.CamerasCooldown, role).TotalSeconds;
        state.DecoyCooldown = EffectiveCooldown(rule.DecoyCooldown, role).TotalSeconds;
        state.MaskCooldown = mask.Cooldown.TotalSeconds;
        state.SpoofCooldown = EffectiveCooldown(rule.SpoofCooldown, role).TotalSeconds;
        state.DecoyDuration = rule.DecoyDuration.TotalSeconds;
        state.MaskDuration = mask.Duration.TotalSeconds;
        state.SpoofDuration = rule.SpoofDuration.TotalSeconds;
        state.ScoutCost = rule.ScoutCost;
        state.SensorCost = rule.SensorCost;
        state.OverloadCost = rule.OverloadCost;
        state.ScoutRemaining = SecondsLeft(role.ScoutReady);
        state.SensorRemaining = SecondsLeft(role.SensorReady);
        state.OverloadRemaining = SecondsLeft(role.OverloadReady);
        state.ScoutCooldown = EffectiveCooldown(rule.ScoutCooldown, role).TotalSeconds;
        state.SensorCooldown = EffectiveCooldown(rule.SensorCooldown, role).TotalSeconds;
        state.OverloadCooldown = EffectiveCooldown(rule.OverloadCooldown, role).TotalSeconds;
        state.ScoutDuration = rule.ScoutDuration.TotalSeconds;
        state.SensorDuration = rule.SensorDuration.TotalSeconds;
        state.OverloadDuration = rule.OverloadDuration.TotalSeconds;
        state.CameraLimit = rule.CameraLimit;
        state.CameraRadius = rule.CameraRadius;
        FillExtractionState(rule, state);
    }

    internal void TryUseAbility(MalfAiRuleComponent rule, EntityUid brain, MalfAiModule module, NetEntity apc, EntityUid? deviceSource = null)
    {
        if (!TryActive(brain, out var current, out var role) || current != rule ||
            role.Specialization == MalfAiSpecialization.None)
            return;

        if (module is MalfAiModule.DeviceIsolation or MalfAiModule.SectorIsolation or MalfAiModule.SectorSilence)
        {
            TryMajorSabotage(rule, brain, module, apc, deviceSource);
            return;
        }

        if (!TryGetEntity(apc, out var resolved) || resolved is not { } target ||
            !rule.Links.ContainsKey(target) || !HasComp<MalfAiLinkedComponent>(target) || !Online(rule, target))
        {
            _popup.PopupCursor(Loc.GetString("malf-ai-ability-failed"), brain);
            return;
        }

        if (module == MalfAiModule.BorgHack)
        {
            if (rule.Borg != null)
                _popup.PopupCursor(Loc.GetString("malf-ai-major-borg-conflict"), brain);
            else if (!TryStartMajorBorgHack(rule, brain, target))
                _popup.PopupCursor(Loc.GetString("malf-ai-ability-failed"), brain);
            return;
        }

        var now = Timing.CurTime;
        var mask = MaskSettings(rule, role);
        var lockdown = LockdownSettings(rule, role);
        int cost;
        string? feedback = null;
        switch (module)
        {
            case MalfAiModule.Occupation when _config.GetCVar(ArcaneCVars.MalfAiOccupationEnabled) &&
                                              !rule.Finalizing && TryStartOccupation(rule, role, target):
                cost = MalfAiRuleComponent.OccupationCost;
                break;
            case MalfAiModule.Bastion when TryStartBastion(rule, role, target):
                cost = rule.BastionCost;
                break;
            case MalfAiModule.Siege when !role.Completed && rule.Finalizing && rule.FinaleStage >= 1 &&
                                         !rule.SiegeUsed && role.Cpu >= MalfAiState.SiegeCost && TrySiege(rule):
                rule.SiegeUsed = true;
                cost = MalfAiState.SiegeCost;
                break;
            case MalfAiModule.Lights when role.Cpu >= rule.LightsCost && now >= role.LightsReady &&
                                          AffectReceivers(rule, target, rule.LightsDuration, lights: true):
                role.LightsReady = now + EffectiveCooldown(rule.LightsCooldown, role);
                cost = rule.LightsCost;
                break;
            case MalfAiModule.Lockdown when role.Cpu >= lockdown.Cost && now >= role.LockdownReady &&
                                            ActiveLinks(rule) >= rule.LockdownUnlock &&
                                            AffectReceivers(rule, target, lockdown.Duration, lights: false):
                role.LockdownReady = now + lockdown.Cooldown;
                cost = lockdown.Cost;
                break;
            case MalfAiModule.Cameras when role.Cpu >= rule.CamerasCost && now >= role.CamerasReady &&
                                           RestoreCameras(rule, target):
                role.CamerasReady = now + EffectiveCooldown(rule.CamerasCooldown, role);
                cost = rule.CamerasCost;
                break;
            case MalfAiModule.Decoy when role.Cpu >= rule.DecoyCost && now >= role.DecoyReady &&
                                         rule.Decoy == null && TryChooseLure(rule, target, false, out var decoy, out var decoyArea):
                rule.Decoy = (target, decoy, now + rule.DecoyDuration);
                EnsureComp<MalfAiDecoyComponent>(decoy);
                EnsureComp<MalfAiDisplayComponent>(decoy);
                role.DecoyReady = now + EffectiveCooldown(rule.DecoyCooldown, role);
                cost = rule.DecoyCost;
                feedback = Loc.GetString("malf-ai-decoy-used", ("cost", cost),
                    ("sector", new MalfAiSector(GetNetEntity(decoy), decoyArea).DisplayName()));
                break;
            case MalfAiModule.Mask when role.Cpu >= mask.Cost && now >= role.MaskReady && rule.Mask == null &&
                                        !(rule.Finalizing && rule.FinaleLinks.Contains(target)):
                rule.Mask = (target, now + mask.Duration);
                rule.Links[target] = 0;
                EnsureComp<MalfAiMaskedComponent>(target);
                RemComp<MalfAiDisplayComponent>(target);
                role.MaskReady = now + mask.Cooldown;
                cost = mask.Cost;
                break;
            case MalfAiModule.Spoof when role.Cpu >= rule.SpoofCost && now >= role.SpoofReady &&
                                         rule.Spoof == null && TryChooseLure(rule, target, true, out var spoof, out var spoofArea):
                rule.Spoof = (target, spoof, now + rule.SpoofDuration);
                EnsureComp<MalfAiSpoofComponent>(spoof);
                role.SpoofReady = now + EffectiveCooldown(rule.SpoofCooldown, role);
                cost = rule.SpoofCost;
                _chat.DispatchCompactStationAnnouncement(rule.Station,
                    Loc.GetString("malf-ai-spoof-message", ("sector", spoofArea)),
                    Loc.GetString("malf-ai-spoof-sender"), playDefaultSound: false);
                feedback = Loc.GetString("malf-ai-spoof-used", ("cost", cost),
                    ("sector", new MalfAiSector(GetNetEntity(spoof), spoofArea).DisplayName()));
                break;
            case MalfAiModule.Scout when role.Cpu >= rule.ScoutCost && now >= role.ScoutReady &&
                                         TryInterfere(rule, target, module, rule.ScoutDuration):
                role.ScoutReady = now + EffectiveCooldown(rule.ScoutCooldown, role);
                cost = rule.ScoutCost;
                break;
            case MalfAiModule.Sensor when role.Cpu >= rule.SensorCost && now >= role.SensorReady &&
                                          TryInterfere(rule, target, module, rule.SensorDuration):
                role.SensorReady = now + EffectiveCooldown(rule.SensorCooldown, role);
                cost = rule.SensorCost;
                break;
            case MalfAiModule.Overload when role.Cpu >= rule.OverloadCost && now >= role.OverloadReady &&
                                            TryInterfere(rule, target, module, rule.OverloadDuration):
                role.OverloadReady = now + EffectiveCooldown(rule.OverloadCooldown, role);
                cost = rule.OverloadCost;
                break;
            default:
                _popup.PopupCursor(Loc.GetString("malf-ai-ability-failed"), brain);
                return;
        }

        SpendCpu(rule, role, cost);
        rule.Window?.MarkDirty();
        _popup.PopupCursor(feedback ?? Loc.GetString("malf-ai-ability-used", ("cost", cost)), brain);
    }

    private bool TrySiege(MalfAiRuleComponent rule)
    {
        // A breaker or wire can go down after the last tick, before the ability message arrives.
        if (LiveFinaleLinks(rule) < rule.Required)
            return false;

        var duration = TimeSpan.FromSeconds(MalfAiState.SiegeSeconds);
        var changed = false;
        foreach (var key in rule.FinaleLinks)
        {
            if (!IsLiveLink(rule, key))
                continue;

            changed |= AffectReceivers(rule, key, duration, lights: false);
            changed |= AffectReceivers(rule, key, duration, lights: true);
        }

        if (changed)
            _chat.DispatchCompactStationAnnouncement(rule.Station,
                Loc.GetString("malf-ai-siege-warning", ("seconds", MalfAiState.SiegeSeconds)),
                Loc.GetString("malf-ai-siege-source"), playDefaultSound: false);
        return changed;
    }

    private bool CanLure(MalfAiRuleComponent rule, EntityUid uid, bool spoof) =>
        !rule.Links.ContainsKey(uid) && !HasComp<MalfAiLinkedComponent>(uid) &&
        (spoof || TryComp<PowerMonitoringDeviceComponent>(uid, out var device) && device.Group == PowerMonitoringConsoleGroup.APC) &&
        Online(rule, uid);

    private string? StockArea(EntityUid apc) => GetStockArea(apc)?.Name;

    private (string Id, string Name)? GetStockArea(EntityUid apc)
    {
        // The nearest beacon can be on a passing shuttle or have a player-supplied label.
        if (IsRemoving(apc) || !_nav.TryGetNearestBeacon(apc, out var beacon, out _) || IsRemoving(beacon.Value.Owner) ||
            Transform(beacon.Value.Owner).GridUid != Transform(apc).GridUid ||
            beacon.Value.Comp.DefaultText is not { } label || label.Id == "station-beacon-general" ||
            !Loc.TryGetString(label, out var area) || string.IsNullOrWhiteSpace(area) || area != beacon.Value.Comp.Text)
            return null;

        return (label.Id, area);
    }

    private bool TryChooseLure(MalfAiRuleComponent rule, EntityUid source, bool spoof, out EntityUid target, out string area)
    {
        target = default;
        area = string.Empty;
        var sourceArea = StockArea(source);
        if (spoof && (sourceArea == null || IsRemoving(rule.Station) || !HasComp<StationDataComponent>(rule.Station)))
            return false;

        var preferred = false;
        var count = 0;
        var query = EntityQueryEnumerator<ApcComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!CanLure(rule, uid, spoof))
                continue;

            var candidateArea = StockArea(uid);
            var different = sourceArea != null && candidateArea != null && candidateArea != sourceArea;
            if (!different && (spoof || preferred))
                continue;

            // Reservoir sampling gives each APC in the best available group equal odds.
            if (different && !preferred)
            {
                preferred = true;
                count = 0;
            }

            if (++count > 1 && RobustRandom.Next(count) != 0)
                continue;

            target = uid;
            area = candidateArea ?? string.Empty;
        }

        return count > 0;
    }

    private bool AffectReceivers(MalfAiRuleComponent rule, EntityUid apc, TimeSpan duration, bool lights)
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
                    HasComp<EmergencyLightComponent>(uid) || HasComp<BlinkingPoweredLightComponent>(uid))
                    continue;

                var blink = AddComp<BlinkingPoweredLightComponent>(uid);
                blink.StopBlinkingTime = Timing.CurTime + duration;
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
                effect.Until = Timing.CurTime + duration;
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
        TickMajorSabotage(rule);
        if (rule.Window is { } window)
        {
            var cooldown = MajorUiCountdown(rule, role) + SecondsLeft(rule.BorgReady) +
                           SecondsLeft(role.LightsReady) + SecondsLeft(role.LockdownReady) +
                           SecondsLeft(role.CamerasReady) + SecondsLeft(rule.FinaleReady) +
                           DecoySecondsLeft(rule, role) + SecondsLeft(role.MaskReady) + SecondsLeft(role.SpoofReady) +
                           SecondsLeft(role.ScoutReady) + SecondsLeft(role.SensorReady) + SecondsLeft(role.OverloadReady);
            // A rebuilt LV network can retain all its APCs. Let the next state drop only the stale previews.
            if (rule.LastCooldown != cooldown || !role.Completed &&
                (window.DeviceNetwork is { Removed: true } || window.OccupationNetwork is { Removed: true }))
                window.MarkDirty();
            rule.LastCooldown = cooldown;
        }

        var now = Timing.CurTime;
        if (rule.Decoy is { } decoy && (now >= decoy.Until || !CanLure(rule, decoy.Target, false)))
            EndDecoy(rule);
        if (rule.Mask is { } mask && now >= mask.Until)
            EndMask(rule);
        if (rule.Spoof is { } spoof && (now >= spoof.Until || !CanLure(rule, spoof.Target, true)))
            EndSpoof(rule);

        TickInterference(rule);

        foreach (var (uid, effect) in rule.Lights)
        {
            if (!effect.Blink.Deleted && !IsRemoving(uid) && Transform(uid).Anchored &&
                CompOrNull<ApcPowerReceiverComponent>(uid)?.Provider?.Owner == effect.Apc &&
                !HasComp<EmergencyLightComponent>(uid))
                continue;

            rule.Lights.Remove(uid);
            if (!effect.Blink.Deleted && !IsRemoving(uid))
                RemComp<BlinkingPoweredLightComponent>(uid);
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
        if (rule.Doors.Count == 0)
            rule.Window?.MarkDirty();

        if (effect.Deleted || IsRemoving(uid))
            return;

        RemComp<MalfAiLockdownComponent>(uid);
        // Cutting the bolt wire pins even already lowered bolts independently of the lockdown.
        if (effect.Bolted && TryComp<DoorBoltComponent>(uid, out var bolt) && !bolt.BoltWireCut)
            _doors.TrySetBoltDown((uid, bolt), false, requirePower: false);
    }

    private void EndDecoy(MalfAiRuleComponent rule)
    {
        if (rule.Decoy is { } decoy && !TerminatingOrDeleted(decoy.Target))
        {
            RemComp<MalfAiDecoyComponent>(decoy.Target);
            if (!rule.Links.ContainsKey(decoy.Target))
                RemComp<MalfAiDisplayComponent>(decoy.Target);
        }
        rule.Decoy = null;
    }

    private void EndSpoof(MalfAiRuleComponent rule)
    {
        if (rule.Spoof is { } spoof && !TerminatingOrDeleted(spoof.Target))
            RemComp<MalfAiSpoofComponent>(spoof.Target);
        rule.Spoof = null;
    }

    private void EndMask(MalfAiRuleComponent rule)
    {
        if (rule.Mask is not { } mask)
            return;

        rule.Mask = null;
        if (!TerminatingOrDeleted(mask.Apc))
        {
            RemComp<MalfAiMaskedComponent>(mask.Apc);
            if (rule.Links.ContainsKey(mask.Apc))
                EnsureComp<MalfAiDisplayComponent>(mask.Apc);
        }
        rule.Window?.MarkDirty();
    }

    private void ClearEffects(MalfAiRuleComponent rule, EntityUid? apc = null)
    {
        ClearMajorSabotage(rule, apc);
        ClearMajorDefense(rule, apc);
        ClearOccupation(rule, apc);
        if (apc == null || rule.Decoy?.Source == apc)
            EndDecoy(rule);
        if (apc == null || rule.Mask?.Apc == apc)
            EndMask(rule);
        if (apc == null || rule.Spoof?.Source == apc)
            EndSpoof(rule);

        foreach (var (uid, effect) in rule.Interference)
        {
            if (apc == null || effect.Apc == apc)
                EndInterference(rule, uid);
        }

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
