using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.ActionBlocker;
using Content.Shared.Examine;
using Content.Shared.Verbs;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private static readonly TimeSpan BorgResetDuration = TimeSpan.FromSeconds(4);

    private int _borgLinkId;

    private void InitializeBorgRecovery()
    {
        SubscribeLocalEvent<MalfAiBorgLinkComponent, ComponentStartup>(OnBorgLinkStartup);
        SubscribeLocalEvent<MalfAiBorgLinkComponent, ExaminedEvent>(OnBorgExamine);
        SubscribeLocalEvent<MalfAiBorgLinkComponent, GetVerbsEvent<AlternativeVerb>>(OnBorgResetVerb);
        SubscribeLocalEvent<MalfAiBorgLinkComponent, MalfAiBorgResetEvent>(OnBorgReset);
    }

    private int NextBorgLinkId()
    {
        if (++_borgLinkId == 0)
            _borgLinkId = 1;

        return _borgLinkId;
    }

    private void OnBorgLinkStartup(Entity<MalfAiBorgLinkComponent> ent, ref ComponentStartup args)
    {
        if (ent.Comp.LinkId == 0)
            ent.Comp.LinkId = NextBorgLinkId();
    }

    private void OnBorgExamine(Entity<MalfAiBorgLinkComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || IsRemoving(ent.Owner) || Paused(ent.Owner))
            return;

        args.PushMessage(FormattedMessage.FromMarkupPermissive(Loc.GetString("malf-ai-borg-examine")));
    }

    private void OnBorgResetVerb(Entity<MalfAiBorgLinkComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool ||
            !CanResetBorg(ent.Owner, user, tool, out _))
            return;

        var borg = ent.Owner;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-borg-reset"),
            Act = () => TryStartBorgReset(borg, user, tool),
        });
    }

    private void TryStartBorgReset(EntityUid borg, EntityUid user, EntityUid tool)
    {
        if (!CanResetBorg(borg, user, tool, out var link))
            return;

        if (link.LinkId == 0)
            link.LinkId = NextBorgLinkId();

        _tools.UseTool(tool, user, borg, BorgResetDuration, [Pulsing], new MalfAiBorgResetEvent(link.LinkId), out _);
    }

    private void OnBorgReset(Entity<MalfAiBorgLinkComponent> ent, ref MalfAiBorgResetEvent args)
    {
        if (args.Cancelled || args.Handled ||
            args.Target != ent.Owner ||
            args.Used is not { } tool ||
            args.LinkId == 0 ||
            ent.Comp.LinkId != args.LinkId ||
            !CanResetBorg(ent.Owner, args.User, tool, out var current) ||
            !ReferenceEquals(current, ent.Comp) ||
            current.LinkId != args.LinkId)
            return;

        DisconnectBorg(ent.Owner);
        if (TryComp<MalfAiBorgLinkComponent>(ent.Owner, out var remaining) &&
            (ReferenceEquals(remaining, ent.Comp) || remaining.LinkId == args.LinkId))
            return;

        args.Handled = true;
        if (!IsRemoving(ent.Owner))
            _popup.PopupEntity(Loc.GetString("malf-ai-borg-restored"), ent.Owner, args.User);
    }

    private bool CanResetBorg(
        EntityUid borg,
        EntityUid user,
        EntityUid tool,
        [NotNullWhen(true)] out MalfAiBorgLinkComponent? link)
    {
        link = null;

        if (user == borg || tool == user || tool == borg ||
            IsRemoving(borg) || Paused(borg) ||
            IsRemoving(user) || Paused(user) ||
            IsRemoving(tool) || Paused(tool))
            return false;

        if (!TryComp<MalfAiBorgLinkComponent>(borg, out var comp))
            return false;

        if (!_hands.TryGetActiveItem(user, out var activeItem) ||
            activeItem != tool ||
            !_interaction.TryGetUsedEntity(user, out var usedTool) ||
            usedTool != tool ||
            !_tools.HasQuality(tool, Pulsing) ||
            !EntityManager.System<ActionBlockerSystem>().CanInteract(user, borg) ||
            !_interaction.InRangeAndAccessible(user, borg))
            return false;

        link = comp;
        return true;
    }
}
