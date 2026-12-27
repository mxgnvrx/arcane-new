using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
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
    private static readonly TimeSpan RecoveryDuration = TimeSpan.FromSeconds(4);

    private void InitializeRepair()
    {
        SubscribeLocalEvent<MalfAiLinkedComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<MalfAiDecoyComponent, ExaminedEvent>(OnDecoyExamine);
        SubscribeLocalEvent<MalfAiSpoofComponent, ExaminedEvent>(OnSpoofExamine);
        SubscribeLocalEvent<MalfAiLockdownComponent, ExaminedEvent>(OnLockdownExamine);
        SubscribeLocalEvent<MalfAiLinkedComponent, GetVerbsEvent<AlternativeVerb>>(OnRepairVerb);
        SubscribeLocalEvent<MalfAiLinkedComponent, MalfAiRepairEvent>(OnRepair);
        SubscribeLocalEvent<MalfAiLinkedComponent, ComponentShutdown>(OnToolTargetShutdown);
        SubscribeCrisisReset<MalfAiBlackoutComponent>();
        SubscribeCrisisReset<MalfAiBlackoutSourceComponent>();
        SubscribeCrisisReset<MalfAiSignalComponent>();
    }

    private void SubscribeCrisisReset<T>() where T : Component
    {
        SubscribeLocalEvent<T, GetVerbsEvent<AlternativeVerb>>(OnCrisisResetVerb);
        SubscribeLocalEvent<T, MalfAiRepairEvent>(OnCrisisReset);
    }

    private void OnExamine(Entity<MalfAiLinkedComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange && HasComp<MalfAiMaskedComponent>(ent.Owner))
            return;

        using (args.PushGroup(nameof(MalfAiLinkedComponent)))
        {
            args.PushMarkup(Loc.GetString("malf-ai-examine"));
            if (IsFinaleLink(ent.Owner))
                args.PushMarkup(Loc.GetString("malf-ai-examine-finale"));
            if (args.IsInDetailsRange)
                args.PushText(Loc.GetString("malf-ai-examine-details"));
        }
    }

    private void OnDecoyExamine(Entity<MalfAiDecoyComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushText(Loc.GetString("malf-ai-decoy-examine"));
        else
            args.PushMarkup(Loc.GetString("malf-ai-examine"));
    }

    private void OnSpoofExamine(Entity<MalfAiSpoofComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushText(Loc.GetString("malf-ai-spoof-examine"));
    }

    private void OnLockdownExamine(Entity<MalfAiLockdownComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Bolted && _doors.IsBolted(ent.Owner))
            args.PushMarkup(Loc.GetString("malf-ai-lockdown-examine"));
    }

    private bool IsFinaleLink(EntityUid uid)
    {
        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var rule, out _))
        {
            if (rule.Finalizing && rule.FinaleLinks.Contains(uid))
                return true;
        }

        return false;
    }

    private bool CanRepair(Entity<MalfAiLinkedComponent> ent, EntityUid user, EntityUid tool,
        [NotNullWhen(true)] out MalfAiRuleComponent? rule)
    {
        rule = null;
        if (!CanUseMultitool(ent.Owner, user, tool) ||
            !TryComp<MalfAiLinkedComponent>(ent.Owner, out var current) || !ReferenceEquals(current, ent.Comp) ||
            !TryComp<WiresPanelComponent>(ent.Owner, out var panel) || !panel.Open)
            return false;

        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var active, out _))
        {
            if (!active.Links.ContainsKey(ent.Owner) || !Online(active, ent.Owner))
                continue;

            rule = active;
            return true;
        }

        return false;
    }

    private void OnRepairVerb(Entity<MalfAiLinkedComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool || !CanRepair(ent, user, tool, out _))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-repair"),
            Act = () =>
            {
                if (CanRepair(ent, user, tool, out var rule))
                    StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, ent.Comp, rule, new MalfAiRepairEvent()),
                        RecoveryDuration);
            },
        });
    }

    private void OnRepair(Entity<MalfAiLinkedComponent> ent, ref MalfAiRepairEvent args)
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) ||
            !CanRepair(ent, args.User, attempt.Tool, out var rule) || !ReferenceEquals(rule, attempt.Rule))
            return;

        args.Handled = true;
        rule.Repairs++;
        RecordSample(rule, ent.Owner, args.User);
        Unlink(rule, ent.Owner);
        rule.ProtectedUntil[ent.Owner] = Timing.CurTime + rule.RepairProtection;
        _popup.PopupEntity(Loc.GetString("malf-ai-restored", ("seconds", rule.RepairProtection.TotalSeconds)),
            ent.Owner, args.User);
    }

    private bool IsPendingCrisis(MalfAiRuleComponent rule)
    {
        if (GameTicker.RunLevel != GameRunLevel.InRound || rule.Outcome != MalfAiOutcome.Won ||
            rule.Crisis != MalfAiCrisisOutcome.Pending || rule.NextIncidentTick == null || IsRemoving(rule.Station))
            return false;

        var rules = QueryActiveRules();
        while (rules.MoveNext(out var uid, out var active, out _, out _))
        {
            if (ReferenceEquals(active, rule))
                return !IsRemoving(uid);
        }

        return false;
    }

    private MalfAiRuleComponent? LocalResetRule<T>(Entity<T> ent, EntityUid user, EntityUid tool) where T : Component
    {
        if (HasComp<MalfAiLinkedComponent>(ent.Owner) || !CanUseMultitool(ent.Owner, user, tool) ||
            !TryComp<WiresPanelComponent>(ent.Owner, out var panel) || !panel.Open ||
            !TryComp<T>(ent.Owner, out var marker) || !ReferenceEquals(marker, ent.Comp))
            return null;

        return marker switch
        {
            MalfAiSignalComponent signal when ActiveSignalSource(ent.Owner, signal) => signal.Rule,
            MalfAiBlackoutComponent effect when ActiveBlackoutSource(ent.Owner, effect) => effect.Rule,
            MalfAiBlackoutSourceComponent { Effect: { } effect } when ActiveBlackoutSource(ent.Owner, effect) => effect.Rule,
            _ => null,
        };
    }

    private void OnCrisisResetVerb<T>(Entity<T> ent, ref GetVerbsEvent<AlternativeVerb> args) where T : Component
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool ||
            LocalResetRule(ent, user, tool) is not { } rule)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-crisis-reset"),
            Act = () =>
            {
                if (ReferenceEquals(LocalResetRule(ent, user, tool), rule))
                    StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, ent.Comp, rule, new MalfAiRepairEvent()),
                        RecoveryDuration);
            },
        });
    }

    private void OnCrisisReset<T>(Entity<T> ent, ref MalfAiRepairEvent args) where T : Component
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) ||
            !ReferenceEquals(LocalResetRule(ent, args.User, attempt.Tool), attempt.Rule))
            return;

        // Contain only this incident. There is no remote connection to sample or protect.
        args.Handled = true;
        if (ent.Comp is MalfAiBlackoutSourceComponent source)
            EndSharedBlackout(source);
        else
            RemComp<T>(ent.Owner);
    }
}
