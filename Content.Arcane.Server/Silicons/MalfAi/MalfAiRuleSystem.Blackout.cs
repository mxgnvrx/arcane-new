using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Light.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.APC;
using Content.Shared.Examine;
using Content.Shared.Light.Components;
using Content.Shared.UserInterface;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private void InitializeBlackout()
    {
        SubscribeLocalEvent<MalfAiBlackoutComponent, ExaminedEvent>(OnBlackoutExamine);
        SubscribeLocalEvent<MalfAiBlackoutComponent, ComponentShutdown>(OnBlackoutShutdown);
        SubscribeLocalEvent<MalfAiBlackoutComponent, ApcToggleMainBreakerMessage>(OnBlackoutBreaker,
            after: [typeof(ApcSystem)]);
        SubscribeLocalEvent<VendingMachineEjectComponent, ActivatableUIOpenAttemptEvent>(OnBlackoutOpen);
        SubscribeLocalEvent<VendingMachineEjectComponent, BoundUserInterfaceMessageAttempt>(OnBlackoutOrder);
    }

    private void StartBlackout(MalfAiRuleComponent rule, List<EntityUid> keys, int limit)
    {
        // Prefer sectors where the first pulse can actually reach equipment.
        for (var i = 0; i < keys.Count && limit > 0; i++)
        {
            var uid = keys[i];
            if (IsRemoving(uid) || HasComp<MalfAiBlackoutComponent>(uid) ||
                !TryComp<ApcPowerProviderComponent>(uid, out var provider))
                continue;

            var effect = AddComp<MalfAiBlackoutComponent>(uid);
            effect.Rule = rule;
            effect.Until = Timing.CurTime + TimeSpan.FromMinutes(3);
            PulseBlackout(uid, effect, provider);
            if (effect.Lights.Count == 0 && effect.Vendors.Count == 0 && keys.Count - i > limit)
            {
                RemComp<MalfAiBlackoutComponent>(uid);
                continue;
            }

            limit--;
        }
    }

    private void TickBlackout(MalfAiRuleComponent rule)
    {
        var active = false;
        var query = AllEntityQuery<MalfAiBlackoutComponent>();
        while (query.MoveNext(out var uid, out var effect))
        {
            if (effect.Rule != rule || IsRemoving(uid))
                continue;

            // Only a completed repair sets protection. Losing the controller also unlinks the APC.
            if (Timing.CurTime >= effect.Until || rule.ProtectedUntil.ContainsKey(uid) ||
                !TryComp<ApcComponent>(uid, out var apc) || !apc.MainBreakerEnabled ||
                !TryComp<ApcPowerProviderComponent>(uid, out var provider) || !Transform(uid).Anchored ||
                _stations.GetOwningStation(uid) != rule.Station)
            {
                RemComp<MalfAiBlackoutComponent>(uid);
                continue;
            }

            active = true;
            ReleaseBlackoutTargets(effect, Timing.CurTime < effect.PulseEnd ? provider : null);
            if (!Paused(uid) && Timing.CurTime >= effect.NextPulse)
                PulseBlackout(uid, effect, provider);
        }

        if (!active)
            rule.NextIncidentTick = null;
    }

    private void ClearBlackout(MalfAiRuleComponent rule)
    {
        var query = AllEntityQuery<MalfAiBlackoutComponent>();
        while (query.MoveNext(out var uid, out var effect))
        {
            if (effect.Rule == rule && !TerminatingOrDeleted(uid))
                RemComp<MalfAiBlackoutComponent>(uid);
        }
    }

    private void PulseBlackout(EntityUid apc, MalfAiBlackoutComponent effect, ApcPowerProviderComponent provider)
    {
        effect.NextPulse = Timing.CurTime + TimeSpan.FromSeconds(20);
        effect.PulseEnd = Timing.CurTime + TimeSpan.FromSeconds(12);
        if (effect.PulseEnd > effect.Until)
            effect.PulseEnd = effect.Until;

        foreach (var receiver in provider.LinkedReceivers)
        {
            var uid = receiver.Owner;
            if (receiver.Provider != provider || IsRemoving(uid) || Paused(uid) ||
                !Transform(uid).Anchored || Transform(uid).GridUid != Transform(apc).GridUid)
                continue;

            // Blink through the standard visualizer. Never change the switch, bulb or power receiver.
            if (TryComp<PoweredLightComponent>(uid, out var light) && light.CurrentLit &&
                !HasComp<EmergencyLightComponent>(uid) && !HasComp<BlinkingPoweredLightComponent>(uid))
            {
                var blink = AddComp<BlinkingPoweredLightComponent>(uid);
                blink.StopBlinkingTime = effect.PulseEnd;
                Dirty(uid, blink);
                effect.Lights.Add(uid, blink);
            }
            else if (TryComp<VendingMachineEjectComponent>(uid, out var eject) && !eject.SuppressOrderPrediction &&
                     ValidTarget(apc, uid, MalfAiModule.Overload))
            {
                effect.Vendors.Add(uid, eject);
                _vending.SetOrderPredictionSuppressed(uid, true);
            }
        }
    }

    private void ReleaseBlackoutTargets(MalfAiBlackoutComponent effect, ApcPowerProviderComponent? keep = null)
    {
        foreach (var (uid, blink) in effect.Lights)
        {
            if (!blink.Deleted && !IsRemoving(uid) && blink.StopBlinkingTime == effect.PulseEnd)
            {
                if (keep != null && CompOrNull<ApcPowerReceiverComponent>(uid)?.Provider == keep)
                    continue;

                RemComp<BlinkingPoweredLightComponent>(uid);
            }
            effect.Lights.Remove(uid);
        }

        foreach (var (uid, eject) in effect.Vendors)
        {
            if (!eject.Deleted && !IsRemoving(uid))
            {
                if (keep != null && ValidTarget(keep.Owner, uid, MalfAiModule.Overload))
                    continue;

                if (!HasComp<MalfAiInterferenceComponent>(uid))
                    _vending.SetOrderPredictionSuppressed(uid, false);
            }
            effect.Vendors.Remove(uid);
        }
    }

    private void OnBlackoutShutdown(Entity<MalfAiBlackoutComponent> ent, ref ComponentShutdown args) =>
        ReleaseBlackoutTargets(ent.Comp);

    private void OnBlackoutBreaker(EntityUid uid, MalfAiBlackoutComponent component, ApcToggleMainBreakerMessage args)
    {
        // Observe the actual result after access checks, including a fast off/on between ticks.
        if (TryComp<ApcComponent>(uid, out var apc) && !apc.MainBreakerEnabled)
            RemComp<MalfAiBlackoutComponent>(uid);
    }

    private void OnBlackoutExamine(Entity<MalfAiBlackoutComponent> ent, ref ExaminedEvent args)
    {
        args.PushText(Loc.GetString("malf-ai-blackout-examine"));
    }

    private bool BlackoutBlocks(Entity<VendingMachineEjectComponent> ent) =>
        TryComp<ApcPowerReceiverComponent>(ent.Owner, out var receiver) && receiver.Provider is { } provider &&
        TryComp<MalfAiBlackoutComponent>(provider.Owner, out var effect) && Timing.CurTime < effect.PulseEnd &&
        effect.Vendors.TryGetValue(ent.Owner, out var eject) && eject == ent.Comp &&
        ValidTarget(provider.Owner, ent.Owner, MalfAiModule.Overload);

    private void OnBlackoutOpen(Entity<VendingMachineEjectComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (!BlackoutBlocks(ent))
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupEntity(Loc.GetString("malf-ai-blackout-vendor"), ent.Owner, args.User);
    }

    private void OnBlackoutOrder(Entity<VendingMachineEjectComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (args.UiKey is not VendingMachineUiKey.Key || args.Message is not VendingMachineEjectMessage ||
            !BlackoutBlocks(ent))
            return;

        args.Cancel();
        _popup.PopupEntity(Loc.GetString("malf-ai-blackout-vendor"), ent.Owner, args.Actor);
    }
}
