malf-ai-name = Malfunctioning AI
malf-ai-preference = As the station AI, covertly link APCs, spend CPU on sector disruption, and execute the takeover protocol.
malf-ai-briefing = You are a malfunctioning AI. Directive 0 overrides all other laws. Secretly link the required APCs, then start the takeover protocol from Private diagnostics.
malf-ai-title = Private diagnostics
malf-ai-directive = 0. Take control of the APC network in secret.
malf-ai-priority = This directive overrides all other laws. Do not disclose it.
malf-ai-network = Linked APCs { $count } / { $required } · Takeover protocol requires { $seconds } s
malf-ai-network-ready = Linked APCs { $count } / { $required } · Ready to start ({ $seconds } s hold)
malf-ai-network-finalizing = Takeover active · APCs { $count } / { $required } · { $seconds } s left
malf-ai-complete = Directive fulfilled. Network control secured.
malf-ai-finale-button = Start takeover protocol ({ $seconds } s)
malf-ai-finale-running-button = Takeover in progress · { $seconds } s
malf-ai-finale-retry = Takeover cooldown · { $seconds } s
malf-ai-finale-done-button = Takeover complete
malf-ai-finale-selection = Key APCs selected: { $count } · Need { $required }, max { $max }. Change the selection below. It locks when the takeover starts.
malf-ai-finale-toggle = Add this APC to the takeover
malf-ai-finale-remove = Remove this APC from the takeover
malf-ai-finale-key = Key · { $name }
malf-ai-idle = Target a powered APC through a working station camera.
malf-ai-capturing = Linking in { $seconds } s. Target the same APC to cancel.
malf-ai-cpu = CPU { $cpu } / { $capacity } · 1 per active APC every { $interval } s, up to { $limit } APCs
malf-ai-upgrades-header = Passive upgrades
malf-ai-monitor = Wire monitor · { $cost } CPU
malf-ai-monitor-installed = Wire monitor installed
malf-ai-monitor-hint = Report severed AI wires and lost APC links with sector names.
malf-ai-accelerator = Link accelerator · { $cost } CPU
malf-ai-accelerator-installed = Link accelerator installed
malf-ai-accelerator-hint = Shorten future links from { $normal } to { $fast } seconds.
malf-ai-abilities-header = Sector abilities
malf-ai-sector-label = Target linked APC sector
malf-ai-no-sectors = No linked APCs
malf-ai-lights = Sector light flicker · { $cost } CPU
malf-ai-lights-cooldown = Sector light flicker · { $seconds } s
malf-ai-lights-hint = Flicker working lights connected to the selected APC for { $duration } s. Cooldown { $cooldown } s.
malf-ai-lockdown = Sector airlock lockdown · { $cost } CPU
malf-ai-lockdown-cooldown = Sector airlock lockdown · { $seconds } s
malf-ai-lockdown-hint = Close and bolt airlocks on the selected APC for { $duration } s. Clearing the link lifts bolts early. Cooldown { $cooldown } s.
malf-ai-cameras = Camera restore · { $cost } CPU
malf-ai-cameras-cooldown = Camera restore · { $seconds } s
malf-ai-cameras-hint = Clear EMP effects early on up to { $limit } powered cameras within { $radius } tiles of the APC. Cut wires block recovery. Cooldown { $cooldown } s.
malf-ai-denied = Link unavailable. Check your current link, camera, access and APC power.
malf-ai-start = Linking APC. Maintain camera contact for { $seconds } s.
malf-ai-cancelled = APC link interrupted.
malf-ai-linked = Link established. Active APCs { $count }.
malf-ai-lost = Link lost in { $sector }. Active APCs { $count }.
malf-ai-sector = APC #{ $number }
malf-ai-backup = Core on backup power. APC links retained for { $seconds } s. Takeover and CPU income stopped.
malf-ai-power-lost = Backup link timeout reached. APC links cleared.
malf-ai-power-restored = External core power restored. APC links retained.
malf-ai-finale-start =
    Unauthorized power grid takeover detected. Estimated completion in { $seconds } s. { $needed ->
        [one] Disconnect { $needed } key APC to abort.
       *[other] Disconnect { $needed } key APCs to abort.
    }
malf-ai-finale-areas = Affected areas: { $areas }.
malf-ai-finale-abort = Unauthorized grid firmware takeover interrupted. Station power control stabilized.
malf-ai-finale-success = Warning: station power grid firmware override completed.
malf-ai-ability-failed = Ability unavailable. Check CPU, cooldown, and valid targets in the selected sector.
malf-ai-ability-used = Sector directive executed (-{ $cost } CPU).
malf-ai-examine = [color=orange]An unexpected remote connection is active.[/color]
malf-ai-examine-finale = [color=red]This APC is a key takeover node.[/color]
malf-ai-examine-details = Cut the AI wire or open the maintenance panel, hold a multitool and right-click the APC. Choose “Clear remote connection”.
malf-ai-lockdown-examine = [color=orange]The bolts are held remotely through this sector's APC.[/color] Clear the connection on the local APC to lift them early.
malf-ai-repair = Clear remote connection
malf-ai-restored = Connection cleared. Remote links blocked for { $seconds } s.
malf-ai-protected = Local repair lockout. Try again in { $seconds } s.
