using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Examine;
using Content.Shared.Verbs;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private int _borgLinkId;

    private void InitializeBorgRecovery()
    {
        SubscribeLocalEvent<MalfAiBorgLinkComponent, ComponentStartup>(OnBorgLinkStartup);
        SubscribeLocalEvent<MalfAiBorgLinkComponent, ComponentShutdown>(OnToolTargetShutdown);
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
            !CanResetBorg(ent, user, tool, out _))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-borg-reset"),
            Act = () =>
            {
                if (CanResetBorg(ent, user, tool, out var rule))
                    StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, ent.Comp, rule,
                        new MalfAiBorgResetEvent(ent.Comp.LinkId)), RecoveryDuration);
            },
        });
    }

    private void OnBorgReset(Entity<MalfAiBorgLinkComponent> ent, ref MalfAiBorgResetEvent args)
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) ||
            ent.Comp.LinkId != args.LinkId ||
            !CanResetBorg(ent, args.User, attempt.Tool, out var rule) || !ReferenceEquals(rule, attempt.Rule))
            return;

        EndBorg(rule);
        if (TryComp<MalfAiBorgLinkComponent>(ent.Owner, out var remaining) &&
            (ReferenceEquals(remaining, ent.Comp) || remaining.LinkId == args.LinkId))
            return;

        args.Handled = true;
        if (!IsRemoving(ent.Owner))
            _popup.PopupEntity(Loc.GetString("malf-ai-borg-restored"), ent.Owner, args.User);
    }

    private bool CanResetBorg(Entity<MalfAiBorgLinkComponent> ent, EntityUid user, EntityUid tool,
        [NotNullWhen(true)] out MalfAiRuleComponent? rule)
    {
        rule = null;
        if (!CanUseMultitool(ent.Owner, user, tool) ||
            !TryComp<MalfAiBorgLinkComponent>(ent.Owner, out var current) ||
            !ReferenceEquals(current, ent.Comp) || current.LinkId == 0)
            return false;

        rule = FindBorgRule(ent.Owner);
        return rule?.Borg is { Linked: true } link && BorgStillValid(rule, link);
    }
}
