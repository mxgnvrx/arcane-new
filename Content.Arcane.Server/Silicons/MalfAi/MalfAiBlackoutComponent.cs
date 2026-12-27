using Content.Shared.Light.Components;
using Content.Shared.VendingMachines.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

[RegisterComponent]
public sealed partial class MalfAiBlackoutComponent : Component
{
    public MalfAiRuleComponent Rule = default!;
    public TimeSpan Until;
    public TimeSpan PulseEnd;
    public TimeSpan NextPulse;
    public readonly Dictionary<EntityUid, BlinkingPoweredLightComponent> Lights = new();
    public readonly Dictionary<EntityUid, (VendingMachineEjectComponent Eject, bool OwnsSuppression)> Vendors = new();
}
