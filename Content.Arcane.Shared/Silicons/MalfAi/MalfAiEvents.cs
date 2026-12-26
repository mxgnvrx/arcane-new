using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Content.Shared.Eui;

namespace Content.Arcane.Shared.Silicons.MalfAi;

public sealed partial class MalfAiShopEvent : InstantActionEvent;

public sealed partial class MalfAiCaptureEvent : EntityTargetActionEvent;

[Serializable, NetSerializable]
public sealed partial class MalfAiRepairEvent : SimpleDoAfterEvent;

/// <summary>Only the presence of the abnormal display is public.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class MalfAiLinkedComponent : Component;

[Serializable, NetSerializable]
public enum MalfAiModule : byte
{
    WireMonitor,
    Accelerator,
}

[Serializable, NetSerializable]
public sealed class MalfAiPurchaseMessage(MalfAiModule module) : EuiMessageBase
{
    public readonly MalfAiModule Module = module;
}

[Serializable, NetSerializable]
public sealed class MalfAiState : EuiStateBase
{
    public int Cpu;
    public int Capacity;
    public int Links;
    public int Required;
    public int HoldRemaining;
    public int CaptureRemaining;
    public int MonitorCost;
    public int AcceleratorCost;
    public float IncomeInterval;
    public int IncomeLimit;
    public float CaptureDuration;
    public float AcceleratedDuration;
    public bool Monitor;
    public bool Accelerator;
}
