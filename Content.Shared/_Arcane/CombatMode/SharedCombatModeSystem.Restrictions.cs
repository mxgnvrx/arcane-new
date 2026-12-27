using Robust.Shared.Network;

namespace Content.Shared.CombatMode;

public abstract partial class SharedCombatModeSystem
{
    [Dependency] private INetManager _netManager = default!;

    /// <summary>
    /// Adds or removes a source-owned restriction on the combat toggle and optionally combat mode.
    /// </summary>
    public void SetCombatToggleBlocked<T>(EntityUid uid, bool blocked, EntityUid? source = null, bool suppressCombatMode = true)
        where T : IComponent
    {
        // Clients receive the actual action state, not the potentially private sources for it.
        if (_netManager.IsClient || TerminatingOrDeleted(uid))
            return;

        var key = (typeof(T), source ?? uid);
        if (blocked)
        {
            var restriction = EnsureComp<CombatModeToggleBlockComponent>(uid);
            restriction.Blockers[key] = suppressCombatMode;
            if (TryComp<CombatModeComponent>(uid, out var combat))
                ApplyCombatToggleBlock(uid, combat);

            return;
        }

        if (!TryComp<CombatModeToggleBlockComponent>(uid, out var existing) || !existing.Blockers.Remove(key))
            return;

        if (existing.Blockers.Count != 0)
            return;

        var oldAction = existing.Action;
        var wasEnabled = existing.WasEnabled;
        RemComp<CombatModeToggleBlockComponent>(uid);

        if (oldAction is { } action && TryComp<CombatModeComponent>(uid, out var mode) && mode.CombatToggleActionEntity == action)
            _actionsSystem.SetEnabled(action, wasEnabled);
    }

    /// <summary>
    /// Whether an independent restriction currently blocks the combat toggle.
    /// </summary>
    public bool IsCombatToggleBlocked(EntityUid uid)
        => TryComp<CombatModeToggleBlockComponent>(uid, out var restriction) && restriction.Blockers.Count != 0;

    /// <summary>
    /// Whether an independent restriction requires the body to leave combat mode, rather than only disabling the action.
    /// </summary>
    public bool IsCombatModeSuppressed(EntityUid uid)
        => TryComp<CombatModeToggleBlockComponent>(uid, out var restriction) && restriction.Blockers.ContainsValue(true);

    private void ApplyCombatToggleBlock(EntityUid uid, CombatModeComponent combat)
    {
        if (!TryComp<CombatModeToggleBlockComponent>(uid, out var restriction) || restriction.Blockers.Count == 0)
            return;

        if (_actionsSystem.GetAction(combat.CombatToggleActionEntity, logError: false) is { } action)
        {
            if (restriction.Action != action.Owner)
            {
                restriction.Action = action.Owner;
                restriction.WasEnabled = action.Comp.Enabled;
            }

            _actionsSystem.SetEnabled(action.Owner, false);
        }

        if (restriction.Blockers.ContainsValue(true))
            SetInCombatMode(uid, false, combat);
    }
}
