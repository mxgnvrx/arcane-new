using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Server.Research.Components;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Power;
using Content.Shared.Verbs;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private void InitializeInvestigation()
    {
        SubscribeLocalEvent<ResearchConsoleComponent, GetVerbsEvent<AlternativeVerb>>(OnInvestigationVerb);
        SubscribeLocalEvent<ResearchConsoleComponent, MalfAiInvestigationEvent>(OnInvestigationComplete);
        SubscribeLocalEvent<ResearchConsoleComponent, ComponentShutdown>(OnToolTargetShutdown);
        SubscribeLocalEvent<ResearchConsoleComponent, PowerChangedEvent>(OnRecoveryPowerChanged);
        SubscribeLocalEvent<PowerMonitoringConsoleComponent, GetVerbsEvent<AlternativeVerb>>(OnInvestigationVerb);
        SubscribeLocalEvent<PowerMonitoringConsoleComponent, MalfAiInvestigationEvent>(OnInvestigationComplete);
        SubscribeLocalEvent<PowerMonitoringConsoleComponent, ComponentRemove>(OnPowerMonitorRemoved);
        SubscribeLocalEvent<PowerMonitoringConsoleComponent, PowerChangedEvent>(OnRecoveryPowerChanged);
    }

    private void OnPowerMonitorRemoved(Entity<PowerMonitoringConsoleComponent> ent, ref ComponentRemove args) =>
        CancelToolAttempts(ent.Comp);

    private static int SamplesNeeded(MalfAiRuleComponent rule) => rule.Required == 1 ? 1 : 2;

    private void RecordSample(MalfAiRuleComponent rule, EntityUid apc, EntityUid engineer)
    {
        if (rule.Cured || !IsLiveLink(rule, apc))
            return;

        // The engineer holding the tool may not be the one who collected the logs.
        if (rule.PatchReady || rule.Samples.Count >= SamplesNeeded(rule))
        {
            _popup.PopupCursor(Loc.GetString(rule.PatchReady
                ? "malf-ai-investigation-confirmed"
                : "malf-ai-investigation-ready"), engineer);
            return;
        }

        if (!rule.Samples.Add(apc))
        {
            _popup.PopupCursor(Loc.GetString("malf-ai-investigation-duplicate"), engineer);
            return;
        }

        if (rule.Mask is { } mask && mask.Apc == apc && mask.Until > Timing.CurTime)
            rule.MaskedSample = true;

        _popup.PopupCursor(Loc.GetString(rule.Samples.Count < SamplesNeeded(rule)
            ? "malf-ai-investigation-sample"
            : "malf-ai-investigation-ready"), engineer);
    }

    private MalfAiRuleComponent? InvestigationRule<T>(Entity<T> ent, EntityUid user, EntityUid tool)
        where T : Component
    {
        if (GameTicker.RunLevel != GameRunLevel.InRound || !CanUseMultitool(ent.Owner, user, tool) ||
            !TryComp<T>(ent.Owner, out var current) || !ReferenceEquals(current, ent.Comp) ||
            !Transform(ent.Owner).Anchored || !TryComp<ApcPowerReceiverComponent>(ent.Owner, out var receiver) ||
            !_power.IsPoweredCalculate(receiver) || _stations.GetOwningStation(ent.Owner) is not { } station ||
            IsRemoving(station))
            return null;

        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out var uid, out var rule, out _))
        {
            if (rule.Station == station && !IsRemoving(uid) && !rule.Cured &&
                !rule.PatchReady && rule.Samples.Count >= SamplesNeeded(rule))
                return rule;
        }

        return null;
    }

    private void OnInvestigationVerb<T>(Entity<T> ent, ref GetVerbsEvent<AlternativeVerb> args) where T : Component
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool ||
            InvestigationRule(ent, user, tool) is not { } rule)
            return;

        var research = ent.Comp is ResearchConsoleComponent;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(research ? "malf-ai-investigation-analyze" : "malf-ai-investigation-fallback"),
            Act = () =>
            {
                if (!ReferenceEquals(rule, InvestigationRule(ent, user, tool)))
                    return;

                var seconds = research ? 8 : 16;
                if (rule.MaskedSample)
                {
                    seconds += 6;
                    _popup.PopupCursor(Loc.GetString("malf-ai-investigation-masked"), user);
                }
                StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, ent.Comp, rule,
                    new MalfAiInvestigationEvent()), TimeSpan.FromSeconds(seconds));
            },
        });
    }

    private void OnInvestigationComplete<T>(Entity<T> ent, ref MalfAiInvestigationEvent args) where T : Component
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) ||
            !ReferenceEquals(attempt.Rule, InvestigationRule(ent, args.User, attempt.Tool)))
            return;

        args.Handled = true;
        attempt.Rule.PatchReady = true;
        CancelInvestigations(attempt.Rule);
        _popup.PopupCursor(Loc.GetString("malf-ai-investigation-confirmed"), args.User);
        if (attempt.Rule.Brain is { } brain && TryActive(brain, out var current, out var role) &&
            current == attempt.Rule && role.Monitor && !role.Completed)
        {
            current.Window?.MarkDirty();
            _popup.PopupCursor(Loc.GetString("malf-ai-investigation-detected"), brain);
        }
    }

    private void ClearInvestigation(MalfAiRuleComponent rule)
    {
        rule.Samples.Clear();
        rule.MaskedSample = false;
        rule.PatchReady = false;
        CancelInvestigations(rule);
    }

    private void CancelInvestigations(MalfAiRuleComponent rule)
    {
        foreach (var attempt in _toolAttempts.Values)
        {
            if (attempt.Event is MalfAiInvestigationEvent && ReferenceEquals(attempt.Rule, rule))
                CancelToolAttempts(attempt.Marker);
        }
    }
}
