using Content.Client.Sprites;
using Content.Shared.Humanoid;
using Robust.Client.GameObjects;
using Robust.Shared.Map;

namespace Content.Client.Examine;

public sealed partial class ExamineSystem
{
    private EntityUid? _examinePortrait;

    private EntityUid CreateExaminePortrait(EntityUid target, SpriteComponent sprite)
    {
        if (!HasComp<HumanoidProfileComponent>(target))
            return target;

        // Examine contents are a snapshot. Keep the corresponding front-facing portrait separate from the live sprite.
        ReleaseExaminePortrait();
        var copy = EntityManager.SpawnEntity(null, MapCoordinates.Nullspace);
        _examinePortrait = copy;
        var copySprite = EnsureComp<SpriteComponent>(copy);
        _sprite.CopySprite((target, sprite), (copy, copySprite));

        var ev = new FrontFacingSpriteCopiedEvent((copy, copySprite));
        RaiseLocalEvent(target, ref ev);
        return copy;
    }

    private void ReleaseExaminePortrait()
    {
        if (_examinePortrait is not { } portrait)
            return;

        _examinePortrait = null;
        if (!TerminatingOrDeleted(portrait))
            Del(portrait);
    }
}
