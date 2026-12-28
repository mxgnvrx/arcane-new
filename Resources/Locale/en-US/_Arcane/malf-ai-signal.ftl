malf-ai-signal-start = Hostile force incoming. Active landing beacons: { $count } ({ $sectors }). First wave in { $seconds } s. Disable the marked APC links or neutralize the AI to stop further arrivals.
malf-ai-signal-update = Next hostile wave in { $seconds } s. Active beacons: { $count } ({ $sectors }). Clear their links to prevent further landings.
malf-ai-signal-source-disrupted =
    Return signal lock disrupted at { $sectors }. { $remaining ->
        [one] { $remaining } active node remains: { $active }.
       *[other] { $remaining } active nodes remain: { $active }.
    }
malf-ai-signal-cancelled = Return signal disrupted at { $sectors }. All active landing beacons have been disabled.
malf-ai-signal-arrived = Hostile units landed near { $sectors }. New units detected: { $count }. Further arrivals remain possible while landing beacons are active.
malf-ai-signal-blocked = No landing tile was available near { $sectors }. Clear the beacons; the attackers may try again.
malf-ai-signal-expired = External targeting signal stopped. Units already on station may remain hostile.
malf-ai-signal-examine = [color=red]Hostile landing beacon active on this APC. Next wave in { $seconds } s.[/color]
malf-ai-signal-examine-details = Switch off the main breaker immediately, or clear the remote link with a multitool on the open panel to retain a log. Disabling this beacon stops further landings here.
malf-ai-signal-examine-breaker = Disable this beacon with the main breaker or a multitool. { malf-ai-crisis-examine-local } Already arrived units must still be dealt with.
malf-ai-signal-drone-examine = [color=orange]An external autonomous drone guided in by a compromised power node.[/color]

malf-ai-signal-stopped = Further hostile landings have stopped. Units already on station may remain hostile.
