using System.Linq;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Light.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Server.SurveillanceCamera;
using Content.Shared.APC;
using Content.Shared.DeviceNetwork.Events;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.Light;
using Content.Shared.Light.Components;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.UserInterface;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiBlackoutComponent
{
    internal EntityUid Grid;
}

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedVendingMachineSystem _vending = default!;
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
        SubscribeLocalEvent<MalfAiBlackoutSourceComponent, ExaminedEvent>(OnBlackoutSourceExamine);
        SubscribeLocalEvent<MalfAiBlackoutSourceComponent, ComponentShutdown>(OnBlackoutSourceShutdown);
        SubscribeLocalEvent<MalfAiBlackoutSourceComponent, ApcToggleMainBreakerMessage>(OnBlackoutSourceBreaker,
            after: [typeof(ApcSystem)]);
        SubscribeLocalEvent<MalfAiBlackoutSourceComponent, ApcToggleMainBreakerAttemptEvent>(OnBlackoutSourceAttempt);
        SubscribeLocalEvent<MalfAiBlackoutSourceComponent, EmpPulseEvent>(OnBlackoutSourceEmp, after: [typeof(ApcSystem)]);
        SubscribeLocalEvent<SurveillanceCameraComponent, BeforePacketSentEvent>(OnBlackoutCameraPacket);
        SubscribeLocalEvent<VendingMachineEjectComponent, ActivatableUIOpenAttemptEvent>(OnBlackoutOpen);
        SubscribeLocalEvent<VendingMachineEjectComponent, BoundUserInterfaceMessageAttempt>(OnBlackoutOrder);
    }

    private void StartBlackout(MalfAiRuleComponent rule, List<EntityUid> keys, int limit)
    {
        // Full LV service denial is authorized only if EVERY feeder was committed to this finale.
        // On a mixed or oversized network, retain the original direct-provider-only consequence.
        // A shared feeder consumes its actual number of APC slots, never an inflated extra budget.
        var candidates = new List<(EntityUid Node, string? Area, int Score, ApcNet Net, EntityUid[] Sources, bool FullDomain)>();
        var committed = keys.ToHashSet();
        var seenDomains = new HashSet<ApcNet>();
        foreach (var key in keys)
        {
            if (IsRemoving(key) || Paused(key) || !TryComp<ApcComponent>(key, out var apc) ||
                !apc.MainBreakerEnabled || apc.Net is not ApcNet net || net.Removed ||
                !TryComp<ApcPowerProviderComponent>(key, out var provider) ||
                !Transform(key).Anchored || Transform(key).GridUid is not { } grid || IsRemoving(grid) ||
                _stations.GetOwningStation(grid) != rule.Station || _stations.GetOwningStation(key) != rule.Station)
                continue;

            EntityUid[] sources = [key];
            var fullDomain = TryCommittedMajorDomain(rule.Station, key, committed, out var actual, out var allSources) &&
                             allSources.Length <= limit;
            if (fullDomain)
            {
                if (!seenDomains.Add(actual!))
                    continue;
                sources = allSources;
                net = actual!;
            }

            var score = fullDomain
                ? MajorCandidates(key, net, overlap: true).Count * 12
                : DirectFinaleCandidates(rule.Station, key, provider).Count * 12;

            // Keep the V5 visual pulses on the direct provider; only working machines use the LV snapshot.
            foreach (var receiver in provider.LinkedReceivers)
            {
                if (DirectFinaleReceiverInSector(rule.Station, receiver.Owner, key, receiver) &&
                    (HasComp<PoweredLightComponent>(receiver.Owner) || HasComp<VendingMachineEjectComponent>(receiver.Owner)))
                    score++;
            }
            candidates.Add((key, StockArea(key), Math.Min(score, 25), net, sources, fullDomain));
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
            var (uid, selected, _, domain, sources, fullDomain) = candidates[best];
            candidates.RemoveAt(best);
            if (sources.Length > limit || sources.Any(source => HasComp<MalfAiBlackoutComponent>(source) ||
                                                                HasComp<MalfAiBlackoutSourceComponent>(source)) ||
                IsRemoving(uid) || !TryComp<ApcPowerProviderComponent>(uid, out var provider) ||
                Transform(uid).GridUid is not { } grid || IsRemoving(grid) ||
                _stations.GetOwningStation(grid) != rule.Station)
                continue;

            var effect = AddComp<MalfAiBlackoutComponent>(uid);
            effect.Rule = rule;
            effect.Grid = grid;
            effect.Domain = domain;
            effect.FullDomain = fullDomain;
            effect.SourceApcs = sources;
            effect.PhysicalSources = domain.Apcs.Select(apc => apc.Owner).OrderBy(uid => uid).ToArray();
            foreach (var source in sources)
            {
                if (source != uid)
                    EnsureComp<MalfAiBlackoutSourceComponent>(source).Effect = effect;
            }
            effect.Until = Timing.CurTime + BlackoutDuration;
            effect.NextPulse = Timing.CurTime;
            PulseBlackout(uid, effect, provider);
            if (selected != null)
                areas.Add(selected);

            StartFinaleCircuitIsolation(uid, effect);
            limit -= sources.Length;
        }
    }

    private ApcPowerProviderComponent? BlackoutProvider(EntityUid uid, MalfAiBlackoutComponent effect) =>
        FinaleDomainStillIntact(uid, effect) ? CompOrNull<ApcPowerProviderComponent>(uid) : null;

    private bool HasRemainingBlackout(MalfAiRuleComponent rule)
    {
        var query = AllEntityQuery<MalfAiBlackoutComponent>();
        while (query.MoveNext(out var uid, out var effect))
        {
            if (effect.Rule == rule && !IsRemoving(uid) && BlackoutProvider(uid, effect) != null)
                return true;
        }

        return false;
    }

    private void TickBlackout(MalfAiRuleComponent rule)
    {
        if (!HasLiveStation(rule.Station))
        {
            ClearBlackout(rule);
            ClearCrisisFuses(rule);
            rule.NextIncidentTick = null;
            return;
        }

        var active = false;
        List<EntityUid>? failed = null;
        List<EntityUid>? failedEffects = null;
        var query = AllEntityQuery<MalfAiBlackoutComponent>();
        while (query.MoveNext(out var uid, out var effect))
        {
            if (effect.Rule != rule || IsRemoving(uid))
                continue;

            // It is a committed station incident, independent of the AI's current installation.
            // A reset of ANY feeder, or a rebuilt/split/merged domain, forgives that contour.
            if (BlackoutProvider(uid, effect) is not { } provider)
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
                (failed ??= []).AddRange(effect.SourceApcs);
                (failedEffects ??= []).Add(uid);
                continue;
            }

            TickFinaleCircuitIsolation(uid, effect);
            UpdateBlackoutTargets(effect, Timing.CurTime < effect.PulseEnd ? provider : null);
            if (!Paused(uid) && Timing.CurTime >= effect.NextPulse)
                PulseBlackout(uid, effect, provider);
        }

        if (failed != null && failedEffects != null)
        {
            foreach (var uid in failedEffects)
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
            var xform = Transform(uid);
            if (receiver.Provider != provider || IsRemoving(uid) || Paused(uid) ||
                !xform.Anchored || xform.GridUid != effect.Grid || xform.ParentUid != effect.Grid)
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
                     IsBlackoutVendor(apc, uid))
            {
                // Do not release pre-existing external suppression at the end of the pulse.
                var ownsSuppression = !eject.SuppressOrderPrediction;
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
                var xform = Transform(uid);
                var active = ours && keep != null && xform.Anchored &&
                             xform.GridUid == effect.Grid && xform.ParentUid == effect.Grid &&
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
                if (keep != null && IsBlackoutVendor(keep.Owner, uid))
                    continue;

                if (vendor.OwnsSuppression)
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
        CancelToolAttempts(ent.Comp);
        EndFinaleCircuitIsolation(ent.Comp);
        UpdateBlackoutTargets(ent.Comp);
        foreach (var source in ent.Comp.SourceApcs)
        {
            if (source == ent.Owner || TerminatingOrDeleted(source) ||
                !TryComp<MalfAiBlackoutSourceComponent>(source, out var marker) ||
                !ReferenceEquals(marker.Effect, ent.Comp))
                continue;
            marker.Effect = null;
            RemComp<MalfAiBlackoutSourceComponent>(source);
        }
    }

    private void OnBlackoutSourceExamine(Entity<MalfAiBlackoutSourceComponent> ent, ref ExaminedEvent args) =>
        ExamineBlackout(ent.Owner, ent.Comp.Effect, ref args);

    private void OnBlackoutSourceShutdown(Entity<MalfAiBlackoutSourceComponent> ent, ref ComponentShutdown args)
    {
        CancelToolAttempts(ent.Comp);
        EndSharedBlackout(ent.Comp);
    }

    private void OnBlackoutSourceBreaker(EntityUid uid, MalfAiBlackoutSourceComponent marker, ApcToggleMainBreakerMessage args) =>
        CheckSharedBlackoutBreaker(uid, marker);

    private void OnBlackoutSourceAttempt(Entity<MalfAiBlackoutSourceComponent> ent, ref ApcToggleMainBreakerAttemptEvent args) =>
        CheckSharedBlackoutBreaker(ent.Owner, ent.Comp);

    private void OnBlackoutSourceEmp(Entity<MalfAiBlackoutSourceComponent> ent, ref EmpPulseEvent args) =>
        CheckSharedBlackoutBreaker(ent.Owner, ent.Comp);

    // An engineer can turn off and reset another feeder between two incident ticks; the trip is
    // sufficient to contain this domain even if ordinary power has already been restored.
    private void CheckSharedBlackoutBreaker(EntityUid uid, MalfAiBlackoutSourceComponent marker)
    {
        if (TryComp<ApcComponent>(uid, out var apc) && !apc.MainBreakerEnabled)
            EndSharedBlackout(marker);
    }

    private void EndSharedBlackout(MalfAiBlackoutSourceComponent marker)
    {
        if (marker.Effect is { } effect && BlackoutOwner(effect) is { } owner)
            RemComp<MalfAiBlackoutComponent>(owner);
    }

    private EntityUid? BlackoutOwner(MalfAiBlackoutComponent effect)
    {
        var owner = effect.Owner;
        return !TerminatingOrDeleted(owner) && TryComp<MalfAiBlackoutComponent>(owner, out var current) &&
               ReferenceEquals(effect, current) ? owner : null;
    }

    private bool FinaleDomainStillIntact(EntityUid source, MalfAiBlackoutComponent effect)
    {
        if (!effect.Grid.IsValid() || IsRemoving(effect.Grid) ||
            _stations.GetOwningStation(effect.Grid) != effect.Rule.Station ||
            effect.Domain == null || effect.Domain.Removed || effect.SourceApcs.Length == 0 ||
            !effect.PhysicalSources.SequenceEqual(effect.Domain.Apcs.Select(apc => apc.Owner).OrderBy(uid => uid)))
            return false;

        foreach (var apcUid in effect.SourceApcs)
        {
            if (IsRemoving(apcUid) || Paused(apcUid) || effect.Rule.ProtectedUntil.ContainsKey(apcUid) ||
                !TryComp<ApcComponent>(apcUid, out var apc) ||
                !ReferenceEquals(apc.Net, effect.Domain) || !apc.MainBreakerEnabled ||
                !Transform(apcUid).Anchored || Transform(apcUid).GridUid != effect.Grid ||
                _stations.GetOwningStation(apcUid) != effect.Rule.Station)
                return false;
        }

        return !effect.FullDomain ||
               TryCommittedMajorDomain(effect.Rule.Station, source, effect.SourceApcs.ToHashSet(), out var domain, out var sources) &&
               ReferenceEquals(effect.Domain, domain) && effect.SourceApcs.SequenceEqual(sources);
    }

    private bool DirectFinaleReceiverInSector(EntityUid station, EntityUid uid, EntityUid source, ApcPowerReceiverComponent receiver)
    {
        if (IsRemoving(uid) || Paused(uid) || receiver.Deleted ||
            !TryComp<ApcPowerReceiverComponent>(uid, out var current) || !ReferenceEquals(receiver, current) ||
            receiver.Provider?.Owner != source || !Transform(uid).Anchored)
            return false;

        var grid = Transform(source).GridUid;
        return grid != null && Transform(uid).ParentUid == grid &&
               _stations.GetOwningStation(uid) == station;
    }

    private List<(EntityUid Uid, ApcPowerReceiverComponent Receiver, int Priority)> DirectFinaleCandidates(
        EntityUid station, EntityUid source, ApcPowerProviderComponent provider)
    {
        var devices = new List<(EntityUid, ApcPowerReceiverComponent, int)>();
        foreach (var receiver in provider.LinkedReceivers)
        {
            var uid = receiver.Owner;
            if (DirectFinaleReceiverInSector(station, uid, source, receiver) &&
                MajorMachinePriority(uid) is var priority && priority >= 0 &&
                (receiver.Powered && _power.IsPoweredCalculate(receiver) || HasComp<MalfAiMachineIsolationComponent>(uid)))
                devices.Add((uid, receiver, priority));
        }
        devices.Sort((a, b) => a.Item3 != b.Item3 ? a.Item3.CompareTo(b.Item3) : a.Item1.CompareTo(b.Item1));
        return devices;
    }

    private void StartFinaleCircuitIsolation(EntityUid apc, MalfAiBlackoutComponent effect)
    {
        if (effect.Domain == null || !TryComp<ApcPowerProviderComponent>(apc, out var provider))
            return;
        var devices = effect.FullDomain
            ? MajorCandidates(apc, effect.Domain, overlap: true)
            : DirectFinaleCandidates(effect.Rule.Station, apc, provider);
        foreach (var device in devices)
        {
            AcquireMajorIsolation(device.Uid, device.Receiver, effect);
            effect.MajorMachines.Add(device.Uid, device.Receiver);
            if (effect.MajorMachines.Count == MalfAiRuleComponent.SectorIsolationDevices)
                break;
        }
    }

    private void TickFinaleCircuitIsolation(EntityUid apc, MalfAiBlackoutComponent effect)
    {
        foreach (var (uid, receiver) in effect.MajorMachines)
        {
            var sameCircuit = effect.FullDomain
                ? CommittedMajorReceiverInSector(effect.Rule.Station, uid, apc, receiver, effect.SourceApcs, effect.Domain)
                : DirectFinaleReceiverInSector(effect.Rule.Station, uid, apc, receiver);
            if (sameCircuit)
                continue;
            effect.MajorMachines.Remove(uid);
            ReleaseMajorIsolation(uid, receiver, effect);
        }
    }

    private void EndFinaleCircuitIsolation(MalfAiBlackoutComponent effect)
    {
        foreach (var (uid, receiver) in effect.MajorMachines)
            ReleaseMajorIsolation(uid, receiver, effect);
        effect.MajorMachines.Clear();
    }

    // Drop only surveillance router requests. Never force cameras back on after a wire cut or EMP.
    private void OnBlackoutCameraPacket(Entity<SurveillanceCameraComponent> ent, ref BeforePacketSentEvent args)
    {
        if (!args.Cancelled && HasComp<SurveillanceCameraRouterComponent>(args.Sender) && CameraJammed(ent))
            args.Cancelled = true;
    }

    private bool ActiveBlackoutSource(EntityUid uid, MalfAiBlackoutComponent effect) =>
        IsPendingCrisis(effect.Rule) && Timing.CurTime < effect.Rule.CrisisDeadline &&
        effect.SourceApcs.Contains(uid) && BlackoutOwner(effect) is { } owner && FinaleDomainStillIntact(owner, effect);

    private void OnBlackoutExamine(Entity<MalfAiBlackoutComponent> ent, ref ExaminedEvent args) =>
        ExamineBlackout(ent.Owner, ent.Comp, ref args);

    private void ExamineBlackout(EntityUid uid, MalfAiBlackoutComponent? effect, ref ExaminedEvent args)
    {
        if (effect == null || !ActiveBlackoutSource(uid, effect))
            return;

        args.PushText(Loc.GetString("malf-ai-blackout-examine"));
        if (args.IsInDetailsRange && !HasComp<MalfAiLinkedComponent>(uid))
            args.PushText(Loc.GetString("malf-ai-crisis-examine-local"));
    }

    private bool IsBlackoutVendor(EntityUid apc, EntityUid target)
    {
        // Only snack and drink inventories. Never disable medical, emergency or department equipment.
        return IsPoweredSectorDevice(apc, target) && HasComp<VendingMachineEjectComponent>(target) &&
               TryComp<VendingMachineComponent>(target, out var machine) && !machine.Broken &&
               machine.PackPrototypeId.Id is "GetmoreChocolateCorpInventory" or "DiscountDansInventory" or
                   "HotDrinksMachineInventory" or "RobustSoftdrinksInventory" or "SodaInventory" or "SpaceUpInventory" or
                   "StarkistInventory" or "ShamblersJuiceInventory" or "PwrGameInventory" or "DrGibbInventory" or "SmiteInventory";
    }

    private bool BlackoutBlocks(Entity<VendingMachineEjectComponent> ent) =>
        TryComp<ApcPowerReceiverComponent>(ent.Owner, out var receiver) && receiver.Provider is { } provider &&
        TryComp<MalfAiBlackoutComponent>(provider.Owner, out var effect) && Timing.CurTime < effect.PulseEnd &&
        effect.Vendors.TryGetValue(ent.Owner, out var vendor) && vendor.Eject == ent.Comp &&
        IsBlackoutVendor(provider.Owner, ent.Owner);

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
