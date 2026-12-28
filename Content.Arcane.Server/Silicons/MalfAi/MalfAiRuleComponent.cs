using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Light.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public enum MalfAiOutcome : byte
{
    Pending,
    Won,
    Defended,
    Cancelled,
}

[RegisterComponent]
public sealed partial class MalfAiRuleComponent : Component
{
    public const int RequiredFragments = 3;

    // Fixed at assignment; crew actions never lower the objective or its fragment requirement.
    [ViewVariables] public int RequiredFragmentCount = RequiredFragments;
    [ViewVariables] public bool PhysicalFragmentSources;
    internal readonly Dictionary<EntityUid, (string Id, string Name)> FragmentDistricts = new();
    [DataField] public TimeSpan SignalWaveInterval = TimeSpan.FromSeconds(60);
    [DataField] public int SignalDroneCapSmall = 2;
    [DataField] public int SignalDroneCapMedium = 6;
    [DataField] public int SignalDroneCapLarge = 9;
    [ViewVariables] public int SignalWaves;

    [DataField] public EntProtoId ShopAction = "ActionMalfAiShop";
    [DataField] public EntProtoId CaptureAction = "ActionMalfAiCapture";
    [DataField] public int CpuCapacity = 120;
    [DataField] public int IncomeLimit = 8;
    [DataField] public int MonitorCost = 10;
    [DataField] public int AcceleratorCost = 18;

    /// <summary>
    /// CPU spent to permanently upgrade the chosen specialization.
    /// </summary>
    [DataField] public int ProtocolCost = 10;

    /// <summary>
    /// CPU per use of Mask with the Stealth protocol or Lockdown with the Control protocol.
    /// </summary>
    [DataField] public int ProtocolAbilityCost = 12;

    [DataField] public float IncomeInterval = 15;
    [DataField] public float CaptureDuration = 15;
    [DataField] public float AcceleratedDuration = 9;
    [DataField] public float HoldDuration = 180;

    /// <summary>
    /// Seconds of uninterrupted collection required at each distinct source APC.
    /// </summary>
    [DataField] public float FragmentDuration = 10f;

    /// <summary>
    /// Seconds to hold the key APCs during a public data transmission.
    /// </summary>
    [DataField] public float TransmissionDuration = 150f;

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

    /// <summary>
    /// CPU spent when another APC can display a false load.
    /// </summary>
    [DataField] public int DecoyCost = 10;

    /// <summary>
    /// CPU spent to conceal a link and suspend its income.
    /// </summary>
    [DataField] public int MaskCost = 20;

    /// <summary>
    /// CPU spent to broadcast a false equipment fault.
    /// </summary>
    [DataField] public int SpoofCost = 25;

    /// <summary>
    /// Base delay between false loads before specialization bonuses.
    /// </summary>
    [DataField] public TimeSpan DecoyCooldown = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Base delay between link masks before specialization bonuses.
    /// </summary>
    [DataField] public TimeSpan MaskCooldown = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Base delay between false reports before specialization bonuses.
    /// </summary>
    [DataField] public TimeSpan SpoofCooldown = TimeSpan.FromSeconds(120);

    /// <summary>
    /// How long the power monitor displays the false load.
    /// </summary>
    [DataField] public TimeSpan DecoyDuration = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long a concealed link forfeits CPU income.
    /// </summary>
    [DataField] public TimeSpan MaskDuration = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long a close inspection can disprove the report.
    /// </summary>
    [DataField] public TimeSpan SpoofDuration = TimeSpan.FromSeconds(45);

    [DataField] public int SensorCost = 12;
    [DataField] public TimeSpan SensorCooldown = TimeSpan.FromSeconds(75);
    [DataField] public TimeSpan SensorDuration = TimeSpan.FromSeconds(20);

    [ViewVariables] public int Captures;
    [ViewVariables] public int Repairs;
    [ViewVariables] public int Aborts;
    [ViewVariables] public int FinaleStage;
    [ViewVariables] public bool SiegeUsed;
    internal readonly HashSet<string> AnnouncedAreas = new();
    [ViewVariables] public int CpuSpent;
    [ViewVariables] public MalfAiOutcome Outcome;
    [ViewVariables] public MalfAiRoute Route;
    [ViewVariables] public bool BorgAssisted;
    internal readonly HashSet<EntityUid> Samples = new();
    internal bool PatchReady;
    internal bool MaskedSample;
    internal bool Cured;
    internal EntityUid? SnapshotServer;
    // Recording consumes the slot. Only successful evacuation counts as using the rescue.
    internal bool SnapshotRecorded;
    internal bool SnapshotUsed;
    internal TimeSpan? NextIncidentTick;
    [ViewVariables] public EntityUid? Mind;
    [ViewVariables] public NetUserId User;
    [ViewVariables] public EntityUid Role;
    [ViewVariables] public EntityUid Station;
    [ViewVariables] public int Required;
    [ViewVariables] public float Held;
    [ViewVariables] public bool Finalizing;
    [ViewVariables] public TimeSpan FinaleReady;
    public float FinaleDuration => TransmissionDuration;
    public int FinaleLimit => Required + FinaleReserves;
    public int AcceleratorUnlock => Math.Min(3, Required);
    public int ProtocolUnlock => Math.Min(2, Required);
    public int LockdownUnlock => Math.Min(2, Required);
    [ViewVariables] public TimeSpan? BackupUntil;
    public int LastCooldown;
    internal TimeSpan BorgReady;
    internal readonly HashSet<NetUserId> BorgRefusals = new();
    internal MalfAiBorgConnection? Borg;
    internal MalfAiBorgEui? BorgWindow => Borg?.Window;
    [ViewVariables] public readonly Dictionary<EntityUid, TimeSpan> ProtectedUntil = new();

    // All of these belong to one uninterrupted installation.
    [ViewVariables] public EntityUid? Brain;
    [ViewVariables] public EntityUid Core;
    public EntityUid? Shop;
    public EntityUid? Capture;
    internal (EntityUid Brain, EntityUid Shop, EntityUid Capture)? BackupActions;
    public MalfAiEui? Window;
    [ViewVariables] public EntityUid? Target;
    [ViewVariables] public float Remaining;
    [ViewVariables] public EntityUid? Collecting;
    [ViewVariables] public float FragmentRemaining;
    internal string? CollectingArea;
    internal readonly Dictionary<EntityUid, string> Fragments = new();
    internal float SourceCheckDelay;
    public float VisionDelay;
    [ViewVariables] public readonly Dictionary<EntityUid, float> Links = new();
    // Editable before launch. During a takeover only losses can change membership.
    [ViewVariables] public readonly HashSet<EntityUid> FinaleLinks = new();
    public readonly Dictionary<EntityUid, MalfAiSector> Sectors = new();
    public readonly Dictionary<EntityUid, (EntityUid Apc, BlinkingPoweredLightComponent Blink)> Lights = new();
    public readonly Dictionary<EntityUid, MalfAiLockdownComponent> Doors = new();
    public readonly Dictionary<EntityUid, MalfAiInterferenceComponent> Interference = new();
    public (EntityUid Source, EntityUid Target, TimeSpan Until)? Decoy;
    public (EntityUid Apc, TimeSpan Until)? Mask;
    public (EntityUid Source, EntityUid Target, TimeSpan Until)? Spoof;
}

[RegisterComponent]
public sealed partial class MalfAiInterferenceComponent : Component
{
    public EntityUid Apc;
    public EntityUid Brain;
    public TimeSpan Until;
    public TimeSpan NextPulse;
}

[RegisterComponent]
public sealed partial class MalfAiDecoyComponent : Component;

[RegisterComponent]
public sealed partial class MalfAiSpoofComponent : Component;

[RegisterComponent]
public sealed partial class MalfAiLockdownComponent : Component
{
    public EntityUid Apc;
    public TimeSpan Until;
    public bool Bolted;
}
