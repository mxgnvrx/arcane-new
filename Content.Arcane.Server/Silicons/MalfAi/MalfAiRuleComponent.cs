namespace Content.Arcane.Server.Silicons.MalfAi;

[RegisterComponent]
public sealed partial class MalfAiRuleComponent : Component
{
    [DataField] public EntProtoId ShopAction = "ActionMalfAiShop";
    [DataField] public EntProtoId CaptureAction = "ActionMalfAiCapture";
    [DataField] public int CpuCapacity = 60;
    [DataField] public int IncomeLimit = 4;
    [DataField] public int MonitorCost = 8;
    [DataField] public int AcceleratorCost = 16;
    [DataField] public float IncomeInterval = 10;
    [DataField] public float CaptureDuration = 15;
    [DataField] public float AcceleratedDuration = 9;
    [DataField] public float HoldDuration = 120;
    [DataField] public TimeSpan RepairProtection = TimeSpan.FromSeconds(20);

    [ViewVariables] public EntityUid? Mind;
    [ViewVariables] public NetUserId User;
    [ViewVariables] public EntityUid Role;
    [ViewVariables] public EntityUid Station;
    [ViewVariables] public int Required;
    [ViewVariables] public float Held;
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
}
