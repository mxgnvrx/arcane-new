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

    private static readonly TimeSpan BlackoutWarning = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BlackoutDarkness = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan BlackoutPeriod = TimeSpan.FromSeconds(20);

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

            // Count ordinary light fixtures on the actual authorized LV domain as well as workstations.
            IEnumerable<ApcPowerReceiverComponent> receivers = fullDomain ? MajorDomainReceivers(key, net) : provider.LinkedReceivers;
            foreach (var receiver in receivers)
            {
                if ((fullDomain || DirectFinaleReceiverInSector(rule.Station, receiver.Owner, key, receiver)) &&
                    (HasComp<PoweredLightComponent>(receiver.Owner) && !HasComp<EmergencyLightComponent>(receiver.Owner) ||
                     HasComp<VendingMachineEjectComponent>(receiver.Owner)))
                    score++;
            }
            candidates.Add((key, StockArea(key), Math.Min(score, 25), net, sources, fullDomain));
        }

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
            effect.NextPulse = Timing.CurTime;
            PulseBlackout(uid, effect, provider);
            if (selected != null)
                areas.Add(selected);

            StartFinaleCircuitIsolation(uid, effect);
            StartFinaleLighting(uid, effect, provider);
            limit -= sources.Length;
        }
    }

    private ApcPowerProviderComponent? BlackoutProvider(EntityUid uid, MalfAiBlackoutComponent effect) =>
        FinaleDomainStillIntact(uid, effect) ? CompOrNull<ApcPowerProviderComponent>(uid) : null;

    private void TickBlackout(MalfAiRuleComponent rule)
    {
        var query = AllEntityQuery<MalfAiBlackoutComponent>();
        while (query.MoveNext(out var uid, out var effect))
        {
            if (effect.Rule != rule || IsRemoving(uid))
                continue;

            // Any repaired feeder or changed topology permanently releases this contour.
            if (BlackoutProvider(uid, effect) is not { } provider)
            {
                RemComp<MalfAiBlackoutComponent>(uid);
                continue;
            }

            TickFinaleCircuitIsolation(uid, effect);
            TickFinaleLighting(uid, effect);
            UpdateBlackoutTargets(effect, Timing.CurTime < effect.PulseEnd ? provider : null);
            if (!Paused(uid) && Timing.CurTime >= effect.NextPulse)
                PulseBlackout(uid, effect, provider);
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

            if (TryComp<VendingMachineEjectComponent>(uid, out var eject) && IsBlackoutVendor(apc, uid))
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

    // Blackout cuts the actual receiver only, never the main breaker or whole LV network.
    // The light switch stays untouched; removing the lease restores only our interruption.
    private void StartFinaleLighting(EntityUid apc, MalfAiBlackoutComponent effect, ApcPowerProviderComponent provider)
    {
        effect.DarkAfter = Timing.CurTime + BlackoutWarning;
        IEnumerable<ApcPowerReceiverComponent> receivers = effect.FullDomain && effect.Domain is { } net
            ? MajorDomainReceivers(apc, net)
            : provider.LinkedReceivers;
        foreach (var receiver in receivers)
        {
            var uid = receiver.Owner;
            if (!HasComp<PoweredLightComponent>(uid) || HasComp<EmergencyLightComponent>(uid) ||
                !FinaleLightInDomain(apc, effect, uid, receiver) || !effect.LightingTargets.TryAdd(uid, receiver))
                continue;
            if (!TryComp<PoweredLightComponent>(uid, out var light) || !light.CurrentLit || HasComp<BlinkingPoweredLightComponent>(uid))
                continue;
            var blink = AddComp<BlinkingPoweredLightComponent>(uid);
            blink.StopBlinkingTime = effect.DarkAfter;
            Dirty(uid, blink);
            effect.Lights.Add(uid, blink);
        }
    }

    private bool FinaleLightInDomain(EntityUid apc, MalfAiBlackoutComponent effect, EntityUid uid, ApcPowerReceiverComponent receiver) =>
        !HasComp<EmergencyLightComponent>(uid) && HasComp<PoweredLightComponent>(uid) &&
        (effect.FullDomain
            ? CommittedMajorReceiverInSector(effect.Rule.Station, uid, apc, receiver, effect.SourceApcs, effect.Domain)
            : DirectFinaleReceiverInSector(effect.Rule.Station, uid, apc, receiver));

    private void TickFinaleLighting(EntityUid apc, MalfAiBlackoutComponent effect)
    {
        foreach (var (uid, receiver) in effect.LightingTargets)
        {
            if (!FinaleLightInDomain(apc, effect, uid, receiver))
            {
                DropFinaleLight(effect, uid, receiver);
                effect.LightingTargets.Remove(uid);
                continue;
            }
            if (Timing.CurTime < effect.DarkAfter || !effect.DarkLights.Add(uid))
                continue;
            DropFinaleWarning(effect, uid);
            receiver.AddCircuitInhibitor(effect);
        }
    }

    private void DropFinaleWarning(MalfAiBlackoutComponent effect, EntityUid uid)
    {
        if (effect.Lights.Remove(uid, out var blink) && !IsRemoving(uid) && !blink.Deleted &&
            blink.StopBlinkingTime == effect.DarkAfter)
            RemComp<BlinkingPoweredLightComponent>(uid);
    }

    private void DropFinaleLight(MalfAiBlackoutComponent effect, EntityUid uid, ApcPowerReceiverComponent receiver)
    {
        DropFinaleWarning(effect, uid);
        if (effect.DarkLights.Remove(uid))
            receiver.RemoveCircuitInhibitor(effect);
    }

    private void OnBlackoutShutdown(Entity<MalfAiBlackoutComponent> ent, ref ComponentShutdown args)
    {
        CancelToolAttempts(ent.Comp);
        EndFinaleCircuitIsolation(ent.Comp);
        foreach (var (uid, receiver) in ent.Comp.LightingTargets)
            DropFinaleLight(ent.Comp, uid, receiver);
        ent.Comp.LightingTargets.Clear();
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
            if (!IsLiveLink(effect.Rule, apcUid) || effect.Rule.ProtectedUntil.ContainsKey(apcUid) ||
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
        (effect.Rule.Finalizing && FinaleControllerLive(effect.Rule) || IsActiveReinforcement(effect.Rule)) &&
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
