using Content.Server.Power.NodeGroups;
using Content.Server.Power.Components;
using Content.Shared.Light.Components;
using Content.Shared.VendingMachines.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

[RegisterComponent]
public sealed partial class MalfAiBlackoutComponent : Component
{
    public MalfAiRuleComponent Rule = default!;
    internal ApcNet? Domain;
    internal bool FullDomain;
    internal EntityUid[] SourceApcs = [];
    internal EntityUid[] PhysicalSources = [];
    internal TimeSpan DarkAfter;
    internal readonly Dictionary<EntityUid, ApcPowerReceiverComponent> LightingTargets = new();
    internal readonly HashSet<EntityUid> DarkLights = new();
    public TimeSpan PulseEnd;
    public TimeSpan NextPulse;
    public readonly Dictionary<EntityUid, BlinkingPoweredLightComponent> Lights = new();
    public readonly Dictionary<EntityUid, (VendingMachineEjectComponent Eject, bool OwnsSuppression)> Vendors = new();
}

/// <summary>Additional committed feeder of a shared blackout domain.</summary>
[RegisterComponent]
public sealed partial class MalfAiBlackoutSourceComponent : Component
{
    internal MalfAiBlackoutComponent? Effect;
}
