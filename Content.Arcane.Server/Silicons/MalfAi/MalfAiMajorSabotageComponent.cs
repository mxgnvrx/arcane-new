using Content.Server.Power.Components;
using Content.Server.Power.NodeGroups;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleComponent
{
    public const int DeviceIsolationCost = 12, DeviceIsolationSeconds = 45, DeviceIsolationCooldown = 75;
    public const int SectorIsolationCost = 30, SectorIsolationSeconds = 60, SectorIsolationCooldown = 150;
    public const int SectorIsolationLinks = 2, SectorIsolationApcs = 3, SectorIsolationDevices = 24;
    public const int SectorSilenceCost = 18, SectorSilenceSeconds = 40, SectorSilenceCooldown = 95, SectorSilenceRadius = 10;
    public TimeSpan MajorIsolationReady, MajorSilenceReady;
    public readonly Dictionary<EntityUid, (EntityUid Apc, ApcPowerReceiverComponent Receiver, TimeSpan Until, ApcNet Net, EntityUid[] SourceApcs)> MajorIsolations = new();
    public EntityUid? MajorSilencer;
}

public sealed partial class MalfAiBlackoutComponent
{
    public readonly Dictionary<EntityUid, ApcPowerReceiverComponent> MajorMachines = new();
}

/// <summary>At least one Arcane-owned isolation lease is present. Never replaces the receiver's actual power switch.</summary>
[RegisterComponent]
public sealed partial class MalfAiMachineIsolationComponent : Component
{
    public readonly HashSet<object> Owners = new();
}

[RegisterComponent]
public sealed partial class MalfAiSectorSilenceComponent : Component
{
    public MalfAiRuleComponent Rule = default!;
    public TimeSpan Until;
    public ApcNet Network = default!;
    public EntityUid[] SourceApcs = [];
    public readonly Dictionary<EntityUid, ApcPowerReceiverComponent> Cameras = new();
}
