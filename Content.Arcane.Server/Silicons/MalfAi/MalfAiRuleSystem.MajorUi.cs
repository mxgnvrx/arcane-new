using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private int MajorUiCountdown(MalfAiRuleComponent rule, MalfAiRoleComponent role) =>
        SecondsLeft(rule.MajorIsolationReady) + SecondsLeft(rule.MajorSilenceReady) +
        SecondsLeft(role.BastionReady) + (rule.Bastion is { } shield ? SecondsLeft(shield.Until) : 0) +
        MajorBorgHackCooldown(rule) + MajorBorgHackSeconds(rule) +
        (_config.GetCVar(ArcaneCVars.MalfAiOccupationEnabled) ? OccupationCooldownSeconds(rule) + OccupationSeconds(rule) : 0);

    internal void FillMajorState(MalfAiRuleComponent rule, MalfAiRoleComponent role, MalfAiState state, MalfAiEui window)
    {
        if (role.Specialization == MalfAiSpecialization.None)
            return;
        if (role.Completed)
        {
            if (IsActiveReinforcement(rule))
            {
                state.Operations =
                [
                    new(MalfAiModule.Bastion, rule.BastionCost, rule.BastionUnlock, (int) rule.BastionDuration.TotalSeconds,
                        (int) rule.BastionCooldown.TotalSeconds, SecondsLeft(role.BastionReady)),
                ];
                state.BastionRemaining = rule.Bastion is { } activeShield ? SecondsLeft(activeShield.Until) : 0;
                state.BorgHackStage = MajorBorgHackStage(rule);
                state.BorgHackSeconds = MajorBorgHackSeconds(rule);
            }
            return;
        }

        var isolation = SecondsLeft(rule.MajorIsolationReady);
        state.Operations =
        [
            new(MalfAiModule.DeviceIsolation, MalfAiRuleComponent.DeviceIsolationCost, 1, MalfAiRuleComponent.DeviceIsolationSeconds, MalfAiRuleComponent.DeviceIsolationCooldown, isolation),
            new(MalfAiModule.SectorIsolation, MalfAiRuleComponent.SectorIsolationCost, MalfAiRuleComponent.SectorIsolationLinks, MalfAiRuleComponent.SectorIsolationSeconds, MalfAiRuleComponent.SectorIsolationCooldown, isolation),
            new(MalfAiModule.SectorSilence, MalfAiRuleComponent.SectorSilenceCost, 1, MalfAiRuleComponent.SectorSilenceSeconds, MalfAiRuleComponent.SectorSilenceCooldown, SecondsLeft(rule.MajorSilenceReady)),
            new(MalfAiModule.Bastion, rule.BastionCost, rule.BastionUnlock, (int) rule.BastionDuration.TotalSeconds, (int) rule.BastionCooldown.TotalSeconds, SecondsLeft(role.BastionReady)),
            new(MalfAiModule.BorgHack, MajorBorgHackCost, MajorBorgHackLinks, MajorBorgHackDuration, MajorBorgHackCooldownSeconds, MajorBorgHackCooldown(rule)),
        ];
        state.BastionRemaining = rule.Bastion is { } shield ? SecondsLeft(shield.Until) : 0;
        state.BorgHackStage = MajorBorgHackStage(rule);
        state.BorgHackSeconds = MajorBorgHackSeconds(rule);
        FillOccupationState(rule, role, state, window);

        if (window.DeviceSector is not { } sector || !TryGetEntity(sector, out var uid) ||
            uid is not { } apc || !IsLiveLink(rule, apc) ||
            window.DeviceNetwork is { } network && !TryResolveMajorDomain(rule, apc, out _, window.DeviceSources, network))
        {
            window.ResetDevicePreview();
            return;
        }
        state.DeviceSector = sector;
        state.DevicePreviewId = window.DevicePreviewId;
        state.Devices = new(window.Devices);
        state.DeviceSources = window.DeviceSources.Select(uid => GetNetEntity(uid)).ToArray();
    }

    private void FillOccupationState(MalfAiRuleComponent rule, MalfAiRoleComponent role, MalfAiState state, MalfAiEui window)
    {
        if (!_config.GetCVar(ArcaneCVars.MalfAiOccupationEnabled))
            return;

        state.Operations.Add(new(MalfAiModule.Occupation, MalfAiRuleComponent.OccupationCost,
            MalfAiRuleComponent.OccupationLinks, MalfAiRuleComponent.OccupationDuration,
            MalfAiRuleComponent.OccupationCooldown, OccupationCooldownSeconds(rule)));
        state.OccupationStage = OccupationStage(rule);
        state.OccupationSeconds = OccupationSeconds(rule);
        state.OccupationWarmup = MalfAiRuleComponent.OccupationWarmup;
        state.OccupationAnchor = OccupationApc(rule) is { } anchor ? GetNetEntity(anchor) : null;
        state.OccupationCanStart = CanStartOccupation(rule, role);
        if (window.OccupationPreviewApc is { } sector && TryGetEntity(sector, out var uid) &&
            uid is { } apc && IsLiveLink(rule, apc) &&
            (window.OccupationNetwork is not { } network ||
             TryResolveMajorDomain(rule, apc, out _, window.OccupationSources, network)))
        {
            state.OccupationPreviewApc = sector;
            state.OccupationPreviewId = window.OccupationPreviewId;
            state.OccupationSources = window.OccupationSources.Select(uid => GetNetEntity(uid)).ToArray();
            state.OccupationDevices = new(window.OccupationDevices);
        }
        else
        {
            window.ResetOccupationPreview();
        }
    }

    // Only check the selected APC on explicit request. Spatial and production checks
    // are not run while serializing the controller state or ticking every linked APC.
    internal void PreviewOccupation(MalfAiRuleComponent rule, MalfAiRoleComponent role, MalfAiEui window, NetEntity sector)
    {
        if (!_config.GetCVar(ArcaneCVars.MalfAiOccupationEnabled) || Timing.CurTime < window.NextOccupationScan)
            return;
        window.NextOccupationScan = Timing.CurTime + TimeSpan.FromSeconds(0.5);
        window.ResetOccupationPreview();
        if (TryGetEntity(sector, out var uid) && uid is { } apc && IsLiveLink(rule, apc))
        {
            window.OccupationPreviewApc = sector;
            if (TryGetOccupationPreview(rule, role, apc, out var machines, out var sources) &&
                TryMajorDomain(rule, apc, out var net, out var currentSources) &&
                sources.SequenceEqual(currentSources))
            {
                window.OccupationPreviewId = Guid.NewGuid();
                window.OccupationMachineIds = machines;
                window.OccupationSources = sources;
                window.OccupationNetwork = net;
                foreach (var machine in machines)
                    window.OccupationDevices.Add(new(GetNetEntity(machine), MetaData(machine).EntityName));
            }
        }
        window.MarkDirty();
    }

    // Only scan the selected APC when explicitly requested, never enumerate all station machinery each tick.
    internal void ScanMajorDevices(MalfAiRuleComponent rule, MalfAiEui window, NetEntity sector)
    {
        if (Timing.CurTime < window.NextDeviceScan)
            return;
        window.NextDeviceScan = Timing.CurTime + TimeSpan.FromSeconds(0.5);
        window.ResetDevicePreview();
        if (rule.Outcome == MalfAiOutcome.Pending && TryGetEntity(sector, out var uid) &&
            uid is { } apc && IsLiveLink(rule, apc))
        {
            window.DeviceSector = sector;
            if (!TryMajorDomain(rule, apc, out var net, out var sources))
            {
                window.MarkDirty();
                return;
            }
            window.DevicePreviewId = Guid.NewGuid();
            window.DeviceNetwork = net;
            window.DeviceSources = sources;
            foreach (var (id, name) in MajorDeviceTargets(rule, apc))
            {
                window.Devices.Add(new(id, name));
                if (window.Devices.Count >= 48)
                    break;
            }
        }
        window.MarkDirty();
    }

    // A receiver is in the preview only while its exact LV network and owned source set still match.
    internal bool MatchesMajorDevicePreview(MalfAiRuleComponent rule, MalfAiEui window, MalfAiAbilityMessage request,
        out EntityUid source)
    {
        source = default;
        // A rescan can change the circuit even when the APC and receiver are identical.
        if (request.DevicePreviewId == Guid.Empty || request.DevicePreviewId != window.DevicePreviewId ||
            request.Source == null || request.Source != window.DeviceSector || !window.Devices.Exists(x => x.Id == request.Apc))
            return false;

        if (window.DeviceSector is { } sector && TryGetEntity(sector, out var owner) && owner is { } apc &&
            window.DeviceNetwork is { } network &&
            TryGetEntity(request.Apc, out var uid) && uid is { } receiver &&
            TryComp<ApcPowerReceiverComponent>(receiver, out var power) &&
            MajorReceiverInSector(rule, receiver, apc, power, window.DeviceSources, network) &&
            power.Powered && _power.IsPoweredCalculate(power) && MajorMachinePriority(receiver) >= 0)
        {
            source = apc;
            return true;
        }

        window.ResetDevicePreview();
        window.MarkDirty();
        return false;
    }

    internal bool MatchesOccupationPreview(MalfAiRuleComponent rule, MalfAiRoleComponent role, MalfAiEui window, NetEntity source) =>
        window.OccupationPreviewId != Guid.Empty && window.OccupationPreviewApc == source &&
        window.OccupationNetwork is { } previous &&
        TryGetEntity(source, out var uid) && uid is { } apc &&
        TryMajorDomain(rule, apc, out var current, out var sourceApcs) &&
        ReferenceEquals(previous, current) && sourceApcs.SequenceEqual(window.OccupationSources) &&
        TryGetOccupationPreview(rule, role, apc, out var machines, out var sources) &&
        sources.SequenceEqual(window.OccupationSources) && machines.SequenceEqual(window.OccupationMachineIds);

    internal void RejectMajorPreview(EntityUid brain) =>
        _popup.PopupCursor(Loc.GetString("malf-ai-major-preview-stale"), brain);
}
