malf-ai-signal-start = Incoming hostile landing force. Active targeting beacons: { $count } ({ $sectors }). Time to impact: { $seconds } s. Disable every marked APC or clear its remote link with a multitool; surviving beacons will trip their circuits even if no unit can land.
malf-ai-signal-update = Impact in { $seconds } s. Active beacons: { $count } ({ $sectors }). Disable every marked APC to stop the landing and protect the circuits.
malf-ai-signal-source-disrupted =
    Return signal lock disrupted at { $sectors }. { $remaining ->
        [one] { $remaining } active node remains: { $active }.
       *[other] { $remaining } active nodes remain: { $active }.
    }
malf-ai-signal-cancelled = Return signal disrupted at { $sectors }. All incoming locks cancelled.
malf-ai-signal-arrived = Hostile force landed near { $sectors }. Units detected: { $count }. Restore the affected APCs and prepare for evacuation.
malf-ai-signal-blocked = No landing tile was available near { $sectors }. The signal still tripped the local circuits; inspect the APCs.
malf-ai-signal-expired = External return signal faded. Remaining hostile drones powered down.
malf-ai-signal-examine = [color=red]Hostile landing beacon active on this APC. { $seconds } s until impact and grid failure.[/color]
malf-ai-signal-examine-details = Switch off the main breaker or open the panel and clear the remote link with a multitool. Disabling every beacon prevents the cascade.
malf-ai-signal-examine-breaker = Disable this beacon with the main breaker or a multitool. { malf-ai-crisis-examine-local } Disabling every beacon prevents the cascade.
malf-ai-signal-drone-examine = [color=orange]An external autonomous drone guided in by a compromised power node.[/color]
