using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Server.Silicons.StationAi;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Item;
using Content.Shared.Lock;
using Content.Shared.Power;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Verbs;
using Robust.Shared.Containers;

namespace Content.Arcane.Server.Silicons.MalfAi;

[RegisterComponent]
public sealed partial class MalfAiCureMonitorComponent : Component
{
    public MalfAiRuleComponent Rule = default!;
}

public sealed partial class MalfAiRuleSystem
{
    [Dependency] private StationAiFixerConsoleSystem _fixer = default!;

    private void InitializeCure()
    {
        SubscribeLocalEvent<StationAiFixerConsoleComponent, GetVerbsEvent<AlternativeVerb>>(OnCureVerb);
        SubscribeLocalEvent<StationAiFixerConsoleComponent, MalfAiCureEvent>(OnCure);
        SubscribeLocalEvent<MalfAiCureMonitorComponent, ComponentShutdown>(OnToolTargetShutdown);
        SubscribeLocalEvent<MalfAiCureMonitorComponent, EntRemovedFromContainerMessage>(OnCureCardRemoved);
        SubscribeLocalEvent<MalfAiCureMonitorComponent, PowerChangedEvent>(OnRecoveryPowerChanged);
        SubscribeLocalEvent<MalfAiCureMonitorComponent, LockToggledEvent>(OnCureLockChanged);
        SubscribeLocalEvent<MalfAiCureMonitorComponent, StationAiFixerConsoleMessage>(OnFixerAction,
            after: [typeof(StationAiFixerConsoleSystem)]);
    }

    private void OnCureCardRemoved(Entity<MalfAiCureMonitorComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (TryComp<StationAiFixerConsoleComponent>(ent.Owner, out var fixer) && args.Container.ID == fixer.StationAiHolderSlot)
            CancelToolAttempts(ent.Comp);
    }

    private void OnRecoveryPowerChanged<T>(Entity<T> ent, ref PowerChangedEvent args) where T : Component
    {
        if (!args.Powered)
            CancelToolAttempts(ent.Comp);
    }

    private void OnCureLockChanged(Entity<MalfAiCureMonitorComponent> ent, ref LockToggledEvent args)
    {
        if (args.Locked)
            CancelToolAttempts(ent.Comp);
    }

    private void OnFixerAction(Entity<MalfAiCureMonitorComponent> ent, ref StationAiFixerConsoleMessage args)
    {
        if (TryComp<StationAiFixerConsoleComponent>(ent.Owner, out var fixer) && _fixer.IsActionInProgress((ent.Owner, fixer)))
            CancelToolAttempts(ent.Comp);
    }

    private void ClearCure(MalfAiRuleComponent rule)
    {
        var monitors = AllEntityQuery<MalfAiCureMonitorComponent>();
        while (monitors.MoveNext(out var uid, out var monitor))
        {
            if (ReferenceEquals(monitor.Rule, rule) && !TerminatingOrDeleted(uid))
                RemComp<MalfAiCureMonitorComponent>(uid);
        }
    }

    private bool CanCure(Entity<StationAiFixerConsoleComponent> ent, EntityUid user, EntityUid tool,
        [NotNullWhen(true)] out MalfAiRuleComponent? rule)
    {
        rule = null;
        if (!CanUseMultitool(ent.Owner, user, tool) ||
            !TryComp<StationAiFixerConsoleComponent>(ent.Owner, out var current) || !ReferenceEquals(current, ent.Comp) ||
            TryComp<LockComponent>(ent.Owner, out var consoleLock) && consoleLock.Locked ||
            !TryComp<ApcPowerReceiverComponent>(ent.Owner, out var receiver) || !_power.IsPoweredCalculate(receiver) ||
            _fixer.IsActionInProgress(ent) || !_fixer.TryGetStationAiHolder(ent, out var card) ||
            IsRemoving(card.Value) || !HasComp<StationAiHolderComponent>(card.Value) || !HasComp<ItemComponent>(card.Value) ||
            !_fixer.TryGetTarget(ent, out var target) || target.Value != ent.Comp.ActionTarget)
            return false;

        var brain = target.Value;
        if (GameTicker.RunLevel != GameRunLevel.InRound || IsRemoving(brain) || !_mobs.IsAlive(brain) ||
            !_minds.TryGetMind(brain, out var mind, out var data) || IsRemoving(mind) || data.OwnedEntity != brain ||
            !_roles.MindHasRole<MalfAiRoleComponent>(mind, out var role))
            return false;

        // Moving to the card releases the active controller. The mind still owns the infection.
        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out var uid, out var active, out _))
        {
            if (active.Mind != mind || active.Role != role.Value.Owner || !active.PatchReady || active.Cured ||
                IsRemoving(uid) || IsRemoving(active.Station) || _stations.GetOwningStation(ent.Owner) != active.Station)
                continue;

            rule = active;
            return true;
        }

        return false;
    }

    private void OnCureVerb(Entity<StationAiFixerConsoleComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool || !CanCure(ent, user, tool, out _))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-cure"),
            Act = () =>
            {
                if (!CanCure(ent, user, tool, out var rule))
                    return;

                var monitor = EnsureComp<MalfAiCureMonitorComponent>(ent.Owner);
                monitor.Rule = rule;
                foreach (var attempt in _toolAttempts.Values)
                {
                    if (ReferenceEquals(attempt.Marker, monitor) &&
                        (attempt.Action == null || IsRunningAttempt(attempt.Action)))
                        return;
                }

                StartToolAttempt(user, new ToolAttempt(ent.Owner, tool, monitor, rule, new MalfAiCureEvent()),
                    RecoveryDuration);
            },
        });
    }

    private void OnCure(Entity<StationAiFixerConsoleComponent> ent, ref MalfAiCureEvent args)
    {
        if (!TryComp<MalfAiCureMonitorComponent>(ent.Owner, out var monitor) ||
            !TryFinishToolAttempt<MalfAiCureMonitorComponent>((ent.Owner, monitor), args, out var attempt) ||
            !CanCure(ent, args.User, attempt.Tool, out var rule) || !ReferenceEquals(rule, attempt.Rule))
            return;

        FinishCure(rule);
        if (!rule.Cured)
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("malf-ai-cure-complete"), ent.Owner, args.User);
    }
}
