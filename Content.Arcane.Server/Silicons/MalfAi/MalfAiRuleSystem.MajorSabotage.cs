using System.Linq;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Cargo.Components;
using Content.Server.Chemistry.Components;
using Content.Server.Cloning.Components;
using Content.Server.Medical.Components;
using Content.Server.Medical.CrewMonitoring;
using Content.Server.Power.Components;
using Content.Server.Power.NodeGroups;
using Content.Server.Research.Components;
using Content.Server.SurveillanceCamera;
using Content.Shared.Cargo.Components;
using Content.Shared.CriminalRecords.Components;
using Content.Shared.Examine;
using Content.Shared.Kitchen.Components;
using Content.Shared.Lathe;
using Content.Shared.Power;
using Content.Shared.Radio;
using Content.Shared.Research.Components;
using Content.Shared.SurveillanceCamera.Components;
using Content.Shared.UserInterface;
using Content.Shared.Xenoarchaeology.Equipment.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedUserInterfaceSystem _majorUi = default!;
    [Dependency] private SurveillanceCameraSystem _majorCameras = default!;

    // One entry per active field, not per radio/headset. Ordinary rounds take the empty fast path.
    private readonly HashSet<EntityUid> _activeSectorSilencers = new();

    private void InitializeMajorSabotage()
    {
        SubscribeLocalEvent<RadioSendAttemptEvent>(OnMajorRadioSend);
        SubscribeLocalEvent<RadioReceiveAttemptEvent>(OnMajorRadioReceive);
        SubscribeLocalEvent<MalfAiSectorSilenceComponent, ComponentShutdown>(OnMajorSilencerShutdown);
        SubscribeLocalEvent<MalfAiSectorSilenceComponent, ExaminedEvent>(OnMajorSilencerExamine);
        SubscribeLocalEvent<MalfAiMachineIsolationComponent, ExaminedEvent>(OnMajorMachineExamine);
        SubscribeLocalEvent<MalfAiMachineIsolationComponent, ActivatableUIOpenAttemptEvent>(OnMajorMachineOpen);
        SubscribeLocalEvent<MalfAiMachineIsolationComponent, BoundUserInterfaceMessageAttempt>(OnMajorMachineOrder);
    }

    // Only meaningful workstations; never let a light, door, camera, APC, or reactor use up a sector slot.
    private int MajorMachinePriority(EntityUid uid)
    {
        if (HasComp<LatheComponent>(uid) || HasComp<ChemMasterComponent>(uid) || HasComp<CargoOrderConsoleComponent>(uid))
            return 0;
        if (HasComp<ReagentDispenserComponent>(uid) || HasComp<ResearchConsoleComponent>(uid) ||
            HasComp<MedicalScannerComponent>(uid) || HasComp<CargoPalletConsoleComponent>(uid) ||
            HasComp<CargoBountyConsoleComponent>(uid) || HasComp<ArtifactAnalyzerComponent>(uid) ||
            HasComp<AnalysisConsoleComponent>(uid) || HasComp<ResearchServerControlConsoleComponent>(uid) ||
            HasComp<CloningConsoleComponent>(uid) || HasComp<ReagentGrinderComponent>(uid))
            return 1;
        if (HasComp<CrewMonitoringConsoleComponent>(uid) || HasComp<CriminalRecordsConsoleComponent>(uid) ||
            HasComp<PowerMonitoringConsoleComponent>(uid))
            return 2;
        return -1;
    }

    internal List<(NetEntity Id, string Name)> MajorDeviceTargets(MalfAiRuleComponent rule, EntityUid apc)
    {
        var result = new List<(NetEntity, string)>();
        if (!TryMajorDomain(rule, apc, out var net, out _))
            return result;
        foreach (var device in MajorCandidates(apc, net))
        {
            result.Add((GetNetEntity(device.Uid), MetaData(device.Uid).EntityName));
            if (result.Count == MalfAiRuleComponent.SectorIsolationDevices)
                break;
        }
        return result;
    }

    private List<(EntityUid Source, ApcNet Net, EntityUid[] SourceApcs)> MajorSectors(MalfAiRuleComponent rule, EntityUid apc)
    {
        var domains = new List<(EntityUid, ApcNet, EntityUid[])>();
        if (!TryMajorDomain(rule, apc, out var first, out var firstSources))
            return domains;

        domains.Add((apc, first, firstSources));
        var selected = new HashSet<EntityUid>(firstSources);
        if (selected.Count >= MalfAiRuleComponent.SectorIsolationApcs || GetStockArea(apc) is not { } area)
            return domains;

        // The extra sectors still require a matching map beacon and the existing radius.
        // Unlike the original code, each selected district is a deduplicated LV circuit.
        var origin = Transform(apc);
        var neighbors = new List<(EntityUid Apc, float Distance)>();
        foreach (var linked in rule.Links.Keys)
        {
            if (selected.Contains(linked) || !IsLiveLink(rule, linked))
                continue;
            var other = Transform(linked);
            var distance = (origin.LocalPosition - other.LocalPosition).LengthSquared();
            if (other.GridUid == origin.GridUid && distance <= MajorDomainSourceRadius * MajorDomainSourceRadius &&
                GetStockArea(linked)?.Id == area.Id)
                neighbors.Add((linked, distance));
        }
        neighbors.Sort((a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Apc.CompareTo(b.Apc));
        foreach (var neighbor in neighbors)
        {
            if (selected.Contains(neighbor.Apc) || !TryMajorDomain(rule, neighbor.Apc, out var net, out var sources) ||
                selected.Count + sources.Length > MalfAiRuleComponent.SectorIsolationApcs)
                continue;

            // Every source on an expanded circuit must stay inside the initiating APC's footprint and named area.
            if (sources.Any(source => selected.Contains(source) ||
                    Vector2.DistanceSquared(origin.LocalPosition, Transform(source).LocalPosition) >
                    MajorDomainSourceRadius * MajorDomainSourceRadius ||
                    GetStockArea(source)?.Id != area.Id))
                continue;

            domains.Add((neighbor.Apc, net, sources));
            selected.UnionWith(sources);
            if (selected.Count >= MalfAiRuleComponent.SectorIsolationApcs)
                break;
        }
        return domains;
    }

    internal void TryMajorSabotage(MalfAiRuleComponent rule, EntityUid brain, MalfAiModule module, NetEntity targetNet,
        EntityUid? deviceSource = null)
    {
        if (!TryActive(brain, out var current, out var role) || current != rule || role.Completed ||
            role.Specialization == MalfAiSpecialization.None)
            return;
        if (!TryGetEntity(targetNet, out var resolved) || resolved is not { } target || IsRemoving(target))
        {
            Reject();
            return;
        }

        int cost;
        var count = 0;
        var now = Timing.CurTime;
        switch (module)
        {
            case MalfAiModule.DeviceIsolation:
                cost = MalfAiRuleComponent.DeviceIsolationCost;
                if (role.Cpu < cost || now < rule.MajorIsolationReady ||
                    deviceSource is not { } apc || !TryMajorDomain(rule, apc, out var deviceNet, out var deviceApcs) ||
                    !TryComp<ApcPowerReceiverComponent>(target, out var receiver) ||
                    !MajorReceiverOnDomain(target, apc, receiver, deviceNet) || !receiver.Powered ||
                    !_power.IsPoweredCalculate(receiver) || MajorMachinePriority(target) < 0)
                {
                    Reject();
                    return;
                }
                AcquireMajorIsolation(target, receiver, rule);
                rule.MajorIsolations[target] = (apc, receiver, now + TimeSpan.FromSeconds(MalfAiRuleComponent.DeviceIsolationSeconds), deviceNet, deviceApcs);
                rule.MajorIsolationReady = now + TimeSpan.FromSeconds(MalfAiRuleComponent.DeviceIsolationCooldown);
                count++;
                break;

            case MalfAiModule.SectorIsolation:
                cost = MalfAiRuleComponent.SectorIsolationCost;
                if (role.Cpu < cost || now < rule.MajorIsolationReady || !IsLiveLink(rule, target) ||
                    ActiveLinks(rule) < MalfAiRuleComponent.SectorIsolationLinks)
                {
                    Reject();
                    return;
                }

                var end = now + TimeSpan.FromSeconds(MalfAiRuleComponent.SectorIsolationSeconds);
                foreach (var sector in MajorSectors(rule, target))
                {
                    foreach (var device in MajorCandidates(sector.Source, sector.Net))
                    {
                        if (rule.MajorIsolations.ContainsKey(device.Uid))
                            continue;
                        AcquireMajorIsolation(device.Uid, device.Receiver, rule);
                        rule.MajorIsolations[device.Uid] = (sector.Source, device.Receiver, end, sector.Net, sector.SourceApcs);
                        if (++count == MalfAiRuleComponent.SectorIsolationDevices)
                            break;
                    }
                    if (count == MalfAiRuleComponent.SectorIsolationDevices)
                        break;
                }
                if (count == 0)
                {
                    Reject();
                    return;
                }
                rule.MajorIsolationReady = now + TimeSpan.FromSeconds(MalfAiRuleComponent.SectorIsolationCooldown);
                break;

            case MalfAiModule.SectorSilence:
                cost = MalfAiRuleComponent.SectorSilenceCost;
                if (role.Cpu < cost || now < rule.MajorSilenceReady || !TryMajorDomain(rule, target, out var silenceNet, out var silenceSources) ||
                    HasComp<MalfAiSectorSilenceComponent>(target) || rule.MajorSilencer != null)
                {
                    Reject();
                    return;
                }
                var field = AddComp<MalfAiSectorSilenceComponent>(target);
                field.Rule = rule;
                field.Network = silenceNet;
                field.SourceApcs = silenceSources;
                foreach (var cameraReceiver in MajorDomainReceivers(target, silenceNet))
                {
                    if (TryComp<SurveillanceCameraComponent>(cameraReceiver.Owner, out var camera) && !camera.Mobile)
                        field.Cameras.TryAdd(cameraReceiver.Owner, cameraReceiver);
                }
                field.Until = now + TimeSpan.FromSeconds(MalfAiRuleComponent.SectorSilenceSeconds);
                rule.MajorSilencer = target;
                rule.MajorSilenceReady = now + TimeSpan.FromSeconds(MalfAiRuleComponent.SectorSilenceCooldown);
                _activeSectorSilencers.Add(target);
                DropMajorCameraFeeds(target, field);
                break;

            default:
                return;
        }
        SpendCpu(rule, role, cost);
        rule.Window?.MarkDirty();
        _sparks.DoSparks(target);
        _popup.PopupCursor(module == MalfAiModule.SectorSilence
            ? Loc.GetString("malf-ai-major-silenced", ("cost", cost))
            : Loc.GetString("malf-ai-major-isolated", ("count", count), ("cost", cost)), brain);
        return;

        void Reject() => _popup.PopupCursor(Loc.GetString("malf-ai-ability-failed"), brain);
    }

    private void AcquireMajorIsolation(EntityUid uid, ApcPowerReceiverComponent receiver, object lease)
    {
        receiver.AddCircuitInhibitor(lease);
        EnsureComp<MalfAiMachineIsolationComponent>(uid).Owners.Add(lease);
        if (TryComp<UserInterfaceComponent>(uid, out var ui))
            _majorUi.CloseUis((uid, ui));
    }

    private void ReleaseMajorIsolation(EntityUid uid, ApcPowerReceiverComponent receiver, object lease)
    {
        receiver.RemoveCircuitInhibitor(lease);
        if (!TerminatingOrDeleted(uid) && TryComp<MalfAiMachineIsolationComponent>(uid, out var marker) &&
            marker.Owners.Remove(lease) && marker.Owners.Count == 0)
            RemComp<MalfAiMachineIsolationComponent>(uid);
    }

    private void OnMajorMachineOpen(Entity<MalfAiMachineIsolationComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (ent.Comp.Owners.Count == 0 || args.Cancelled)
            return;
        args.Cancel();
        if (!args.Silent)
            _popup.PopupEntity(Loc.GetString("malf-ai-major-device-offline"), ent.Owner, args.User);
    }

    private void OnMajorMachineOrder(Entity<MalfAiMachineIsolationComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (ent.Comp.Owners.Count != 0 && !args.Cancelled)
            args.Cancel();
    }

    private void OnMajorMachineExamine(Entity<MalfAiMachineIsolationComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Owners.Count == 0 || !args.IsInDetailsRange)
            return;

        var hasFinale = false;
        var hasOther = false;
        var minFinaleSources = int.MaxValue;
        foreach (var owner in ent.Comp.Owners)
        {
            if (owner is MalfAiBlackoutComponent blackout)
            {
                if (blackout.Deleted)
                    continue;

                hasFinale = true;
                minFinaleSources = Math.Min(minFinaleSources, blackout.SourceApcs.Length);
            }
            else
            {
                hasOther = true;
            }
        }

        if (hasFinale)
        {
            args.PushText(Loc.GetString("malf-ai-major-device-examine-finale",
                ("sources", Math.Max(1, minFinaleSources))));
            return;
        }

        if (hasOther)
            args.PushText(Loc.GetString("malf-ai-major-device-examine"));
    }

    private void OnMajorSilencerExamine(Entity<MalfAiSectorSilenceComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushText(Loc.GetString("malf-ai-major-link-examine"));
    }

    private bool MajorFieldActive(EntityUid apc, MalfAiSectorSilenceComponent effect) =>
        !effect.Deleted && !IsRemoving(apc) && effect.Until > Timing.CurTime &&
        TryResolveMajorDomain(effect.Rule, apc, out _, effect.SourceApcs, effect.Network);

    private bool MajorRadioJammed(EntityUid uid)
    {
        if (_activeSectorSilencers.Count == 0 || !TryComp(uid, out TransformComponent? radio))
            return false;
        foreach (var apc in _activeSectorSilencers)
        {
            // AiHeld installs its intrinsic transceiver on the current brain, not on the camera eye, core
            // or borg chassis. Only this field's owning AI endpoint is exempt, not the whole Binary channel.
            if (!TryComp<MalfAiSectorSilenceComponent>(apc, out var field) || field.Rule.Brain == uid)
                continue;
            var origin = Transform(apc);
            // Radios floating directly on the station's map within the field are still in range.
            // Do not leak the sabotage onto independently traversing grids or different maps.
            if (origin.GridUid != null && (radio.GridUid == null || radio.GridUid == origin.GridUid) &&
                radio.MapID == origin.MapID &&
                _borgTransform.InRange(radio.Coordinates, origin.Coordinates, MalfAiRuleComponent.SectorSilenceRadius) &&
                MajorFieldActive(apc, field))
                return true;
        }
        return false;
    }

    private void OnMajorRadioSend(ref RadioSendAttemptEvent args)
    {
        if (!args.Cancelled && MajorRadioJammed(args.RadioSource))
            args.Cancelled = true;
    }

    private void OnMajorRadioReceive(ref RadioReceiveAttemptEvent args)
    {
        if (!args.Cancelled && MajorRadioJammed(args.RadioReceiver))
            args.Cancelled = true;
    }

    private bool MajorCameraJammed(Entity<SurveillanceCameraComponent> ent)
    {
        if (ent.Comp.Mobile || _activeSectorSilencers.Count == 0)
            return false;

        foreach (var apc in _activeSectorSilencers)
        {
            if (TryComp<MalfAiSectorSilenceComponent>(apc, out var field) &&
                field.Cameras.TryGetValue(ent.Owner, out var receiver) && MajorFieldActive(apc, field) &&
                MajorReceiverOnDomain(ent.Owner, apc, receiver, field.Network))
                return true;
        }
        return false;
    }

    private void DropMajorCameraFeeds(EntityUid apc, MalfAiSectorSilenceComponent field)
    {
        foreach (var (uid, receiver) in field.Cameras)
        {
            if (!TryComp<SurveillanceCameraComponent>(uid, out var camera) ||
                !MajorReceiverOnDomain(uid, apc, receiver, field.Network))
                continue;
            // Do not turn off cameras, cut their wires, alter station-AI visibility or remove unrelated eye subscribers.
            foreach (var monitor in camera.ActiveMonitors.ToArray())
            {
                if (!TryComp<SurveillanceCameraMonitorComponent>(monitor, out var console) || console.ActiveCamera != uid)
                    continue;
                _majorCameras.RemoveActiveViewers(uid, console.Viewers, monitor, camera);
                RaiseLocalEvent(monitor, new SurveillanceCameraDeactivateEvent(uid));
            }
        }
    }

    private void OnMajorSilencerShutdown(Entity<MalfAiSectorSilenceComponent> ent, ref ComponentShutdown args)
    {
        _activeSectorSilencers.Remove(ent.Owner);
        if (ent.Comp.Rule?.MajorSilencer == ent.Owner)
            ent.Comp.Rule.MajorSilencer = null;
    }

    private void TickMajorSabotage(MalfAiRuleComponent rule)
    {
        foreach (var (uid, effect) in rule.MajorIsolations)
        {
            if (Timing.CurTime < effect.Until &&
                MajorReceiverInSector(rule, uid, effect.Apc, effect.Receiver, effect.SourceApcs, effect.Net))
                continue;
            rule.MajorIsolations.Remove(uid);
            ReleaseMajorIsolation(uid, effect.Receiver, rule);
            rule.Window?.MarkDirty();
        }
        if (rule.MajorSilencer is { } apc && TryComp<MalfAiSectorSilenceComponent>(apc, out var field))
        {
            if (!MajorFieldActive(apc, field))
                RemComp<MalfAiSectorSilenceComponent>(apc);
            else
            {
                foreach (var (camera, receiver) in field.Cameras)
                {
                    if (!MajorReceiverOnDomain(camera, apc, receiver, field.Network))
                        field.Cameras.Remove(camera);
                }
            }
        }
    }

    private void ClearMajorSabotage(MalfAiRuleComponent rule, EntityUid? apc = null)
    {
        foreach (var (uid, effect) in rule.MajorIsolations)
        {
            if (apc is { } source && !effect.SourceApcs.Contains(source))
                continue;
            rule.MajorIsolations.Remove(uid);
            ReleaseMajorIsolation(uid, effect.Receiver, rule);
        }
        if (rule.MajorSilencer is { } field && !TerminatingOrDeleted(field) &&
            TryComp<MalfAiSectorSilenceComponent>(field, out var silence) &&
            (apc is not { } sourceApc || silence.SourceApcs.Contains(sourceApc)))
            RemComp<MalfAiSectorSilenceComponent>(field);
    }

}
