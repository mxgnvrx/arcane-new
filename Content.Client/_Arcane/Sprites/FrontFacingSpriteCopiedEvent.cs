using Robust.Client.GameObjects;

namespace Content.Client.Sprites;

/// <summary>
/// Raised on a source entity after copying its layers into a separate front-facing sprite.
/// </summary>
[ByRefEvent]
public readonly record struct FrontFacingSpriteCopiedEvent(Entity<SpriteComponent> Copy);
