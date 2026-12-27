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
    private static readonly TimeSpan SignalDiagnosticDuration = TimeSpan.FromSeconds(2);

    private readonly Dictionary<EntityUid, ToolAttempt> _toolAttempts = new();
    private int _diagnosticToken;

    private void InitializeDiagnostics()
    {
        SubscribeLocalEvent<MalfAiInterferenceComponent, ExaminedEvent>(OnDiagnosticExamine);
        SubscribeLocalEvent<MalfAiInterferenceComponent, GetVerbsEvent<AlternativeVerb>>(OnDiagnosticVerb);
        SubscribeLocalEvent<MalfAiInterferenceComponent, MalfAiDiagnosticEvent>(OnDiagnosticComplete);
        SubscribeLocalEvent<MalfAiInterferenceComponent, ComponentShutdown>(OnToolTargetShutdown);
        SubscribeLocalEvent<MalfAiDecoyComponent, GetVerbsEvent<AlternativeVerb>>(OnDiagnosticVerb);
        SubscribeLocalEvent<MalfAiDecoyComponent, MalfAiDiagnosticEvent>(OnDiagnosticComplete);
        SubscribeLocalEvent<MalfAiDecoyComponent, ComponentShutdown>(OnToolTargetShutdown);
        SubscribeLocalEvent<MalfAiSpoofComponent, GetVerbsEvent<AlternativeVerb>>(OnDiagnosticVerb);
        SubscribeLocalEvent<MalfAiSpoofComponent, MalfAiDiagnosticEvent>(OnDiagnosticComplete);
        SubscribeLocalEvent<MalfAiSpoofComponent, ComponentShutdown>(OnToolTargetShutdown);
        SubscribeLocalEvent<ActiveDoAfterComponent, ComponentShutdown>(OnToolUserIdle);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnDiagnosticRoundRestart);
    }

    private void OnDiagnosticExamine(Entity<MalfAiInterferenceComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryGetDiagnostic(ent, out _))
            return;

        args.PushMessage(FormattedMessage.FromMarkupPermissive(Loc.GetString("malf-ai-interference-examine")));
    }

    private void OnDiagnosticVerb<T>(Entity<T> ent, ref GetVerbsEvent<AlternativeVerb> args) where T : Component
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool ||
            !CanUseMultitool(ent.Owner, user, tool) || !TryGetDiagnostic(ent, out var diagnostic))
            return;

        // A single verb checks one signal at a time, starting with the visible load.
        if (ent.Comp is MalfAiSpoofComponent && TryComp<MalfAiDecoyComponent>(ent.Owner, out var decoy) &&
            TryGetDiagnostic<MalfAiDecoyComponent>((ent.Owner, decoy), out _))
            return;

        var signal = ent.Comp is MalfAiDecoyComponent or MalfAiSpoofComponent;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(signal ? "malf-ai-verify-signal" : "malf-ai-diagnose"),
            Act = () =>
            {
                if (!CanUseMultitool(ent.Owner, user, tool) || !TryGetDiagnostic(ent, out var current) ||
                    current != diagnostic)
                    return;

                StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, ent.Comp, diagnostic.Rule,
                    new MalfAiDiagnosticEvent(++_diagnosticToken), diagnostic), signal ? SignalDiagnosticDuration : DiagnosticDuration);
            },
        });
    }

    private void OnDiagnosticComplete<T>(Entity<T> ent, ref MalfAiDiagnosticEvent args) where T : Component
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) ||
            !CanUseMultitool(ent.Owner, args.User, attempt.Tool) ||
            !TryGetDiagnostic(ent, out var current) || current != attempt.Diagnostic)
            return;

        var result = current.Module switch
        {
            MalfAiModule.Scout => "malf-ai-diagnose-scout",
            MalfAiModule.Sensor => "malf-ai-diagnose-sensor",
            MalfAiModule.Overload => "malf-ai-diagnose-overload",
            MalfAiModule.Decoy => "malf-ai-decoy-cleared",
            MalfAiModule.Spoof => "malf-ai-spoof-cleared",
            _ => null,
        };
        if (result == null)
            return;

        switch (ent.Comp)
        {
            case MalfAiDecoyComponent:
                EndDecoy(current.Rule);
                break;
            case MalfAiSpoofComponent:
                EndSpoof(current.Rule);
                break;
            default:
                EndInterference(current.Rule, ent.Owner);
                break;
        }

        if (TryComp<T>(ent.Owner, out var remaining) && ReferenceEquals(remaining, ent.Comp))
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString(result), ent.Owner, args.User);
    }

    private bool TryGetDiagnostic<T>(Entity<T> ent, out DiagnosticEffect diagnostic) where T : Component
    {
        diagnostic = default;
        if (IsRemoving(ent.Owner) || Paused(ent.Owner) || !TryComp<T>(ent.Owner, out var current) ||
            !ReferenceEquals(current, ent.Comp))
            return false;

        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var rule, out _))
        {
            if (ent.Comp is MalfAiInterferenceComponent effect)
            {
                if (HasComp<ApcComponent>(ent.Owner) ||
                    effect.Module is not (MalfAiModule.Scout or MalfAiModule.Sensor or MalfAiModule.Overload) ||
                    !rule.Interference.TryGetValue(ent.Owner, out var active) || !ReferenceEquals(active, effect) ||
                    !InterferenceActive(rule, ent.Owner, effect))
                    continue;

                diagnostic = new(rule, effect.Module, effect.Apc, effect.Until);
                return true;
            }

            var spoof = ent.Comp is MalfAiSpoofComponent;
            var signal = spoof ? rule.Spoof : rule.Decoy;
            if (signal is not { } lure || lure.Target != ent.Owner || Timing.CurTime >= lure.Until ||
                !CanLure(rule, ent.Owner, spoof) || !rule.Links.ContainsKey(lure.Source) ||
                !HasComp<MalfAiLinkedComponent>(lure.Source) || !Online(rule, lure.Source))
                continue;

            diagnostic = new(rule, spoof ? MalfAiModule.Spoof : MalfAiModule.Decoy, lure.Source, lure.Until);
            return true;
        }

        return false;
    }

    private bool CanUseMultitool(EntityUid target, EntityUid user, EntityUid tool) =>
        user != target && tool != user && tool != target &&
        !IsRemoving(target) && !Paused(target) && !IsRemoving(user) && !Paused(user) &&
        !IsRemoving(tool) && !Paused(tool) &&
        _hands.TryGetActiveItem(user, out var active) && active == tool &&
        _interaction.TryGetUsedEntity(user, out var used) && used == tool &&
        _tools.HasQuality(tool, Pulsing) && _diagnosticBlocker.CanInteract(user, target) &&
        _interaction.InRangeAndAccessible(user, target);

    private void StartToolAttempt(EntityUid user, ToolAttempt attempt, TimeSpan duration)
    {
        if (_toolAttempts.TryGetValue(user, out var previous) &&
            (previous.Action == null || IsRunningAttempt(previous.Action)))
            return;

        // UseTool can dispatch the wrapped event synchronously for instant actions.
        _toolAttempts[user] = attempt;
        var started = _tools.UseTool(attempt.Tool, user, attempt.Target, duration, [Pulsing], attempt.Event, out var id);
        if (!started || id is not { } actionId || !TryComp<DoAfterComponent>(user, out var actions) ||
            !_diagnosticDoAfter.TryGetDoAfter(actions, actionId.Index, out var action))
        {
            if (ReferenceEquals(_toolAttempts.GetValueOrDefault(user), attempt))
                _toolAttempts.Remove(user);
            return;
        }

        if (ReferenceEquals(_toolAttempts.GetValueOrDefault(user), attempt))
            attempt.Action = action;
        else
            _diagnosticDoAfter.Cancel(actionId);
    }

    private bool TryFinishToolAttempt<T>(Entity<T> ent, DoAfterEvent ev,
        [NotNullWhen(true)] out ToolAttempt? attempt) where T : Component
    {
        if (!_toolAttempts.TryGetValue(ev.User, out attempt) ||
            !ReferenceEquals(attempt.Event, ev) || !ReferenceEquals(attempt.Marker, ent.Comp) ||
            attempt.Target != ent.Owner || ev.Target != ent.Owner || ev.Used != attempt.Tool ||
            attempt.Action is { } action && (!ReferenceEquals(action, ev.DoAfter) || !action.Completed && !action.Cancelled))
            return false;

        _toolAttempts.Remove(ev.User);
        if (!ev.Handled && (ent.Comp is MalfAiBorgLinkComponent || attempt.Diagnostic?.Module == MalfAiModule.Scout) &&
            !IsRemoving(ev.User) && !Paused(ev.User) && !IsRemoving(ent.Owner) && !Paused(ent.Owner) &&
            !_interaction.InRangeUnobstructed(ev.User, ent.Owner))
        {
            _popup.PopupCursor(Loc.GetString("malf-ai-diagnostic-out-of-range"), ev.User);
            return false;
        }

        return !ev.Cancelled && !ev.Handled;
    }

    private bool IsRunningAttempt(DoAfter action) =>
        !action.Cancelled && !action.Completed && TryComp<DoAfterComponent>(action.Id.Uid, out var actions) &&
        _diagnosticDoAfter.TryGetDoAfter(actions, action.Id.Index, out var current) && ReferenceEquals(action, current);

    private void OnToolTargetShutdown<T>(Entity<T> ent, ref ComponentShutdown args) where T : Component =>
        CancelToolAttempts(ent.Comp);

    // Deleting the user or the tool can bypass the wrapped completion event.
    private void OnToolUserIdle(Entity<ActiveDoAfterComponent> ent, ref ComponentShutdown args) =>
        _toolAttempts.Remove(ent.Owner);

    private void OnDiagnosticRoundRestart(RoundRestartCleanupEvent args)
    {
        CancelToolAttempts(null);
        OnSignalRoundRestart(args);
    }

    private void CancelToolAttempts(Component? marker)
    {
        List<DoAfter>? cancelled = null;
        foreach (var (user, attempt) in _toolAttempts)
        {
            if (marker != null && !ReferenceEquals(attempt.Marker, marker))
                continue;

            _toolAttempts.Remove(user);
            if (attempt.Action is { } action)
                (cancelled ??= []).Add(action);
        }

        // Cancel dispatches completion immediately, including to other markers on the same APC.
        if (cancelled == null || EntityManager.ShuttingDown)
            return;

        foreach (var action in cancelled)
        {
            if (!IsRemoving(action.Id.Uid) && IsRunningAttempt(action))
                _diagnosticDoAfter.Cancel(action.Id);
        }
    }

    private readonly record struct DiagnosticEffect(MalfAiRuleComponent Rule, MalfAiModule Module,
        EntityUid Source, TimeSpan Until);

    private sealed record ToolAttempt(EntityUid Target, EntityUid Tool, Component Marker, MalfAiRuleComponent Rule,
        DoAfterEvent Event, DiagnosticEffect? Diagnostic = null)
    {
        public DoAfter? Action;
    }
}
