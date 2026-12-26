using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Examine;
using Content.Shared.GameTicking.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Content.Shared.Wires;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private SharedToolSystem _tools = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;

    private static readonly ProtoId<ToolQualityPrototype> Pulsing = "Pulsing";

    private void InitializeRepair()
    {
        SubscribeLocalEvent<MalfAiLinkedComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<MalfAiLinkedComponent, GetVerbsEvent<AlternativeVerb>>(OnRepairVerb);
        SubscribeLocalEvent<MalfAiLinkedComponent, MalfAiRepairEvent>(OnRepair);
    }

    private void OnExamine(Entity<MalfAiLinkedComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString("malf-ai-examine"));
    }

    private bool CanRepair(EntityUid apc, EntityUid user, EntityUid tool) =>
        HasComp<MalfAiLinkedComponent>(apc) && TryComp<WiresPanelComponent>(apc, out var panel) && panel.Open &&
        _hands.IsHolding(user, tool) && _tools.HasQuality(tool, Pulsing) &&
        _interaction.InRangeUnobstructed(user, apc);

    private void OnRepairVerb(Entity<MalfAiLinkedComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool || !CanRepair(ent, user, tool))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-repair"),
            Act = () =>
            {
                if (CanRepair(ent, user, tool))
                    _tools.UseTool(tool, user, ent, 4f, Pulsing, new MalfAiRepairEvent());
            },
        });
    }

    private void OnRepair(Entity<MalfAiLinkedComponent> ent, ref MalfAiRepairEvent args)
    {
        if (args.Cancelled || args.Handled || args.Used is not { } tool || !CanRepair(ent, args.User, tool))
            return;

        args.Handled = true;
        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var rule, out _))
        {
            if (!rule.Links.ContainsKey(ent.Owner))
                continue;

            Unlink(rule, ent.Owner);
            rule.ProtectedUntil[ent.Owner] = Timing.CurTime + rule.RepairProtection;
            _popup.PopupEntity(Loc.GetString("malf-ai-restored", ("seconds", rule.RepairProtection.TotalSeconds)),
                ent.Owner, args.User);
            break;
        }
    }
}
