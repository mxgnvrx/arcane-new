using System.Linq;
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Content.Shared.Eui;

namespace Content.Arcane.Shared.Silicons.MalfAi;

public sealed partial class MalfAiShopEvent : InstantActionEvent;

public sealed partial class MalfAiCaptureEvent : EntityTargetActionEvent;

[Serializable, NetSerializable]
public sealed partial class MalfAiRepairEvent : SimpleDoAfterEvent;

/// <summary>The same public APC warning represents a visible link or a decoy.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class MalfAiDisplayComponent : Component;

[RegisterComponent]
public sealed partial class MalfAiLinkedComponent : Component;

[RegisterComponent]
public sealed partial class MalfAiMaskedComponent : Component;

[Serializable, NetSerializable]
public enum MalfAiModule : byte
{
    WireMonitor,
    Accelerator,
    Lights,
    Lockdown,
    Cameras,
    Decoy,
    Mask,
    Spoof,
    Scout,
    Sensor,
    Overload,
    Protocol,
    Siege,
    DeviceIsolation,
    SectorIsolation,
    SectorSilence,
    Bastion,
    BorgHack,
    Occupation,
}

[Serializable, NetSerializable]
public enum MalfAiSpecialization : byte
{
    None,
    Stealth,
    Expansion,
    Control,
}

[Serializable, NetSerializable]
public enum MalfAiRoute : byte
{
    Undecided,
    Takeover,
    Extraction,
}

[Serializable, NetSerializable]
public sealed class MalfAiSpecializeMessage(MalfAiSpecialization specialization) : EuiMessageBase
{
    public readonly MalfAiSpecialization Specialization = specialization;
}

[Serializable, NetSerializable]
public sealed class MalfAiStartMessage(NetEntity[] targets) : EuiMessageBase
{
    public readonly NetEntity[] Targets = targets;
}

[Serializable, NetSerializable]
public sealed class MalfAiCollectMessage(NetEntity apc) : EuiMessageBase
{
    public readonly NetEntity Apc = apc;
}

[Serializable, NetSerializable]
public sealed class MalfAiTransmitMessage(NetEntity[] targets) : EuiMessageBase
{
    public readonly NetEntity[] Targets = targets;
}

[Serializable, NetSerializable]
public sealed class MalfAiSelectMessage(NetEntity apc, bool selected) : EuiMessageBase
{
    public readonly NetEntity Apc = apc;
    public readonly bool Selected = selected;
}

[Serializable, NetSerializable]
public sealed class MalfAiAbilityMessage(MalfAiModule module, NetEntity apc, NetEntity? source = null,
    Guid occupationPreviewId = default, Guid devicePreviewId = default) : EuiMessageBase
{
    public readonly MalfAiModule Module = module;
    public readonly NetEntity Apc = apc;
    public readonly NetEntity? Source = source;
    public readonly Guid OccupationPreviewId = occupationPreviewId;
    public readonly Guid DevicePreviewId = devicePreviewId;
}

[Serializable, NetSerializable]
public readonly record struct MalfAiSector(
    NetEntity Apc,
    string Beacon,
    bool Selected = false,
    bool Masked = false,
    bool Fragment = false,
    bool CanCollect = false)
{
    public string DisplayName()
    {
        var number = Loc.GetString("malf-ai-sector", ("number", Apc.ToString()));
        return string.IsNullOrEmpty(Beacon) ? number : $"{Beacon} · {number}";
    }
}

[Serializable, NetSerializable]
public sealed class MalfAiOccupationPreviewMessage(NetEntity apc) : EuiMessageBase
{
    public readonly NetEntity Apc = apc;
}

[Serializable, NetSerializable]
public sealed class MalfAiDeviceListMessage(NetEntity apc) : EuiMessageBase
{
    public readonly NetEntity Apc = apc;
}

[Serializable, NetSerializable]
public readonly record struct MalfAiDeviceOption(NetEntity Id, string Name);

[Serializable, NetSerializable]
public readonly record struct MalfAiOperation(MalfAiModule Module, int Cpu, int Links, int Duration, int Cooldown, int Remaining);

[Serializable, NetSerializable]
public sealed class MalfAiPurchaseMessage(MalfAiModule module) : EuiMessageBase
{
    public readonly MalfAiModule Module = module;
}

[Serializable, NetSerializable]
public sealed class MalfAiBorgInviteMessage(NetEntity apc) : EuiMessageBase
{
    public readonly NetEntity Apc = apc;
}

[Serializable, NetSerializable]
public sealed class MalfAiBorgCancelMessage : EuiMessageBase;

[Serializable, NetSerializable]
public sealed class MalfAiBorgResponseMessage(bool accept, bool linked, int revision) : EuiMessageBase
{
    public readonly bool Accept = accept;
    public readonly bool Linked = linked;
    public readonly int Revision = revision;
}

[Serializable, NetSerializable]
public sealed class MalfAiBorgState : EuiStateBase
{
    public bool Valid;
    public bool Linked;
    public int Remaining;
    public int Revision;
}

[Serializable, NetSerializable]
public sealed class MalfAiState : EuiStateBase
{
    public int Cpu;
    public int Capacity;
    public int LiveLinks;
    public List<MalfAiOperation> Operations = new();
    public NetEntity? DeviceSector;
    public Guid DevicePreviewId;
    public List<MalfAiDeviceOption> Devices = new();
    public NetEntity[] DeviceSources = [];
    public int BastionRemaining;
    public int OccupationStage;
    public int OccupationSeconds;
    public int OccupationWarmup;
    public NetEntity? OccupationAnchor;
    public NetEntity? OccupationPreviewApc;
    public Guid OccupationPreviewId;
    public bool OccupationCanStart;
    public bool OccupationTargetReady => OccupationPreviewId != Guid.Empty;
    public NetEntity[] OccupationSources = [];
    public List<MalfAiDeviceOption> OccupationDevices = new();
    public int BorgHackStage;
    public int BorgHackSeconds;
    public int Links;
    public int Required;
    public int HoldRemaining;
    public int CaptureRemaining;
    public MalfAiRoute Route;
    public int Fragments;
    public int FragmentRemaining;
    public int FragmentDuration;
    public int TransmissionDuration;
    public bool CanTransmit;
    public bool CanExtract;
    public NetEntity? Collecting;
    public MalfAiSpecialization Specialization;
    public bool Protocol;
    public bool CanBuyProtocol;
    public int ProtocolCost;
    public int ProtocolUnlock;
    public int ProtocolAbilityCost;
    public double ProtocolDuration;
    public double ProtocolCooldown;
    public double ProtocolCaptureDuration;
    public double ProtocolAcceleratedDuration;
    public double ProtocolIncomeInterval;
    public int AcceleratorUnlock;
    public int LockdownUnlock;
    public int MonitorCost;
    public int AcceleratorCost;
    public float IncomeInterval;
    public int IncomeLimit;
    public float CaptureDuration;
    public float AcceleratedDuration;
    public bool Monitor;
    public bool PatchDetected;
    public int SnapshotCost;
    public bool SnapshotStored;
    public bool SnapshotSpent;
    public bool Accelerator;
    public bool Finalizing;
    public const int SiegeCost = 25;
    public const int SiegeSeconds = 15;
    public bool SiegeUnlocked;
    public bool SiegeUsed;
    public int FinaleCount;
    public int FinaleLimit;
    public int RetryRemaining;
    public bool Completed;
    public List<MalfAiSector> Sectors = new();
    public int LightsCost;
    public int LockdownCost;
    public int CamerasCost;
    public int LightsRemaining;
    public int LockdownRemaining;
    public int CamerasRemaining;
    public double LightsDuration;
    public double LightsCooldown;
    public double LockdownDuration;
    public double LockdownCooldown;
    public double CamerasCooldown;
    public int CameraLimit;
    public float CameraRadius;
    public int DecoyCost;
    public int MaskCost;
    public int SpoofCost;
    public int DecoyRemaining;
    public int MaskRemaining;
    public int SpoofRemaining;
    public double DecoyCooldown;
    public double MaskCooldown;
    public double SpoofCooldown;
    public double DecoyDuration;
    public double MaskDuration;
    public double SpoofDuration;
    public int ScoutCost;
    public int SensorCost;
    public int OverloadCost;
    public int ScoutRemaining;
    public int SensorRemaining;
    public int OverloadRemaining;
    public double ScoutCooldown;
    public double SensorCooldown;
    public double OverloadCooldown;
    public double ScoutDuration;
    public double SensorDuration;
    public double OverloadDuration;
    public bool BorgPending;
    public bool BorgLinked;
    public int BorgRemaining;

    public NetEntity[] GetFinaleTargets() => Sectors.Where(s => s.Selected).Select(s => s.Apc).ToArray();
}
