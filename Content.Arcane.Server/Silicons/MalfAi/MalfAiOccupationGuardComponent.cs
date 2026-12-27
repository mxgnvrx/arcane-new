using Robust.Shared.Maths;

namespace Content.Arcane.Server.Silicons.MalfAi;

/// <summary>A temporary non-blocking field projector. A spawned but unowned prototype is inert.</summary>
[RegisterComponent]
public sealed partial class MalfAiOccupationGuardComponent : Component
{
    internal MalfAiOccupation? Occupation;
    internal Vector2i Tile;
    internal TimeSpan NextWarning;
    internal TimeSpan? PulseAt;
    internal readonly Dictionary<EntityUid, EntityUid> Slows = new();
}
