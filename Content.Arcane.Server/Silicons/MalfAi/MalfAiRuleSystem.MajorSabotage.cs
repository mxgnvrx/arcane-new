using System.Linq;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Cargo.Components;
using Content.Server.Chemistry.Components;
using Content.Server.Cloning.Components;
using Content.Server.Medical.Components;
using Content.Server.Medical.CrewMonitoring;
using Content.Server.Power.Components;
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

    private bool MajorReceiverInSector(EntityUid uid, EntityUid apc, ApcPowerReceiverComponent receiver)
    {
        if (IsRemoving(uid) || Paused(uid) || receiver.Deleted || receiver.Provider?.Owner != apc)
            return false;
        var source = Transform(apc);
        var target = Transform(uid);
        return target.Anchored && source.GridUid != null && target.ParentUid == source.GridUid;
    }

    private List<(EntityUid Uid, ApcPowerReceiverComponent Receiver, int Priority)> MajorCandidates(EntityUid apc,
        bool overlap = false)
    {
        var devices = new List<(EntityUid Uid, ApcPowerReceiverComponent Receiver, int Priority)>();
        if (!TryComp<ApcPowerProviderComponent>(apc, out var provider))
            return devices;
        foreach (var receiver in provider.LinkedReceivers)
        {
            var uid = receiver.Owner;
            if (MajorReceiverInSector(uid, apc, receiver) && MajorMachinePriority(uid) is var priority && priority >= 0 &&
                (receiver.Powered && _power.IsPoweredCalculate(receiver) || overlap && HasComp<MalfAiMachineIsolationComponent>(uid)))
                devices.Add((uid, receiver, priority));
        }
        devices.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : a.Uid.CompareTo(b.Uid));
        return devices;
    }

    internal List<(NetEntity Id, string Name)> MajorDeviceTargets(MalfAiRuleComponent rule, EntityUid apc)
    {
        var result = new List<(NetEntity, string)>();
        if (!IsLiveLink(rule, apc))
            return result;
        foreach (var device in MajorCandidates(apc))
        {
            result.Add((GetNetEntity(device.Uid), MetaData(device.Uid).EntityName));
            if (result.Count == MalfAiRuleComponent.SectorIsolationDevices)
                break;
        }
        return result;
    }

    private List<EntityUid> MajorSectors(MalfAiRuleComponent rule, EntityUid apc)
    {
        var sectors = new List<EntityUid> { apc };
        if (GetStockArea(apc) is not { } area)
            return sectors;

        // A mapped navigation beacon localizes the strike. A crew-renamed sign or a duplicate beacon across
        // the station must not bridge to another department. An unlabelled APC can still strike its own circuit.
        var origin = Transform(apc);
        var neighbors = new List<(EntityUid Apc, float Distance)>();
        foreach (var linked in rule.Links.Keys)
        {
            if (linked == apc || !IsLiveLink(rule, linked))
                continue;
            var other = Transform(linked);
            var distance = (origin.LocalPosition - other.LocalPosition).LengthSquared();
            if (other.GridUid == origin.GridUid && distance <= 24f * 24f && GetStockArea(linked)?.Id == area.Id)
                neighbors.Add((linked, distance));
        }
        neighbors.Sort((a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Apc.CompareTo(b.Apc));
        foreach (var neighbor in neighbors)
        {
            sectors.Add(neighbor.Apc);
            if (sectors.Count == MalfAiRuleComponent.SectorIsolationApcs)
                break;
        }
        return sectors;
    }

    internal void TryMajorSabotage(MalfAiRuleComponent rule, EntityUid brain, MalfAiModule module, NetEntity targetNet)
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
                    !TryComp<ApcPowerReceiverComponent>(target, out var receiver) || receiver.Provider?.Owner is not { } apc ||
                    !IsLiveLink(rule, apc) || !MajorReceiverInSector(target, apc, receiver) || !receiver.Powered ||
                    !_power.IsPoweredCalculate(receiver) || MajorMachinePriority(target) < 0)
                {
                    Reject();
                    return;
                }
                AcquireMajorIsolation(target, receiver, rule);
                rule.MajorIsolations[target] = (apc, receiver, now + TimeSpan.FromSeconds(MalfAiRuleComponent.DeviceIsolationSeconds));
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
                    foreach (var device in MajorCandidates(sector))
                    {
                        AcquireMajorIsolation(device.Uid, device.Receiver, rule);
                        rule.MajorIsolations[device.Uid] = (sector, device.Receiver, end);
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
                if (role.Cpu < cost || now < rule.MajorSilenceReady || !IsLiveLink(rule, target) ||
                    HasComp<MalfAiSectorSilenceComponent>(target) || rule.MajorSilencer != null)
                {
                    Reject();
                    return;
                }
                var field = AddComp<MalfAiSectorSilenceComponent>(target);
                field.Rule = rule;
                field.Until = now + TimeSpan.FromSeconds(MalfAiRuleComponent.SectorSilenceSeconds);
                rule.MajorSilencer = target;
                rule.MajorSilenceReady = now + TimeSpan.FromSeconds(MalfAiRuleComponent.SectorSilenceCooldown);
                _activeSectorSilencers.Add(target);
                DropMajorCameraFeeds(target);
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
        if (ent.Comp.Owners.Count != 0 && args.IsInDetailsRange)
            args.PushText(Loc.GetString("malf-ai-major-device-examine"));
    }

    private void OnMajorSilencerExamine(Entity<MalfAiSectorSilenceComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushText(Loc.GetString("malf-ai-major-link-examine"));
    }

    private bool MajorFieldActive(EntityUid apc, MalfAiSectorSilenceComponent effect) =>
        !effect.Deleted && !IsRemoving(apc) && effect.Until > Timing.CurTime && IsLiveLink(effect.Rule, apc);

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

    private bool MajorCameraJammed(Entity<SurveillanceCameraComponent> ent) =>
        !ent.Comp.Mobile && _activeSectorSilencers.Count != 0 && Transform(ent).Anchored &&
        TryComp<ApcPowerReceiverComponent>(ent.Owner, out var receiver) && receiver.Provider is { } provider &&
        _activeSectorSilencers.Contains(provider.Owner) && Transform(ent).GridUid == Transform(provider.Owner).GridUid &&
        TryComp<MalfAiSectorSilenceComponent>(provider.Owner, out var field) && MajorFieldActive(provider.Owner, field);

    private void DropMajorCameraFeeds(EntityUid apc)
    {
        if (!TryComp<ApcPowerProviderComponent>(apc, out var provider))
            return;
        foreach (var receiver in provider.LinkedReceivers)
        {
            var uid = receiver.Owner;
            if (!TryComp<SurveillanceCameraComponent>(uid, out var camera) || !MajorCameraJammed((uid, camera)))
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
            if (Timing.CurTime < effect.Until && IsLiveLink(rule, effect.Apc) &&
                MajorReceiverInSector(uid, effect.Apc, effect.Receiver))
                continue;
            rule.MajorIsolations.Remove(uid);
            ReleaseMajorIsolation(uid, effect.Receiver, rule);
            rule.Window?.MarkDirty();
        }
        if (rule.MajorSilencer is { } apc && TryComp<MalfAiSectorSilenceComponent>(apc, out var field) &&
            !MajorFieldActive(apc, field))
            RemComp<MalfAiSectorSilenceComponent>(apc);
    }

    private void ClearMajorSabotage(MalfAiRuleComponent rule, EntityUid? apc = null)
    {
        foreach (var (uid, effect) in rule.MajorIsolations)
        {
            if (apc != null && effect.Apc != apc)
                continue;
            rule.MajorIsolations.Remove(uid);
            ReleaseMajorIsolation(uid, effect.Receiver, rule);
        }
        if (rule.MajorSilencer is { } field && (apc == null || field == apc) && !TerminatingOrDeleted(field))
            RemComp<MalfAiSectorSilenceComponent>(field);
    }

    // The takeover aftermath belongs to the station, not the current AI installation. Independent lease:
    // an APC repair, ordinary power switch or a second expiring cause must never restore somebody else's power.
    private void StartFinaleCircuitIsolation(EntityUid apc, MalfAiBlackoutComponent effect)
    {
        foreach (var device in MajorCandidates(apc, overlap: true))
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
            if (MajorReceiverInSector(uid, apc, receiver))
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
}
