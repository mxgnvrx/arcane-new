using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private int MajorUiCountdown(MalfAiRuleComponent rule, MalfAiRoleComponent role) =>
        SecondsLeft(rule.MajorIsolationReady) + SecondsLeft(rule.MajorSilenceReady) +
        SecondsLeft(role.BastionReady) + (rule.Bastion is { } shield ? SecondsLeft(shield.Until) : 0) +
        MajorBorgHackCooldown(rule) + MajorBorgHackSeconds(rule);

    internal void FillMajorState(MalfAiRuleComponent rule, MalfAiRoleComponent role, MalfAiState state, MalfAiEui window)
    {
        if (role.Specialization == MalfAiSpecialization.None || role.Completed)
            return;

        state.LiveLinks = ActiveLinks(rule);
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

        if (window.DeviceSector is not { } sector || !TryGetEntity(sector, out var uid) ||
            uid is not { } apc || !IsLiveLink(rule, apc))
        {
            window.DeviceSector = null;
            window.Devices.Clear();
            return;
        }
        state.DeviceSector = sector;
        state.Devices = new(window.Devices);
    }

    // Only scan the selected APC when explicitly requested, never enumerate all station machinery each tick.
    internal void ScanMajorDevices(MalfAiRuleComponent rule, MalfAiEui window, NetEntity sector)
    {
        if (Timing.CurTime < window.NextDeviceScan)
            return;
        window.NextDeviceScan = Timing.CurTime + TimeSpan.FromSeconds(0.5);
        window.DeviceSector = null;
        window.Devices.Clear();
        if (rule.Outcome == MalfAiOutcome.Pending && TryGetEntity(sector, out var uid) &&
            uid is { } apc && IsLiveLink(rule, apc))
        {
            window.DeviceSector = sector;
            foreach (var (id, name) in MajorDeviceTargets(rule, apc))
            {
                window.Devices.Add(new(id, name));
                if (window.Devices.Count >= 48)
                    break;
            }
        }
        window.MarkDirty();
    }

    // A receiver moved to a different linked APC after the scan is not the selected sector's target.
    internal bool MatchesMajorDevicePreview(MalfAiRuleComponent rule, MalfAiEui window, NetEntity device) =>
        window.DeviceSector is { } sector && TryGetEntity(sector, out var owner) && owner is { } apc &&
        IsLiveLink(rule, apc) && window.Devices.Exists(x => x.Id == device) &&
        TryGetEntity(device, out var uid) && uid is { } receiver &&
        TryComp<ApcPowerReceiverComponent>(receiver, out var power) && power.Provider?.Owner == apc;

    internal void RejectMajorPreview(EntityUid brain) =>
        _popup.PopupCursor(Loc.GetString("malf-ai-ability-failed"), brain);
}
