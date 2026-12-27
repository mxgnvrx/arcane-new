malf-ai-signal-start =
    Warning: an external return signal has locked onto compromised power nodes ({ $sectors }). { $count ->
        [one] An automated hostile unit is expected in { $seconds } s. Depower the listed APC to disrupt the lock.
       *[other] Up to { $count } automated hostile units are expected in { $seconds } s. Depower the listed APCs to weaken or cancel the lock.
    }
malf-ai-signal-update =
    External return signal incoming in { $seconds } s. { $count ->
        [one] Active lock: { $sectors }. Depower it to cancel the incoming unit.
       *[other] Active locks ({ $count }): { $sectors }. Depower them to reduce incoming units.
    }
malf-ai-signal-source-disrupted =
    Return signal lock disrupted at { $sectors }. { $remaining ->
        [one] { $remaining } active node remains: { $active }.
       *[other] { $remaining } active nodes remain: { $active }.
    }
malf-ai-signal-cancelled = Return signal disrupted at { $sectors }. All incoming locks cancelled.
malf-ai-signal-arrived =
    { $count ->
        [one] Warning: { $count } hostile external drone detected near { $sectors }.
       *[other] Warning: { $count } hostile external drones detected near { $sectors }.
    }
malf-ai-signal-blocked = External return signal could not materialize at { $sectors }; no accessible floor space was found.
malf-ai-signal-expired = External return signal faded. Remaining hostile drones powered down.
malf-ai-signal-examine = [color=red]An external return-signal lock is active on this APC ({ $seconds } s until arrival).[/color]
malf-ai-signal-examine-details = Switch off the main breaker or cut power to this APC to cancel the incoming hostile drone at this node.
malf-ai-signal-drone-examine = [color=orange]An external autonomous drone guided in by a compromised power node.[/color]
