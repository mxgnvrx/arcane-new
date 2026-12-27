using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Light.Components;
using Content.Server.Power.Components;
using Content.Server.SurveillanceCamera;
using Content.Shared.DeviceNetwork.Events;
using Content.Shared.Examine;
using Content.Shared.Light;
using Content.Shared.Light.Components;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.UserInterface;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedPointLightSystem _pointLight = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;

    private static readonly TimeSpan BlackoutWarning = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BlackoutDarkness = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan BlackoutPeriod = TimeSpan.FromSeconds(20);
    private static TimeSpan BlackoutDuration => CrisisContainmentWindow;

    private void InitializeBlackout()
    {
        InitializeCrisisFuses();
        SubscribeLocalEvent<MalfAiBlackoutComponent, ExaminedEvent>(OnBlackoutExamine);
        SubscribeLocalEvent<MalfAiBlackoutComponent, ComponentShutdown>(OnBlackoutShutdown);
        SubscribeLocalEvent<SurveillanceCameraComponent, BeforePacketSentEvent>(OnBlackoutCameraPacket);
        SubscribeLocalEvent<VendingMachineEjectComponent, ActivatableUIOpenAttemptEvent>(OnBlackoutOpen);
        SubscribeLocalEvent<VendingMachineEjectComponent, BoundUserInterfaceMessageAttempt>(OnBlackoutOrder);
    }

    private void StartBlackout(MalfAiRuleComponent rule, List<EntityUid> keys, int limit)
    {
        // Consider only the locked network. Rank once, not every frame: prioritize actual
        // production/medical equipment and spread the loss across distinct departments.
        var candidates = new List<(EntityUid Node, string? Area, int Score)>();
        foreach (var key in keys)
        {
            if (IsRemoving(key) || !TryComp<ApcPowerProviderComponent>(key, out var provider))
                continue;
            var score = 0;
            foreach (var receiver in provider.LinkedReceivers)
            {
                if (!MajorReceiverInSector(receiver.Owner, key, receiver))
                    continue;
                if (MajorMachinePriority(receiver.Owner) >= 0)
                    score += 12;
                else if (HasComp<PoweredLightComponent>(receiver.Owner) || HasComp<VendingMachineEjectComponent>(receiver.Owner))
                    score++;
            }
            candidates.Add((key, StockArea(key), Math.Min(score, 25)));
        }

        rule.CrisisDeadline = Timing.CurTime + CrisisContainmentWindow;
        var areas = new HashSet<string>();
        while (candidates.Count > 0 && limit > 0)
        {
            var best = 0;
            var bestScore = -1;
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                var score = candidate.Score + (candidate.Area is { } area && !areas.Contains(area) ? 30 : 0);
                if (score <= bestScore)
                    continue;
                best = i;
                bestScore = score;
            }
            var (uid, selected, _) = candidates[best];
            candidates.RemoveAt(best);
            if (IsRemoving(uid) || HasComp<MalfAiBlackoutComponent>(uid) ||
                !TryComp<ApcPowerProviderComponent>(uid, out var provider))
                continue;

            var effect = AddComp<MalfAiBlackoutComponent>(uid);
            effect.Rule = rule;
            effect.Until = Timing.CurTime + BlackoutDuration;
            effect.NextPulse = Timing.CurTime;
            PulseBlackout(uid, effect, provider);
            if (selected != null)
                areas.Add(selected);

            StartFinaleCircuitIsolation(uid, effect);
            limit--;
        }
    }

    private void TickBlackout(MalfAiRuleComponent rule)
    {
        var active = false;
        List<EntityUid>? failed = null;
        var query = AllEntityQuery<MalfAiBlackoutComponent>();
        while (query.MoveNext(out var uid, out var effect))
        {
            if (effect.Rule != rule || IsRemoving(uid))
                continue;

            // Only a completed repair sets protection. Losing the controller also unlinks the APC.
            if (rule.ProtectedUntil.ContainsKey(uid) ||
                !TryComp<ApcComponent>(uid, out var apc) || !apc.MainBreakerEnabled ||
                !TryComp<ApcPowerProviderComponent>(uid, out var provider) || !Transform(uid).Anchored ||
                _stations.GetOwningStation(uid) != rule.Station)
            {
                RemComp<MalfAiBlackoutComponent>(uid);
                continue;
            }

            if (!active)
            {
                // Rejoin the victory clock even if the incident scheduler skipped whole seconds.
                var victory = effect.Until - BlackoutDuration;
                var elapsed = (Timing.CurTime - victory).Ticks / TimeSpan.TicksPerSecond;
                rule.NextIncidentTick = victory + TimeSpan.FromSeconds(elapsed + 1);
                active = true;
            }
            if (Timing.CurTime >= rule.CrisisDeadline)
            {
                (failed ??= []).Add(uid);
                continue;
            }

            TickFinaleCircuitIsolation(uid, effect);
            UpdateBlackoutTargets(effect, Timing.CurTime < effect.PulseEnd ? provider : null);
            if (!Paused(uid) && Timing.CurTime >= effect.NextPulse)
                PulseBlackout(uid, effect, provider);
        }

        if (failed != null)
        {
            foreach (var uid in failed)
                RemComp<MalfAiBlackoutComponent>(uid);
            BreachStation(rule, failed);
            rule.NextIncidentTick = null;
        }
        else if (!active)
        {
            ContainStation(rule);
            rule.NextIncidentTick = null;
        }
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
        // Skip missed cycles without replaying them or shifting subsequent deadlines.
        var late = (Timing.CurTime - effect.NextPulse).Ticks % BlackoutPeriod.Ticks;
        var start = Timing.CurTime - TimeSpan.FromTicks(late);
        effect.NextPulse = start + BlackoutPeriod;
        effect.PulseEnd = start + BlackoutWarning + BlackoutDarkness;
        if (Timing.CurTime >= effect.PulseEnd)
            return;

        foreach (var receiver in provider.LinkedReceivers)
        {
            var uid = receiver.Owner;
            if (receiver.Provider != provider || IsRemoving(uid) || Paused(uid) ||
                !Transform(uid).Anchored || Transform(uid).GridUid != Transform(apc).GridUid)
                continue;

            // Warn through the standard visualizer before cutting the light output.
            if (TryComp<PoweredLightComponent>(uid, out var light) && light.CurrentLit &&
                _pointLight.TryGetLight(uid, out var source) && source.Enabled && HasComp<AppearanceComponent>(uid) &&
                !HasComp<EmergencyLightComponent>(uid) && !HasComp<BlinkingPoweredLightComponent>(uid))
            {
                var blink = AddComp<BlinkingPoweredLightComponent>(uid);
                blink.StopBlinkingTime = effect.PulseEnd;
                Dirty(uid, blink);
                effect.Lights.Add(uid, blink);
                if (Timing.CurTime >= start + BlackoutWarning)
                    UpdateBlackoutLight(uid, effect, true);
            }
            else if (TryComp<VendingMachineEjectComponent>(uid, out var eject) &&
                     ValidTarget(apc, uid, MalfAiModule.Overload))
            {
                // Overload shares suppression with us. Preserve any pre-existing external suppression.
                var ownsSuppression = !eject.SuppressOrderPrediction || HasOverload(uid);
                effect.Vendors.Add(uid, (eject, ownsSuppression));
                _vending.SetOrderPredictionSuppressed(uid, true);
            }
        }
    }

    private void UpdateBlackoutTargets(MalfAiBlackoutComponent effect, ApcPowerProviderComponent? keep = null)
    {
        foreach (var (uid, blink) in effect.Lights)
        {
            if (!IsRemoving(uid))
            {
                var ours = !blink.Deleted && blink.StopBlinkingTime == effect.PulseEnd;
                var active = ours && keep != null && Transform(uid).Anchored &&
                             !HasComp<EmergencyLightComponent>(uid) &&
                             CompOrNull<ApcPowerReceiverComponent>(uid)?.Provider == keep;
                if (UpdateBlackoutLight(uid, effect, active))
                    continue;

                if (ours)
                    RemComp<BlinkingPoweredLightComponent>(uid);
            }
            effect.Lights.Remove(uid);
        }

        foreach (var (uid, vendor) in effect.Vendors)
        {
            if (!vendor.Eject.Deleted && !IsRemoving(uid))
            {
                if (keep != null && ValidTarget(keep.Owner, uid, MalfAiModule.Overload))
                    continue;

                if (vendor.OwnsSuppression && !HasOverload(uid))
                    _vending.SetOrderPredictionSuppressed(uid, false);
            }
            effect.Vendors.Remove(uid);
        }
    }

    // Keep the switch, bulb and power load under the fixture's control. Only mask its output.
    private bool UpdateBlackoutLight(EntityUid uid, MalfAiBlackoutComponent effect, bool active)
    {
        if (!TryComp<PoweredLightComponent>(uid, out var light) || !light.On || !light.CurrentLit ||
            !_pointLight.TryGetLight(uid, out var source) || !TryComp<AppearanceComponent>(uid, out var appearance))
            return false;

        if (active)
        {
            // End the warning once. A subsequent switch or power change takes precedence.
            if (Timing.CurTime >= effect.PulseEnd - BlackoutDarkness &&
                _appearance.TryGetData<bool>(uid, PoweredLightVisuals.Blinking, out var warning, appearance) && warning)
            {
                _appearance.SetData(uid, PoweredLightVisuals.Blinking, false, appearance);
                if (source.Enabled)
                {
                    _pointLight.SetEnabled(uid, false, source);
                    if (!source.Enabled)
                        _appearance.SetData(uid, PoweredLightVisuals.BulbState, PoweredLightState.Off, appearance);
                }
            }
            return true;
        }

        // The blink can expire before the next incident tick. Restore only our dark output.
        if (!source.Enabled &&
            _appearance.TryGetData<PoweredLightState>(uid, PoweredLightVisuals.BulbState, out var state, appearance) &&
            state == PoweredLightState.Off)
        {
            _pointLight.SetEnabled(uid, true, source);
            if (source.Enabled)
                _appearance.SetData(uid, PoweredLightVisuals.BulbState, PoweredLightState.On, appearance);
        }
        return false;
    }

    private void OnBlackoutShutdown(Entity<MalfAiBlackoutComponent> ent, ref ComponentShutdown args)
    {
        EndFinaleCircuitIsolation(ent.Comp);
        UpdateBlackoutTargets(ent.Comp);
    }

    // Drop only surveillance router requests. Never force cameras back on after a wire cut or EMP.
    private void OnBlackoutCameraPacket(Entity<SurveillanceCameraComponent> ent, ref BeforePacketSentEvent args)
    {
        if (!args.Cancelled && HasComp<SurveillanceCameraRouterComponent>(args.Sender) && CameraJammed(ent))
            args.Cancelled = true;
    }

    private void OnBlackoutExamine(Entity<MalfAiBlackoutComponent> ent, ref ExaminedEvent args)
    {
        args.PushText(Loc.GetString("malf-ai-blackout-examine"));
    }

    private bool HasOverload(EntityUid uid) =>
        TryComp<MalfAiInterferenceComponent>(uid, out var effect) && effect.Module == MalfAiModule.Overload;

    private bool BlackoutBlocks(Entity<VendingMachineEjectComponent> ent) =>
        TryComp<ApcPowerReceiverComponent>(ent.Owner, out var receiver) && receiver.Provider is { } provider &&
        TryComp<MalfAiBlackoutComponent>(provider.Owner, out var effect) && Timing.CurTime < effect.PulseEnd &&
        effect.Vendors.TryGetValue(ent.Owner, out var vendor) && vendor.Eject == ent.Comp &&
        ValidTarget(provider.Owner, ent.Owner, MalfAiModule.Overload);

    private void OnBlackoutOpen(Entity<VendingMachineEjectComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || !BlackoutBlocks(ent))
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupEntity(Loc.GetString("malf-ai-blackout-vendor"), ent.Owner, args.User);
    }

    private void OnBlackoutOrder(Entity<VendingMachineEjectComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (args.Cancelled || args.UiKey is not VendingMachineUiKey.Key || args.Message is not VendingMachineEjectMessage ||
            !BlackoutBlocks(ent))
            return;

        args.Cancel();
        _popup.PopupEntity(Loc.GetString("malf-ai-blackout-vendor"), ent.Owner, args.Actor);
    }
}
