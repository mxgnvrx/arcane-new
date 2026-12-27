malf-ai-signal-start =
    Warning: an external return signal has locked onto compromised power nodes ({ $sectors }). { $count ->
        [one] An automated hostile unit is expected in { $seconds } s. Switch off the APC breaker or clear its link with a multitool.
       *[other] Up to { $count } automated hostile units are expected in { $seconds } s. Switch off APC breakers or clear links with a multitool.
    }
malf-ai-signal-update =
    External return signal incoming in { $seconds } s. { $count ->
        [one] Active lock: { $sectors }. Switch off the APC breaker to stop the drone.
       *[other] Active locks ({ $count }): { $sectors }. Each APC breaker switched off stops one drone.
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
malf-ai-signal-blocked = External return signal could not materialize at { $sectors }; no unoccupied floor tile was available.
malf-ai-signal-expired = External return signal faded. Remaining hostile drones powered down.
malf-ai-signal-examine = [color=red]An external return-signal lock is active on this APC ({ $seconds } s until arrival).[/color]
malf-ai-signal-examine-details = Switch off the main breaker or open the panel and clear the remote connection with a multitool to prevent this drone from arriving.
malf-ai-signal-examine-breaker = The remote connection is gone. Switch off the main breaker to prevent this drone from arriving.
malf-ai-signal-drone-examine = [color=orange]An external autonomous drone guided in by a compromised power node.[/color]
