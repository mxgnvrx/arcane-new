using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.EUI;
using Content.Server.Power.NodeGroups;
using Content.Shared.Eui;
using Content.Shared.Silicons.StationAi;
using Robust.Shared.Player;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed class MalfAiEui(MalfAiRuleSystem system, MalfAiRuleComponent rule, EntityUid brain) : BaseEui
{
    // Used only to avoid resending an unchanged preview. Commands always revalidate on the server.
    internal Dictionary<EntityUid, (string Id, string Name)>? LastSources;
    internal TimeSpan? NextBeaconCheck;
    internal TimeSpan NextDeviceScan;
    internal TimeSpan NextOccupationScan;
    internal NetEntity? OccupationPreviewApc;
    internal Guid OccupationPreviewId;
    internal ApcNet? OccupationNetwork;
    internal EntityUid[] OccupationSources = [];
    internal EntityUid[] OccupationMachineIds = [];
    internal List<MalfAiDeviceOption> OccupationDevices = new();
    internal NetEntity? DeviceSector;
    internal Guid DevicePreviewId;
    internal ApcNet? DeviceNetwork;
    internal EntityUid[] DeviceSources = [];
    internal List<MalfAiDeviceOption> Devices = new();

    internal void ResetOccupationPreview()
    {
        OccupationPreviewApc = null;
        OccupationPreviewId = default;
        OccupationNetwork = null;
        OccupationSources = [];
        OccupationMachineIds = [];
        OccupationDevices.Clear();
    }

    internal void ResetDevicePreview()
    {
        DeviceSector = null;
        DevicePreviewId = default;
        DeviceNetwork = null;
        DeviceSources = [];
        Devices.Clear();
    }

    internal bool PendingStateUpdate { get; private set; }

    internal void MarkDirty()
    {
        PendingStateUpdate = true;
        StateDirty();
    }

    public override void Opened() => MarkDirty();

    public override void Closed()
    {
        PendingStateUpdate = false;
        if (rule.Window == this)
            rule.Window = null;
    }

    private bool Authorized([NotNullWhen(true)] out MalfAiRoleComponent? role)
    {
        role = null;
        return !IsShutDown && rule.Window == this && Player.AttachedEntity == brain &&
               system.CanUseShop(rule, brain, Player, out role);
    }

    public override EuiStateBase GetNewState()
    {
        PendingStateUpdate = false;
        if (!Authorized(out var role))
            return new MalfAiState();

        var state = new MalfAiState
        {
            Cpu = role.Cpu,
            Capacity = rule.CpuCapacity,
            Links = rule.Links.Count,
            LiveLinks = system.ActiveLinks(rule),
            Required = rule.Required,
            HoldRemaining = role.Completed ? 0 : (int) MathF.Ceiling(rule.FinaleDuration - rule.Held),
            CaptureRemaining = (int) MathF.Ceiling(rule.Remaining),
            Route = rule.Route,
            FragmentDuration = (int) MathF.Ceiling(rule.FragmentDuration),
            TransmissionDuration = (int) MathF.Ceiling(rule.TransmissionDuration),
            Specialization = role.Specialization,
            Protocol = role.Protocol,
            CanBuyProtocol = system.CanBuyProtocol(rule, role),
            ProtocolCost = rule.ProtocolCost,
            ProtocolUnlock = rule.ProtocolUnlock,
            AcceleratorUnlock = rule.AcceleratorUnlock,
            LockdownUnlock = rule.LockdownUnlock,
            Monitor = role.Monitor,
            PatchDetected = role.Monitor && rule.PatchReady && !role.Completed,
            SnapshotCost = MalfAiRuleSystem.SnapshotCost,
            SnapshotStored = rule.SnapshotServer != null,
            SnapshotSpent = rule.SnapshotRecorded && rule.SnapshotServer == null,
            Accelerator = role.Accelerator,
            MonitorCost = rule.MonitorCost,
            AcceleratorCost = rule.AcceleratorCost,
            IncomeInterval = MalfAiRuleSystem.EffectiveIncomeInterval(rule, role),
            IncomeLimit = rule.IncomeLimit,
            CaptureDuration = MalfAiRuleSystem.EffectiveCaptureDuration(rule, role),
            AcceleratedDuration = MalfAiRuleSystem.EffectiveAcceleratedDuration(rule, role),
        };
        system.FillNetworkState(rule, role, state);
        system.FillSignalState(rule, state);
        system.FillMajorState(rule, role, state, this);
        return state;
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        if (rule.Window != this || IsShutDown)
            return;

        if (msg is not (MalfAiSpecializeMessage or MalfAiPurchaseMessage or MalfAiStartMessage or
            MalfAiCollectMessage or MalfAiTransmitMessage or
            MalfAiOccupationPreviewMessage or MalfAiDeviceListMessage or MalfAiAbilityMessage or MalfAiSelectMessage or MalfAiBorgInviteMessage or MalfAiBorgCancelMessage))
        {
            base.HandleMessage(msg);
            return;
        }

        if (!Authorized(out var role))
        {
            Close();
            return;
        }

        if (msg is MalfAiSpecializeMessage specialize)
        {
            system.TrySpecialize(rule, role, specialize.Specialization);
            return;
        }

        if (role.Specialization == MalfAiSpecialization.None)
            return;

        switch (msg)
        {
            case MalfAiBorgInviteMessage invite:
                system.InviteBorg(rule, brain, Player, invite.Apc);
                return;
            case MalfAiBorgCancelMessage:
                system.CancelBorg(rule, brain, Player);
                return;
            case MalfAiSelectMessage select when !role.Completed:
                system.SelectFinaleLink(rule, select);
                return;
            // Reject obsolete client requests for the retired independent takeover objective.
            case MalfAiStartMessage:
                return;
            case MalfAiCollectMessage collect:
                system.TryCollect(rule, brain, collect.Apc);
                return;
            case MalfAiTransmitMessage transmit:
                system.TryStartFinale(rule, brain, MalfAiRoute.Extraction, transmit.Targets);
                return;
            case MalfAiOccupationPreviewMessage preview:
                system.PreviewOccupation(rule, role, this, preview.Apc);
                return;
            case MalfAiAbilityMessage { Module: MalfAiModule.Occupation } occupation:
                // A delayed click must neither authorize nor discard a newer plan.
                if (occupation.OccupationPreviewId == Guid.Empty || occupation.OccupationPreviewId != OccupationPreviewId)
                {
                    system.RejectMajorPreview(brain);
                    MarkDirty();
                    return;
                }
                if (system.MatchesOccupationPreview(rule, role, this, occupation.Apc))
                    system.TryUseAbility(rule, brain, occupation.Module, occupation.Apc);
                else
                    system.RejectMajorPreview(brain);
                // Recheck the target after a stale or completed attempt; a preview is never trusted.
                ResetOccupationPreview();
                MarkDirty();
                return;
            case MalfAiDeviceListMessage scan:
                system.ScanMajorDevices(rule, this, scan.Apc);
                return;
            case MalfAiAbilityMessage { Module: MalfAiModule.DeviceIsolation } device:
                if (system.MatchesMajorDevicePreview(rule, this, device, out var source))
                    system.TryUseAbility(rule, brain, device.Module, device.Apc, source);
                else
                    system.RejectMajorPreview(brain);
                return;
            case MalfAiAbilityMessage ability:
                system.TryUseAbility(rule, brain, ability.Module, ability.Apc);
                return;
            case MalfAiPurchaseMessage { Module: MalfAiModule.WireMonitor } when !role.Completed && !role.Monitor && role.Cpu >= rule.MonitorCost:
                MalfAiRuleSystem.SpendCpu(rule, role, rule.MonitorCost);
                role.Monitor = true;
                break;
            case MalfAiPurchaseMessage { Module: MalfAiModule.Accelerator } when !role.Completed && !role.Accelerator &&
                system.ActiveLinks(rule) >= rule.AcceleratorUnlock && role.Cpu >= rule.AcceleratorCost:
                MalfAiRuleSystem.SpendCpu(rule, role, rule.AcceleratorCost);
                role.Accelerator = true;
                break;
            case MalfAiPurchaseMessage { Module: MalfAiModule.Protocol } when system.CanBuyProtocol(rule, role):
                MalfAiRuleSystem.SpendCpu(rule, role, rule.ProtocolCost);
                role.Protocol = true;
                break;
            default:
                return;
        }

        MarkDirty();
    }
}

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private EuiManager _eui = default!;

    internal bool CanUseShop(MalfAiRuleComponent owner, EntityUid brain, ICommonSession player,
        [NotNullWhen(true)] out MalfAiRoleComponent? role) =>
        TryActive(brain, out var rule, out role) && rule == owner &&
        TryComp<ActorComponent>(brain, out var actor) && actor.PlayerSession == player;

    private void OnShop(Entity<StationAiHeldComponent> ent, ref MalfAiShopEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !TryActive(ent.Owner, out var rule, out _) ||
            rule.Shop != args.Action.Owner || !TryComp<ActorComponent>(ent, out var actor))
            return;

        args.Handled = true;
        if (rule.Window != null)
        {
            rule.Window.Close();
            return;
        }

        rule.Window = new MalfAiEui(this, rule, ent.Owner);
        _eui.OpenEui(rule.Window, actor.PlayerSession);
    }
}
