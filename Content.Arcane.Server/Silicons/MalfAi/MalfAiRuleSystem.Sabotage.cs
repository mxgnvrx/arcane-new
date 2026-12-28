using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Power.Components;
using Content.Server.SurveillanceCamera;
using Content.Shared.Emp;
using Content.Shared.SurveillanceCamera.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private void InitializeSabotage()
    {
        InitializeMajorSabotage();
        SubscribeLocalEvent<SurveillanceCameraComponent, SurveillanceCameraConnectAttemptEvent>(OnCameraConnectAttempt);
    }

    private void OnCameraConnectAttempt(Entity<SurveillanceCameraComponent> ent, ref SurveillanceCameraConnectAttemptEvent args)
    {
        if (CameraJammed(ent))
            args.Cancelled = true;
    }

    private bool CameraJammed(Entity<SurveillanceCameraComponent> ent) =>
        MajorCameraJammed(ent) || !ent.Comp.Mobile && TryComp<ApcPowerReceiverComponent>(ent.Owner, out var receiver) &&
        receiver.Provider is { } provider && TryComp<MalfAiBlackoutComponent>(provider.Owner, out var effect) &&
        Timing.CurTime < effect.PulseEnd && ActiveBlackoutSource(provider.Owner, effect) &&
        Transform(ent).Anchored && Transform(ent).GridUid == Transform(provider.Owner).GridUid;

    private bool TryInterfereWithSensor(MalfAiRuleComponent rule, EntityUid apc)
    {
        if (rule.Brain is not { } brain || rule.SensorDuration <= TimeSpan.Zero || rule.Interference.Count != 0 ||
            !TryComp<ApcPowerProviderComponent>(apc, out var provider))
            return false;

        foreach (var receiver in provider.LinkedReceivers)
        {
            var target = receiver.Owner;
            if (receiver.Provider != provider || HasComp<MalfAiInterferenceComponent>(target) ||
                !IsSectorSensor(apc, target))
                continue;

            var effect = AddComp<MalfAiInterferenceComponent>(target);
            effect.Apc = apc;
            effect.Brain = brain;
            effect.Until = Timing.CurTime + rule.SensorDuration;
            rule.Interference[target] = effect;
            return true;
        }

        return false;
    }

    private bool IsSectorSensor(EntityUid apc, EntityUid target) =>
        IsPoweredSectorDevice(apc, target) && (HasComp<AirAlarmComponent>(target) ||
            TryComp<AtmosMonitorComponent>(target, out var monitor) && !monitor.MonitorsPipeNet);

    private bool IsPoweredSectorDevice(EntityUid apc, EntityUid target)
    {
        if (IsRemoving(target) || Paused(target) || HasComp<EmpDisabledComponent>(target))
            return false;

        var grid = Transform(apc).GridUid;
        var xform = Transform(target);
        return xform.GridUid == grid && xform.ParentUid == grid && xform.Anchored &&
               TryComp<ApcPowerReceiverComponent>(target, out var receiver) && receiver.Provider?.Owner == apc &&
               receiver.Powered && _power.IsPoweredCalculate(receiver);
    }

    private bool InterferenceActive(MalfAiRuleComponent rule, EntityUid target, MalfAiInterferenceComponent effect) =>
        !effect.Deleted && Timing.CurTime < effect.Until && rule.Brain == effect.Brain &&
        rule.Links.ContainsKey(effect.Apc) && HasComp<MalfAiLinkedComponent>(effect.Apc) &&
        Online(rule, effect.Apc) && IsSectorSensor(effect.Apc, target);

    private void TickInterference(MalfAiRuleComponent rule)
    {
        foreach (var (target, effect) in rule.Interference)
        {
            if (!InterferenceActive(rule, target, effect))
            {
                EndInterference(rule, target);
                continue;
            }

            if (Timing.CurTime < effect.NextPulse)
                continue;

            effect.NextPulse = Timing.CurTime + TimeSpan.FromSeconds(10);
            // Presentation only. Never feed a synthetic alarm into the device network.
            _popup.PopupEntity(Loc.GetString("malf-ai-sensor-alert"), target);
        }
    }

    private void EndInterference(MalfAiRuleComponent rule, EntityUid target)
    {
        if (rule.Interference.Remove(target, out var effect) && !TerminatingOrDeleted(target) &&
            TryComp<MalfAiInterferenceComponent>(target, out var current) && current == effect)
        {
            RemComp<MalfAiInterferenceComponent>(target);
        }
    }
}
