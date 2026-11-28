namespace Content.Medical.Shared.Surgery;

// Arcane-Start
/// <summary>
/// The duration policy for a step. The native buckled operating-table speed, if any, is
/// supplied once; handlers can fill in the surface speed and exempt specific self-operated steps.
/// </summary>
[ByRefEvent]
public record struct SurgeryTimingModifiersEvent(
    EntityUid User,
    EntityUid Patient,
    EntityUid Part,
    float? SurfaceSpeedModifier,
    bool IgnoreSelfSpeedPenalty = false);
// Arcane-End
