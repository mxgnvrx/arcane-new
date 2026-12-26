using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Verbs;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private ActionBlockerSystem _diagnosticBlocker = default!;
    [Dependency] private SharedDoAfterSystem _diagnosticDoAfter = default!;

    private static readonly TimeSpan DiagnosticDuration = TimeSpan.FromSeconds(4);

    private readonly Dictionary<int, DiagnosticAttempt> _diagnosticAttempts = new();
    private int _diagnosticToken;

    private void InitializeDiagnostics()
    {
        SubscribeLocalEvent<MalfAiInterferenceComponent, ExaminedEvent>(OnDiagnosticExamine);
        SubscribeLocalEvent<MalfAiInterferenceComponent, GetVerbsEvent<AlternativeVerb>>(OnDiagnosticVerb);
        SubscribeLocalEvent<MalfAiInterferenceComponent, MalfAiDiagnosticEvent>(OnDiagnosticComplete);
        SubscribeLocalEvent<MalfAiInterferenceComponent, ComponentShutdown>(OnDiagnosticInterferenceShutdown);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnDiagnosticRoundRestart);
    }

    private void OnDiagnosticExamine(Entity<MalfAiInterferenceComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryGetInterferenceRule(ent, out _))
            return;

        args.PushMessage(FormattedMessage.FromMarkupPermissive(Loc.GetString("malf-ai-interference-examine")));
    }

    private void OnDiagnosticVerb(Entity<MalfAiInterferenceComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool ||
            !CanDiagnose(ent.Owner, user, tool, out _, out _))
            return;

        var target = ent.Owner;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-diagnose"),
            Act = () => TryStartDiagnostic(target, user, tool),
        });
    }

    private void TryStartDiagnostic(EntityUid target, EntityUid user, EntityUid tool)
    {
        if (!CanDiagnose(target, user, tool, out _, out var interference) || HasRunningDiagnostic(user))
            return;

        if (++_diagnosticToken == 0)
            _diagnosticToken = 1;

        var token = _diagnosticToken;
        var attempt = new DiagnosticAttempt(user, target, interference, interference.Module, null);
        _diagnosticAttempts[token] = attempt;

        var started = _tools.UseTool(tool, user, target, DiagnosticDuration, [Pulsing],
            new MalfAiDiagnosticEvent(token), out var doAfterId);

        if (!_diagnosticAttempts.TryGetValue(token, out var pending))
            return;

        if (started && doAfterId is { } id && _diagnosticDoAfter.IsRunning(id))
            _diagnosticAttempts[token] = pending with { DoAfterId = id };
        else
            _diagnosticAttempts.Remove(token);
    }

    private void OnDiagnosticComplete(Entity<MalfAiInterferenceComponent> ent, ref MalfAiDiagnosticEvent args)
    {
        var tracked = _diagnosticAttempts.Remove(args.Token, out var attempt);
        if (args.Cancelled || args.Handled || !tracked)
            return;

        if (attempt.User != args.User ||
            attempt.Target != ent.Owner ||
            !ReferenceEquals(attempt.Interference, ent.Comp) ||
            attempt.Module != ent.Comp.Module ||
            args.Used is not { } tool ||
            !CanDiagnose(ent.Owner, args.User, tool, out var rule, out var current) ||
            !ReferenceEquals(current, ent.Comp) ||
            !TryGetDiagnosticResultKey(attempt.Module, out var resultKey))
            return;

        EndInterference(rule, ent.Owner);
        if (TryComp<MalfAiInterferenceComponent>(ent.Owner, out var remaining) && ReferenceEquals(remaining, ent.Comp))
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString(resultKey), ent.Owner, args.User);
    }

    private void OnDiagnosticInterferenceShutdown(Entity<MalfAiInterferenceComponent> ent, ref ComponentShutdown args)
    {
        if (_diagnosticAttempts.Count == 0)
            return;

        List<(int Token, DoAfterId? DoAfterId)>? matched = null;
        foreach (var (token, attempt) in _diagnosticAttempts)
        {
            if (attempt.Target != ent.Owner && !ReferenceEquals(attempt.Interference, ent.Comp))
                continue;

            matched ??= [];
            matched.Add((token, attempt.DoAfterId));
        }

        if (matched == null)
            return;

        foreach (var (token, _) in matched)
            _diagnosticAttempts.Remove(token);

        if (EntityManager.ShuttingDown)
            return;

        foreach (var (_, doAfterId) in matched)
        {
            if (doAfterId is { } id && !IsRemoving(id.Uid) && _diagnosticDoAfter.IsRunning(id))
                _diagnosticDoAfter.Cancel(id);
        }
    }

    private void OnDiagnosticRoundRestart(RoundRestartCleanupEvent args)
    {
        _diagnosticAttempts.Clear();
        _diagnosticToken = 0;
    }

    private bool CanDiagnose(
        EntityUid target,
        EntityUid user,
        EntityUid tool,
        [NotNullWhen(true)] out MalfAiRuleComponent? rule,
        [NotNullWhen(true)] out MalfAiInterferenceComponent? interference)
    {
        rule = null;
        interference = null;

        if (user == target || tool == user || tool == target ||
            IsRemoving(target) || Paused(target) ||
            IsRemoving(user) || Paused(user) ||
            IsRemoving(tool) || Paused(tool))
            return false;

        if (!TryComp<MalfAiInterferenceComponent>(target, out var comp) ||
            !TryGetInterferenceRule((target, comp), out var activeRule))
            return false;

        if (!_hands.IsHolding(user, tool) ||
            !_interaction.TryGetUsedEntity(user, out var activeTool) ||
            activeTool != tool ||
            !_tools.HasQuality(tool, Pulsing) ||
            !_diagnosticBlocker.CanInteract(user, target) ||
            !_interaction.InRangeAndAccessible(user, target))
            return false;

        rule = activeRule;
        interference = comp;
        return true;
    }

    private bool TryGetInterferenceRule(
        Entity<MalfAiInterferenceComponent> ent,
        [NotNullWhen(true)] out MalfAiRuleComponent? activeRule)
    {
        activeRule = null;
        if (IsRemoving(ent.Owner) || Paused(ent.Owner) || HasComp<ApcComponent>(ent.Owner) ||
            !TryGetDiagnosticResultKey(ent.Comp.Module, out _))
            return false;

        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var rule, out _))
        {
            if (!rule.Interference.TryGetValue(ent.Owner, out var effect) ||
                !ReferenceEquals(effect, ent.Comp) ||
                !InterferenceActive(rule, ent.Owner, effect))
                continue;

            activeRule = rule;
            return true;
        }

        return false;
    }

    private bool HasRunningDiagnostic(EntityUid user)
    {
        List<int>? stale = null;
        var active = false;

        foreach (var (token, attempt) in _diagnosticAttempts)
        {
            if (IsRemoving(attempt.User) ||
                IsRemoving(attempt.Target) ||
                attempt.Interference.Deleted ||
                attempt.DoAfterId is not { } id ||
                !_diagnosticDoAfter.IsRunning(id))
            {
                stale ??= [];
                stale.Add(token);
                continue;
            }

            if (attempt.User == user)
                active = true;
        }

        if (stale != null)
        {
            foreach (var token in stale)
                _diagnosticAttempts.Remove(token);
        }

        return active;
    }

    private static bool TryGetDiagnosticResultKey(MalfAiModule module, [NotNullWhen(true)] out string? key)
    {
        key = module switch
        {
            MalfAiModule.Scout => "malf-ai-diagnose-scout",
            MalfAiModule.Sensor => "malf-ai-diagnose-sensor",
            MalfAiModule.Overload => "malf-ai-diagnose-overload",
            _ => null,
        };

        return key != null;
    }

    private readonly record struct DiagnosticAttempt(
        EntityUid User,
        EntityUid Target,
        MalfAiInterferenceComponent Interference,
        MalfAiModule Module,
        DoAfterId? DoAfterId);
}
