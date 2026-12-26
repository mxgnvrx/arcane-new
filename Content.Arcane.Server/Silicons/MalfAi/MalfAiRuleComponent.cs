using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Light.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

[RegisterComponent]
public sealed partial class MalfAiRuleComponent : Component
{
    [DataField] public EntProtoId ShopAction = "ActionMalfAiShop";
    [DataField] public EntProtoId CaptureAction = "ActionMalfAiCapture";
    [DataField] public int CpuCapacity = 80;
    [DataField] public int IncomeLimit = 5;
    [DataField] public int MonitorCost = 10;
    [DataField] public int AcceleratorCost = 18;
    [DataField] public float IncomeInterval = 15;
    [DataField] public float CaptureDuration = 15;
    [DataField] public float AcceleratedDuration = 9;
    [DataField] public float HoldDuration = 180;
    [DataField] public int FinaleReserves = 2;
    [DataField] public TimeSpan FinaleRetry = TimeSpan.FromSeconds(30);
    [DataField] public TimeSpan BackupGrace = TimeSpan.FromSeconds(20);
    [DataField] public int LightsCost = 12;
    [DataField] public int LockdownCost = 20;
    [DataField] public int CamerasCost = 15;
    [DataField] public TimeSpan LightsCooldown = TimeSpan.FromSeconds(35);
    [DataField] public TimeSpan LockdownCooldown = TimeSpan.FromSeconds(60);
    [DataField] public TimeSpan CamerasCooldown = TimeSpan.FromSeconds(45);
    [DataField] public TimeSpan LightsDuration = TimeSpan.FromSeconds(18);
    [DataField] public TimeSpan LockdownDuration = TimeSpan.FromSeconds(20);
    [DataField] public float CameraRadius = 14;
    [DataField] public int CameraLimit = 6;
    [DataField] public TimeSpan RepairProtection = TimeSpan.FromSeconds(20);

    [ViewVariables] public EntityUid? Mind;
    [ViewVariables] public NetUserId User;
    [ViewVariables] public EntityUid Role;
    [ViewVariables] public EntityUid Station;
    [ViewVariables] public int Required;
    [ViewVariables] public float Held;
    [ViewVariables] public bool Finalizing;
    [ViewVariables] public TimeSpan FinaleReady;
    public int FinaleLimit => Required + FinaleReserves;
    public int AcceleratorUnlock => Math.Min(3, Required);
    public int LockdownUnlock => Math.Min(2, Required);
    [ViewVariables] public TimeSpan? BackupUntil;
    public int LastCooldown;
    [ViewVariables] public readonly Dictionary<EntityUid, TimeSpan> ProtectedUntil = new();

    // All of these belong to one uninterrupted installation.
    [ViewVariables] public EntityUid? Brain;
    [ViewVariables] public EntityUid Core;
    public EntityUid? Shop;
    public EntityUid? Capture;
    public MalfAiEui? Window;
    [ViewVariables] public EntityUid? Target;
    [ViewVariables] public float Remaining;
    public float VisionDelay;
    [ViewVariables] public readonly Dictionary<EntityUid, float> Links = new();
    // Editable before launch. During a takeover only losses can change membership.
    [ViewVariables] public readonly HashSet<EntityUid> FinaleLinks = new();
    public readonly Dictionary<EntityUid, MalfAiSector> Sectors = new();
    public readonly Dictionary<EntityUid, (EntityUid Apc, BlinkingPoweredLightComponent Blink)> Lights = new();
    public readonly Dictionary<EntityUid, MalfAiLockdownComponent> Doors = new();
}

[RegisterComponent]
public sealed partial class MalfAiLockdownComponent : Component
{
    public EntityUid Apc;
    public TimeSpan Until;
    public bool Bolted;
}
