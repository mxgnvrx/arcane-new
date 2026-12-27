using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Power.Components;
using Content.Server.SurveillanceCamera;
using Content.Shared.Emp;
using Content.Shared.Humanoid;
using Content.Shared.NPC;
using Content.Shared.Physics;
using Content.Shared.Stealth.Components;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.UserInterface;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;
using Robust.Shared.Player;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedVendingMachineSystem _vending = default!;

    private const float ScoutRadius = 10f;
    private const float ReportRadius = 6f;
    private static readonly EntProtoId CleanBot = "MobCleanBot";

    private void InitializeSabotage()
    {
        InitializeMajorSabotage();
        SubscribeLocalEvent<MalfAiInterferenceComponent, ActivatableUIOpenAttemptEvent>(OnOverloadOpen);
        SubscribeLocalEvent<MalfAiInterferenceComponent, BoundUserInterfaceMessageAttempt>(OnOverloadOrder);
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
        Timing.CurTime < effect.PulseEnd && Timing.CurTime < effect.Until &&
        Transform(ent).Anchored && Transform(ent).GridUid == Transform(provider.Owner).GridUid;

    private bool TryInterfere(MalfAiRuleComponent rule, EntityUid apc, MalfAiModule module, TimeSpan duration)
    {
        if (rule.Brain is not { } brain || duration <= TimeSpan.Zero)
            return false;

        foreach (var active in rule.Interference.Values)
        {
            if (active.Module == module)
                return false;
        }

        if (module == MalfAiModule.Scout)
        {
            foreach (var (uid, _) in _lookup.GetEntitiesInRange<ActiveNPCComponent>(Transform(apc).Coordinates, ScoutRadius))
            {
                if (TryAttach(uid))
                    return true;
            }
        }
        else if (TryComp<ApcPowerProviderComponent>(apc, out var provider))
        {
            foreach (var receiver in provider.LinkedReceivers)
            {
                if (receiver.Provider == provider && TryAttach(receiver.Owner))
                    return true;
            }
        }

        return false;

        bool TryAttach(EntityUid target)
        {
            if (HasComp<MalfAiInterferenceComponent>(target) || !ValidTarget(apc, target, module) ||
                module == MalfAiModule.Overload && Comp<VendingMachineEjectComponent>(target).SuppressOrderPrediction)
                return false;

            var effect = AddComp<MalfAiInterferenceComponent>(target);
            effect.Module = module;
            effect.Apc = apc;
            effect.Brain = brain;
            effect.Until = Timing.CurTime + duration;
            rule.Interference[target] = effect;
            if (module == MalfAiModule.Overload)
                _vending.SetOrderPredictionSuppressed(target, true);

            if (module == MalfAiModule.Scout)
                _popup.PopupEntity(Loc.GetString("malf-ai-scout-pulse"), target);
            return true;
        }
    }

    private bool ValidTarget(EntityUid apc, EntityUid target, MalfAiModule module)
    {
        if (IsRemoving(target) || Paused(target) || HasComp<EmpDisabledComponent>(target))
            return false;

        var source = Transform(apc);
        var xform = Transform(target);
        if (xform.GridUid != source.GridUid || xform.ParentUid != source.GridUid)
            return false;

        if (module == MalfAiModule.Scout)
        {
            return MetaData(target).EntityPrototype?.ID == CleanBot.Id && HasComp<ActiveNPCComponent>(target) &&
                   _mobs.IsAlive(target) && !HasComp<ActorComponent>(target) && !_minds.TryGetMind(target, out _, out _) &&
                   (xform.LocalPosition - source.LocalPosition).LengthSquared() <= ScoutRadius * ScoutRadius;
        }

        if (!xform.Anchored || !TryComp<ApcPowerReceiverComponent>(target, out var receiver) ||
            receiver.Provider?.Owner != apc || !receiver.Powered || !_power.IsPoweredCalculate(receiver))
            return false;

        if (module == MalfAiModule.Sensor)
            return HasComp<AirAlarmComponent>(target) ||
                   TryComp<AtmosMonitorComponent>(target, out var monitor) && !monitor.MonitorsPipeNet;

        // Only snack and drink inventories. Never disable medical, emergency or department equipment.
        return module == MalfAiModule.Overload && HasComp<VendingMachineEjectComponent>(target) &&
               TryComp<VendingMachineComponent>(target, out var machine) && !machine.Broken &&
               machine.PackPrototypeId.Id is "GetmoreChocolateCorpInventory" or "DiscountDansInventory" or
                   "HotDrinksMachineInventory" or "RobustSoftdrinksInventory" or "SodaInventory" or "SpaceUpInventory" or
                   "StarkistInventory" or "ShamblersJuiceInventory" or "PwrGameInventory" or "DrGibbInventory" or "SmiteInventory";
    }

    private bool InterferenceActive(MalfAiRuleComponent rule, EntityUid target, MalfAiInterferenceComponent effect) =>
        !effect.Deleted && Timing.CurTime < effect.Until && rule.Brain == effect.Brain &&
        rule.Links.ContainsKey(effect.Apc) && HasComp<MalfAiLinkedComponent>(effect.Apc) &&
        Online(rule, effect.Apc) && ValidTarget(effect.Apc, target, effect.Module);

    private void TickInterference(MalfAiRuleComponent rule)
    {
        foreach (var (target, effect) in rule.Interference)
        {
            if (!InterferenceActive(rule, target, effect))
            {
                EndInterference(rule, target);
                continue;
            }

            if (effect.Module == MalfAiModule.Overload || Timing.CurTime < effect.NextPulse)
                continue;

            effect.NextPulse = Timing.CurTime + TimeSpan.FromSeconds(10);
            if (effect.Module == MalfAiModule.Sensor)
            {
                // Presentation only. Never feed a synthetic alarm into the device network.
                _popup.PopupEntity(Loc.GetString("malf-ai-sensor-alert"), target);
                continue;
            }

            var count = 0;
            var bot = Transform(target);
            foreach (var (uid, _) in _lookup.GetEntitiesInRange<HumanoidProfileComponent>(bot.Coordinates, ReportRadius))
            {
                if (!IsRemoving(uid) && !Paused(uid) && Transform(uid).ParentUid == bot.GridUid && _mobs.IsAlive(uid) &&
                    !(TryComp<StealthComponent>(uid, out var stealth) && stealth.Enabled) &&
                    _interaction.InRangeUnobstructed(target, uid, ReportRadius, CollisionGroup.Opaque))
                    count++;
            }

            _popup.PopupCursor(Loc.GetString("malf-ai-scout-report", ("count", count)), effect.Brain);
        }
    }

    private void EndInterference(MalfAiRuleComponent rule, EntityUid target)
    {
        if (rule.Interference.Remove(target, out var effect) && !TerminatingOrDeleted(target) &&
            TryComp<MalfAiInterferenceComponent>(target, out var current) && current == effect)
        {
            if (effect.Module == MalfAiModule.Overload && TryComp<VendingMachineEjectComponent>(target, out var eject) &&
                !BlackoutBlocks((target, eject)))
                _vending.SetOrderPredictionSuppressed(target, false);

            RemComp<MalfAiInterferenceComponent>(target);
        }
    }

    private bool Overloaded(Entity<MalfAiInterferenceComponent> ent) =>
        ent.Comp.Module == MalfAiModule.Overload && TryActive(ent.Comp.Brain, out var rule, out _) &&
        rule.Interference.TryGetValue(ent.Owner, out var effect) && effect == ent.Comp &&
        InterferenceActive(rule, ent.Owner, effect);

    private void OnOverloadOpen(Entity<MalfAiInterferenceComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || !Overloaded(ent))
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupEntity(Loc.GetString("malf-ai-overload-blocked"), ent.Owner, args.User);
    }

    private void OnOverloadOrder(Entity<MalfAiInterferenceComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        // Reject new orders from an already open UI, leaving previously accepted deliveries alone.
        if (args.Cancelled || args.UiKey is not VendingMachineUiKey.Key ||
            args.Message is not VendingMachineEjectMessage || !Overloaded(ent))
            return;

        args.Cancel();
        _popup.PopupEntity(Loc.GetString("malf-ai-overload-blocked"), ent.Owner, args.Actor);
    }
}
