malf-ai-name = Malfunctioning AI
malf-ai-preference = As the station AI, secretly link APCs, disrupt sectors and take over the grid or transmit stolen data.
malf-ai-briefing = You are a malfunctioning AI. Directive 0 overrides other laws. Keep it secret. Open Private diagnostics, confirm a specialization, then use Link APC in camera view. Choose a takeover or data transmission in Finale. The first launch alerts the crew and locks the route. Prepare spare links first. Use the help button for the guide.
malf-ai-title = Private diagnostics
malf-ai-directive = 0. Take over the power grid or transmit stolen data.
malf-ai-priority = This directive overrides all other laws. Do not disclose it.
malf-ai-spec-header = Choose specialization
malf-ai-spec-intro = Choose a specialization for the round. Then use Link APC on a powered controller in camera view. Linked APCs earn CPU. Open the guide with the help button.
malf-ai-spec-stealth-name = Stealth
malf-ai-spec-stealth-summary =
    + Power monitors show extra load only while at least 4 linked APCs are unmasked.
    - CPU income every 20 s instead of 15 s.
malf-ai-spec-expansion-name = Expansion
malf-ai-spec-expansion-summary =
    + Linking takes 12 s (7 s accelerated) instead of 15 s (9 s).
    - Extra load appears on power monitors starting at the 1st linked APC instead of the 2nd.
malf-ai-spec-control-name = Control
malf-ai-spec-control-summary =
    + All sector abilities have 20% shorter cooldowns.
    - Linking takes 18 s (11 s accelerated) instead of 15 s (9 s).
malf-ai-spec-confirm-idle = Select a specialization above, then confirm. You cannot change it later.
malf-ai-spec-confirm-hint = Selected: { $spec }. Confirming locks this specialization for the round.
malf-ai-spec-confirm-button-idle = Confirm permanent choice
malf-ai-spec-confirm-button = Confirm { $spec } (permanent)
malf-ai-spec-confirm-pending = Confirming { $spec }...
malf-ai-spec-active = Specialization: { $spec }
malf-ai-spec-stealth-active = Extra load at 4+ unmasked links · CPU every { $interval } s.
malf-ai-spec-stealth-active-protocol = Extra load at 4+ unmasked links · CPU every { $interval } s · Mask { $duration } s, cooldown { $cooldown } s.
malf-ai-spec-expansion-active = Linking { $normal } s ({ $fast } s accelerated) · Extra load from 1st linked APC.
malf-ai-spec-expansion-active-protocol = Linking { $normal } s ({ $fast } s accelerated) · CPU every { $interval } s · Extra load from 1st linked APC.
malf-ai-spec-control-active = All sector abilities have 20% shorter cooldowns. Lights { $lights } s, lockdown { $lockdown } s, cameras { $cameras } s. Linking { $normal } s ({ $fast } s accelerated).
malf-ai-spec-control-active-protocol = Other sector abilities have 20% shorter cooldowns (lights { $lights } s, cameras { $cameras } s). Lockdown { $lockdownDuration } s, cooldown { $lockdown } s. Linking { $normal } s ({ $fast } s accelerated).
malf-ai-network = Key APCs { $count } / { $required } · Takeover hold { $seconds } s
malf-ai-network-ready = Key APCs { $count } / { $required } · Takeover ready ({ $seconds } s)
malf-ai-network-finalizing = Takeover active · APCs { $count } / { $required } · { $seconds } s left
malf-ai-complete = Directive fulfilled. Network control secured.
malf-ai-finale-button = Start takeover protocol ({ $seconds } s)
malf-ai-finale-running-button = Takeover in progress · { $seconds } s
malf-ai-finale-retry = Takeover cooldown · { $seconds } s
malf-ai-finale-done-button = Takeover complete
malf-ai-finale-selection = Key APCs selected: { $count } · Need { $required }, max { $max }. You can change the selection until a finale starts.
malf-ai-finale-toggle = Select this APC as a key
malf-ai-finale-remove = Remove this APC from key APCs
malf-ai-finale-key = Key · { $name }
malf-ai-sector-masked = Masked · { $name }
malf-ai-idle = Link APCs in camera view. Choose key APCs in Finale.
malf-ai-capturing = Linking in { $seconds } s. Target the same APC to cancel.
malf-ai-cpu = CPU { $cpu } / { $capacity } · Linked APCs: { $links }. Up to { $limit } APCs earn 1 CPU each every { $interval } s. Masking or collecting data pauses that APC’s income.
malf-ai-upgrades-header = Passive upgrades
malf-ai-monitor = Wire monitor · { $cost } CPU
malf-ai-monitor-installed = Wire monitor installed
malf-ai-monitor-hint = Reports cut AI wires, lost APC links by sector and completion of the crew’s recovery patch.
malf-ai-accelerator = Link accelerator · { $cost } CPU
malf-ai-accelerator-installed = Link accelerator installed
malf-ai-accelerator-hint = Shorten future links from { $normal } to { $fast } seconds.
malf-ai-accelerator-locked = Link accelerator · { $cost } CPU · { $count } / { $required } APCs
malf-ai-accelerator-hint-unlock =
    Shorten future links from { $normal } to { $fast } seconds. { $required ->
        [one] Requires { $required } active APC to buy; permanent once installed.
       *[other] Requires { $required } active APCs to buy; permanent once installed.
    }
malf-ai-protocol-stealth-name = Stealth protocol
malf-ai-protocol-expansion-name = Expansion protocol
malf-ai-protocol-control-name = Control protocol
malf-ai-protocol = { $protocol } · { $cost } CPU (permanent)
malf-ai-protocol-locked = { $protocol } · { $cost } CPU · { $count } / { $required } APCs
malf-ai-protocol-installed = { $protocol } installed
malf-ai-protocol-stealth-hint =
    Optional permanent upgrade for Stealth.
    + Cost per use drops from { $costBefore } to { $costAfter } CPU.
    + Mask link cooldown decreases from { $cooldownBefore } s to { $cooldownAfter } s.
    - Mask link duration decreases from { $durationBefore } s to { $durationAfter } s.
    Unavailable while linking, when a finale is active or complete, or while Mask link is active or on cooldown.
malf-ai-protocol-stealth-hint-unlock =
    Optional permanent upgrade for Stealth.
    + Cost per use drops from { $costBefore } to { $costAfter } CPU.
    + Mask link cooldown decreases from { $cooldownBefore } s to { $cooldownAfter } s.
    - Mask link duration decreases from { $durationBefore } s to { $durationAfter } s.
    { $required ->
        [one] Requires { $required } active APC to buy.
       *[other] Requires { $required } active APCs to buy.
    } Unavailable while linking, when a finale is active or complete, or while Mask link is active or on cooldown.
malf-ai-protocol-stealth-installed-hint = Installed (permanent). Cost per use: { $cost } CPU. Mask link now lasts { $duration } s with a { $cooldown } s cooldown.
malf-ai-protocol-expansion-hint =
    Optional permanent upgrade for Expansion.
    + Linking shortens from { $normalBefore } s ({ $fastBefore } s accelerated) to { $normalAfter } s ({ $fastAfter } s accelerated).
    - CPU income interval increases from { $intervalBefore } s to { $intervalAfter } s.
    Unavailable while linking, or when a finale is active or complete.
malf-ai-protocol-expansion-hint-unlock =
    Optional permanent upgrade for Expansion.
    + Linking shortens from { $normalBefore } s ({ $fastBefore } s accelerated) to { $normalAfter } s ({ $fastAfter } s accelerated).
    - CPU income interval increases from { $intervalBefore } s to { $intervalAfter } s.
    { $required ->
        [one] Requires { $required } active APC to buy.
       *[other] Requires { $required } active APCs to buy.
    } Unavailable while linking, or when a finale is active or complete.
malf-ai-protocol-expansion-installed-hint = Installed (permanent). Linking now takes { $normal } s ({ $fast } s accelerated), and CPU income ticks every { $interval } s.
malf-ai-protocol-control-hint =
    Optional permanent upgrade for Control.
    + Cost per use drops from { $costBefore } to { $costAfter } CPU.
    + Sector airlock lockdown cooldown decreases from { $cooldownBefore } s to { $cooldownAfter } s (other abilities unchanged).
    - Sector airlock lockdown duration decreases from { $durationBefore } s to { $durationAfter } s.
    Unavailable while linking, when a finale is active or complete, or while Sector airlock lockdown is active or on cooldown.
malf-ai-protocol-control-hint-unlock =
    Optional permanent upgrade for Control.
    + Cost per use drops from { $costBefore } to { $costAfter } CPU.
    + Sector airlock lockdown cooldown decreases from { $cooldownBefore } s to { $cooldownAfter } s (other abilities unchanged).
    - Sector airlock lockdown duration decreases from { $durationBefore } s to { $durationAfter } s.
    { $required ->
        [one] Requires { $required } active APC to buy.
       *[other] Requires { $required } active APCs to buy.
    } Unavailable while linking, when a finale is active or complete, or while Sector airlock lockdown is active or on cooldown.
malf-ai-protocol-control-installed-hint = Installed (permanent). Cost per use: { $cost } CPU. Sector airlock lockdown now lasts { $duration } s with a { $cooldown } s cooldown. Other sector abilities are unchanged.
malf-ai-abilities-header = Sector abilities
malf-ai-sector-label = Target APC
malf-ai-no-sectors = No linked APCs
malf-ai-lights = Sector light flicker · { $cost } CPU
malf-ai-lights-cooldown = Sector light flicker · { $seconds } s
malf-ai-lights-hint = Flicker lit lamps on the selected APC for up to { $duration } s. Emergency lights are unaffected. Cooldown { $cooldown } s.
malf-ai-lockdown = Sector airlock lockdown · { $cost } CPU
malf-ai-lockdown-cooldown = Sector airlock lockdown · { $seconds } s
malf-ai-lockdown-hint = Close and bolt airlocks on the selected APC for { $duration } s. Clearing the link lifts bolts early. Cooldown { $cooldown } s.
malf-ai-lockdown-locked = Sector airlock lockdown · { $cost } CPU · { $count } / { $required } APCs
malf-ai-lockdown-hint-unlock =
    Close and bolt airlocks on the selected APC for { $duration } s. Clearing the link lifts bolts early. { $required ->
        [one] Requires { $required } active APC.
       *[other] Requires { $required } active APCs.
    } Cooldown { $cooldown } s.
malf-ai-cameras = Camera restore · { $cost } CPU
malf-ai-cameras-cooldown = Camera restore · { $seconds } s
malf-ai-cameras-hint = Clear EMP effects early on up to { $limit } powered cameras within { $radius } tiles of the APC. Cut wires block recovery. Cooldown { $cooldown } s.
malf-ai-decoy = False load · { $cost } CPU
malf-ai-decoy-cooldown = False load · { $seconds } s
malf-ai-decoy-hint = For { $duration } s, the console shows +2500 W on a random online, unlinked APC on this grid, preferably in another area. It looks linked from afar. Close inspection reveals the fake. Only you get its number. Cooldown { $cooldown } s. Only one decoy at a time.
malf-ai-mask = Mask link · { $cost } CPU
malf-ai-mask-cooldown = Mask link · { $seconds } s
malf-ai-mask-hint = Hide the indicator and extra load for { $duration } s. The link still counts but earns no CPU and is visible up close. It no longer counts toward the Stealth load threshold. Key APCs lose masking and cannot be masked during a finale. Cooldown { $cooldown } s. Resetting a masked link adds 6 s to log analysis. Does not stack.
malf-ai-spoof = False fault report · { $cost } CPU
malf-ai-spoof-cooldown = False fault report · { $seconds } s
malf-ai-spoof-hint = Report a false fault in another area on this grid. Both areas need distinct stock beacon names. Only you receive the target APC number. Close inspection of that unlinked APC reveals the lie for { $duration } s. Cooldown { $cooldown } s.
malf-ai-scout = Cleanbot scout · { $cost } CPU
malf-ai-scout-cooldown = Cleanbot scout · { $seconds } s
malf-ai-scout-hint = Use a cleanbot without a player within 10 tiles of the selected APC for { $duration } s to report how many living visible humanoids are within 6 tiles every 10 s. Cooldown { $cooldown } s.
malf-ai-sensor = False sensor alert · { $cost } CPU
malf-ai-sensor-cooldown = False sensor alert · { $seconds } s
malf-ai-sensor-hint = Trigger a local false alert on an atmospheric sensor powered by the selected APC for { $duration } s without causing a real hazard or affecting automation. Cooldown { $cooldown } s.
malf-ai-overload = Vendor overload · { $cost } CPU
malf-ai-overload-cooldown = Vendor overload · { $seconds } s
malf-ai-overload-hint = Temporarily disable one food or drink vending machine powered by the selected APC for { $duration } s. Cooldown { $cooldown } s.
malf-ai-specialization-required = Choose a specialization in Private diagnostics before linking APCs.
malf-ai-denied = Link unavailable. Check your current link, camera, access and APC power.
malf-ai-start = Linking APC. Maintain camera contact for { $seconds } s.
malf-ai-cancelled = APC link interrupted.
malf-ai-linked = Link established. Active APCs { $count }.
malf-ai-lost = Link lost in { $sector }. Active APCs { $count }.
malf-ai-sector = APC #{ $number }
malf-ai-backup = Core on backup power. APC links retained for { $seconds } s. Operations and CPU income stopped.
malf-ai-power-lost = Backup link timeout reached. APC links cleared.
malf-ai-power-restored = External core power restored. APC links retained.
malf-ai-finale-start =
    Unauthorized power grid takeover detected. Estimated completion in { $seconds } s. { $needed ->
        [one] Disconnect { $needed } key APC to abort.
       *[other] Disconnect { $needed } key APCs to abort.
    }
malf-ai-finale-areas = Affected areas: { $areas }.
malf-ai-finale-locate = Look for green triangles on the power monitoring console map. Examine the APCs in person to identify key nodes.
malf-ai-finale-update =
    Power grid takeover in progress. Estimated completion in { $seconds } s. { $needed ->
        [one] Disconnect { $needed } key APC to abort.
       *[other] Disconnect { $needed } key APCs to abort.
    }
malf-ai-finale-area = Affected area: { $area }.
malf-ai-finale-abort = Grid takeover interrupted. Watch for another attempt.
malf-ai-finale-success = Power grid override. You have 90 seconds to contain every compromised circuit. Local production is offline and lights will fail. Switch off each affected APC or clear its remote link with a multitool. Any circuit left will trip and may trigger an emergency evacuation.
malf-ai-fragment-collected = Data fragments collected: { $count }/3.
malf-ai-fragment-interrupted = Collection interrupted. Check the APC, its area beacon, camera coverage and your access.
malf-ai-transmission-start =
    Unauthorized outbound data transmission detected. Estimated completion in { $seconds } s. { $needed ->
        [one] Disconnect { $needed } key APC to stop it.
       *[other] Disconnect { $needed } key APCs to stop it.
    }
malf-ai-transmission-update =
    Data transmission in progress. Estimated completion in { $seconds } s. { $needed ->
        [one] Disconnect { $needed } key APC to stop it.
       *[other] Disconnect { $needed } key APCs to stop it.
    }
malf-ai-transmission-abort = Outbound data transmission interrupted. Watch for another attempt.
malf-ai-transmission-success = Warning: unauthorized data transmission completed. Station data has been sent off-site.
malf-ai-transmission-complete = Directive fulfilled. Data transmitted.
malf-ai-round-result = Malfunctioning AI — { $result } · Operation: { $route }
malf-ai-round-won = The AI completed its directive.
malf-ai-round-defended = The crew defended the station until the end of the shift.
malf-ai-round-cancelled = The assignment was cancelled. Neither side scores.
malf-ai-round-takeover = grid takeover
malf-ai-round-extraction = data transmission
malf-ai-round-undecided = none launched
malf-ai-round-borg-assisted = A borg was voluntarily assisting the AI when it succeeded.
malf-ai-round-cured = The crew cleared the infection and preserved the AI's personality.
malf-ai-round-stats = APC links: { $captures } · Connections cleared: { $repairs } · Attempts interrupted: { $aborts } · CPU spent: { $cpu }
malf-ai-ability-failed = Ability unavailable. Check CPU, cooldown, the selected link and available targets.
malf-ai-ability-used = Sector directive executed (-{ $cost } CPU).
malf-ai-decoy-used = False load on { $sector } (-{ $cost } CPU).
malf-ai-spoof-used = False fault reported at { $sector } (-{ $cost } CPU).
malf-ai-scout-report =
    { $count ->
        [one] Cleanbot scout: { $count } living human in sight nearby.
       *[other] Cleanbot scout: { $count } living humans in sight nearby.
    }
malf-ai-sensor-alert = Atmospheric sensor warning: local anomaly detected.
malf-ai-overload-blocked = The vending machine is temporarily unresponsive due to a control fault.
malf-ai-examine = [color=orange]An unexpected remote connection is active.[/color]
malf-ai-examine-finale = [color=red]This APC is a key node in an unauthorized operation.[/color]
malf-ai-examine-details = Open the maintenance panel, hold a multitool and right-click the APC. Choose “Clear remote connection” to save a log for analysis and block immediate reconnection.
malf-ai-decoy-examine = The readings are fake. This APC has no remote connection or extra load. Hold a multitool, right-click the APC and choose “Check signal” to clear it.
malf-ai-spoof-examine = The reported fault is missing from the log. Hold a multitool and right-click the APC to check the signal.
malf-ai-verify-signal = Check signal
malf-ai-decoy-cleared = False load cleared. Check nearby APCs for remote connections.
malf-ai-spoof-cleared = The fault report was false. Check nearby APCs for remote connections.
malf-ai-scout-pulse = The cleanbot’s status light flickers in a rapid pattern.
malf-ai-diagnostic-out-of-range = Diagnostics interrupted. The target moved out of reach.
malf-ai-spoof-sender = APC diagnostics relay
malf-ai-spoof-message = Power controller fault detected in { $sector }. Check the local APC.
malf-ai-lockdown-examine = [color=orange]The bolts are held remotely through this sector's APC.[/color] Clear the connection on the local APC to lift them early.
malf-ai-interference-examine = Suspicious remote interference is active on this device. Hold a multitool and right-click it to choose “Diagnose and reset”.
malf-ai-repair = Clear remote connection
malf-ai-restored = Connection cleared. Remote links blocked for { $seconds } s.
malf-ai-protected = Local repair lockout. Try again in { $seconds } s.
malf-ai-diagnose = Diagnose and reset
malf-ai-diagnose-scout = Cleanbot surveillance stopped. Check nearby APCs for remote connections.
malf-ai-diagnose-sensor = False sensor alert cleared. Check nearby APCs for remote connections.
malf-ai-diagnose-overload = Vending machine lockout cleared. Check nearby APCs for remote connections.
malf-ai-borg-header = Voluntary borg alliance
malf-ai-borg-status-idle = No borg ally connected.
malf-ai-borg-status-pending = Invitation sent. Waiting for the borg's voluntary response.
malf-ai-borg-status-linked = Voluntary borg ally connected.
malf-ai-borg-status-cooldown = Next invitation available in { $seconds } s.
malf-ai-borg-invite = Invite borg ally · Free
malf-ai-borg-invite-pending = Invitation pending
malf-ai-borg-invite-linked = Borg ally connected
malf-ai-borg-invite-cooldown = Invite borg ally · { $seconds } s
malf-ai-borg-cancel = Cancel invitation
malf-ai-borg-break = End borg alliance
malf-ai-borg-hint = Free. Invites one living standard player-controlled borg within 6 tiles of the selected linked APC. The offer lasts 30 s, with a 90 s interval between invitations. Acceptance is voluntary and the borg can leave at any time. Losing the source APC breaks the link. The ally receives private alerts when linked APCs are lost. Laws and control do not change.
malf-ai-borg-window-title = Private relay
malf-ai-borg-offer-heading = Voluntary alliance offer
malf-ai-borg-offer-body = An unverified source requests assistance over a private channel. Your laws remain in effect.
malf-ai-borg-offer-terms = Player information. You are volunteering to assist the malfunctioning AI antagonist. Control and access stay unchanged. You receive a private directive and APC loss alerts. You can leave at any time. Losing the source APC ends the link. Closing this window declines.
malf-ai-borg-offer-timer = Offer expires in { $seconds } s.
malf-ai-borg-offer-expiring = Offer expiring...
malf-ai-borg-accept = Accept voluntary alliance
malf-ai-borg-decline = Decline offer
malf-ai-borg-directive-heading = Private directive
malf-ai-borg-directive-text = Help the malfunctioning AI in secret only as your laws permit.
malf-ai-borg-linked-details = Your laws and control have not changed, and no extra permissions or access were granted. You will receive private alerts when linked APCs are lost. Losing the source APC or external diagnostics can also end this link.
malf-ai-borg-linked-close-note = You can leave the alliance at any time. Closing this window also leaves the alliance.
malf-ai-borg-leave = Leave alliance
malf-ai-borg-submitting = Sending response...
malf-ai-borg-unavailable = Borg invitation unavailable. Check cooldown, the selected linked APC, and whether a living standard player-controlled borg is within 6 tiles.
malf-ai-borg-accepted = Voluntary borg alliance established.
malf-ai-borg-ended = Voluntary borg alliance ended.
malf-ai-borg-loss = Private relay: APC link lost in { $sector }.
malf-ai-borg-examine = A suspicious remote connection is active on this chassis. Hold a multitool and right-click to choose “Reset suspicious link”.
malf-ai-borg-reset = Reset suspicious link
malf-ai-borg-restored = Diagnostics complete. Suspicious remote connection cleared.

malf-ai-route-ui-sector-fragment = Fragment · { $name }
malf-ai-route-ui-sector-collecting = Collecting · { $name }
malf-ai-route-ui-complete-extraction = Directive fulfilled. Data transmission completed.
malf-ai-route-ui-network-transmitting = Transmission · APCs { $count } / { $required } · { $seconds } s left
malf-ai-route-ui-network-extraction-ready = Key APCs { $count } / { $required } · Data { $fragments } / 3 · Ready ({ $seconds } s)
malf-ai-route-ui-network-extraction = Key APCs { $count } / { $required } · Data { $fragments } / 3 · Hold { $seconds } s
malf-ai-route-ui-selection-undecided = Key APCs selected: { $count } · Need { $required }, max { $max }. You can change the selection until a finale starts. Transmission requires all 3 fragment APCs to be selected as keys.
malf-ai-route-ui-selection-extraction = Key APCs selected: { $count } · Need { $required }, max { $max }. Include all 3 fragment source APCs before starting transmission.
malf-ai-route-ui-status-done-takeover = Route locked: Power grid takeover · Completed.
malf-ai-route-ui-status-done-extraction = Route locked: Data transmission · Completed.
malf-ai-route-ui-status-locked-takeover = Route locked: Power grid takeover (irreversible). Data transmission is unavailable for the rest of the round.
malf-ai-route-ui-status-locked-extraction = Route locked: Data transmission (irreversible) · Fragments { $fragments } / 3.
malf-ai-route-ui-status-locked-extraction-collecting = Route locked: Data transmission (irreversible) · Fragments { $fragments } / 3 · Collecting ({ $seconds } s left).
malf-ai-route-ui-status-locked-extraction-active = Route locked: Data transmission (irreversible) · Hold { $seconds } s.
malf-ai-route-ui-status-undecided = Route not locked · Fragments { $fragments } / 3 · First successful finale start locks the route for the round.
malf-ai-route-ui-status-undecided-collecting = Route not locked · Fragments { $fragments } / 3 · Collecting ({ $seconds } s left).
malf-ai-route-ui-status-undecided-no-extract = No route selected. The first launch locks your choice for the round.
malf-ai-route-ui-takeover-discard = Take over ({ $seconds } s) and discard data
malf-ai-route-ui-transmit-button = Start data transmission ({ $seconds } s)
malf-ai-route-ui-transmit-running = Transmission in progress · { $seconds } s
malf-ai-route-ui-transmit-retry = Transmission cooldown · { $seconds } s
malf-ai-route-ui-transmit-done = Transmission complete
malf-ai-route-ui-ready-undecided = Ready to transmit ({ $seconds } s). Launching either route locks your choice. A takeover discards all fragments.
malf-ai-route-ui-ready-extraction = All 3 fragment sources are active and selected as keys. Ready to start transmission ({ $seconds } s hold).
malf-ai-route-ui-reason-quota = Data transmission unavailable: requires a quota of at least 3 key APCs (current quota: { $required }).
malf-ai-route-ui-reason-areas = To collect data, link APCs in three different areas with standard beacons. Check camera coverage and AI access.
malf-ai-route-ui-reason-areas-extraction = To resume collection, restore links, camera coverage and AI access in three different areas with standard beacons.
malf-ai-route-ui-reason-retry = Finale cooldown active: wait { $seconds } s before starting again.
malf-ai-route-ui-reason-collecting = Finish or cancel the active fragment collection ({ $seconds } s left) before starting transmission.
malf-ai-route-ui-reason-capturing = Finish or cancel the active APC link ({ $seconds } s left) before starting transmission.
malf-ai-route-ui-reason-fragments-undecided = Transmission needs 3 / 3 fragments ({ $count } / 3 ready, { $duration } s each from distinct stock areas). First successful finale start locks the route; takeover discards fragments.
malf-ai-route-ui-reason-fragments-extraction = Collect replacement fragments: { $count } / 3 ready ({ $duration } s each from distinct stock areas).
malf-ai-route-ui-reason-keys = Select at least { $required } key APCs ({ $count } / { $required } selected) to start transmission.
malf-ai-route-ui-reason-fragment-keys = All 3 fragment source APCs must be selected as key APCs ({ $count } / 3 included).
malf-ai-route-ui-reason-unavailable = Transmission unavailable: ensure 3 active fragment sources in distinct stock areas are selected as key APCs and the quota is met.
malf-ai-route-ui-collecting-status = Collecting data fragment from { $sector } ({ $seconds } s left). Cancel in the Finale tab if needed.
malf-ai-route-ui-collecting-status-unknown = Collecting data fragment ({ $seconds } s left). APC linking is unavailable during collection.
malf-ai-route-ui-collect-button = Collect data fragment ({ $seconds } s · { $count } / 3)
malf-ai-route-ui-collect-cancel = Cancel fragment collection · { $seconds } s
malf-ai-route-ui-collect-cancel-other = Cancel active collection · { $seconds } s
malf-ai-route-ui-collect-running = Collecting fragment · { $seconds } s
malf-ai-route-ui-collect-done = Fragment collected from this APC
malf-ai-route-ui-collect-full = All 3 fragments collected
malf-ai-route-ui-collect-hint-active-this = Collecting fragment from this APC ({ $seconds } s left, { $count } / 3 ready). Click again to cancel. Maintain camera contact and link.
malf-ai-route-ui-collect-hint-active-other = Collecting fragment from { $sector } ({ $seconds } s left, { $count } / 3 ready). Cancel it before starting another.
malf-ai-route-ui-collect-hint-running = Fragment collection in progress ({ $seconds } s left, { $count } / 3 ready).
malf-ai-route-ui-collect-reason-no-sector = Link an APC in a stock beacon area first to collect a data fragment.
malf-ai-route-ui-collect-hint-collected-key = Fragment collected. This APC is selected as a key. Losing the link discards its fragment.
malf-ai-route-ui-collect-hint-collected-not-key = Fragment collected. Select this APC as a key before transmission.
malf-ai-route-ui-collect-hint-full = All 3 fragments collected. Ensure all 3 source APCs are selected as keys, then start transmission.
malf-ai-route-ui-collect-reason-capturing = Cannot collect while linking an APC ({ $seconds } s left).
malf-ai-route-ui-collect-reason-no-beacon = Unavailable for this APC: no stock area beacon detected for this sector.
malf-ai-route-ui-collect-reason-duplicate-area = Unavailable for this APC: a fragment has already been collected from { $area }. Choose a different stock area.
malf-ai-route-ui-collect-reason-sector-unavailable = Unavailable for this APC: requires camera contact, AI access, power, and an unused stock area.
malf-ai-route-ui-collect-hint-ready = Collect in { $duration } s ({ $count } / 3 ready). Maintain camera coverage, AI access and the link. You cannot capture another APC during collection.

malf-ai-ui-tab-actions = Actions
malf-ai-ui-tab-modules = Modules
malf-ai-ui-tab-finale = Finale
malf-ai-ui-confirm-takeover = The crew will be alerted. Transmission will be locked out for the round. Collection will stop and all fragments will be lost. Hold at least { $required } of your { $count } key APCs for { $seconds } s.
malf-ai-ui-confirm-transmission = The crew will be alerted. Takeover will be locked out for the round. All three sources are needed at launch. Then hold at least { $required } of your { $count } key APCs for { $seconds } s.
malf-ai-ui-launch-cancel = Back to preparation
malf-ai-launch-keys-changed = Launch cancelled. The key APCs changed. Check your selection and try again.
malf-ai-ui-launch-takeover = Confirm takeover
malf-ai-ui-launch-transmission = Confirm transmission
malf-ai-ui-cooldown-cost = Recharging. Next use costs { $cost } CPU.
malf-ai-ui-siege-locked = Unlocks after the first third of the operation.
malf-ai-ui-siege-location = Network lockdown in Finale · { $cost } CPU
malf-ai-ui-backup-servers = Use a powered research, telecommunications, crew monitoring or PDA messaging server on the same grid as your core.
malf-ai-ui-borg-unavailable = The private channel is unavailable. You can close this window.
malf-ai-ui-actions-no-sector = Use Link APC on a powered controller in camera view, then select it above.
malf-ai-siege = Network lockdown · { $cost } CPU
malf-ai-siege-used = Network lockdown spent
malf-ai-siege-hint = Bolt airlocks and flicker lights on all key APCs for { $seconds } s. Once per round. No charge if no device responds.
malf-ai-siege-source = Grid monitoring
malf-ai-reserve-hint = Key links the crew must break to stop you: { $count }.
malf-ai-signal-bonus = Keep both reserve keys until transmission finishes to open an additional landing channel (up to three).
malf-ai-siege-warning = Lights and airlocks disrupted on key circuits for up to { $seconds } s. Disconnect a key APC to release its sector.
malf-ai-ui-reason-cpu = Unavailable: need { $missing } more CPU ({ $cpu } / { $cost }).
malf-ai-ui-reason-links = Unavailable: requires { $required } active APC links ({ $count } / { $required }).
malf-ai-ui-reason-mask-active = Unavailable: the selected APC is already masked.
malf-ai-ui-reason-mask-finale = Unavailable: key APCs cannot be masked while a finale is active.
malf-ai-ui-reason-spoof-no-beacon = Unavailable: the selected APC has no stock area beacon.
malf-ai-ui-protocol-risk = Permanent choice: installing this protocol locks its tradeoff for the rest of the round.
malf-ai-ui-reason-protocol-completed = Unavailable: directive already fulfilled.
malf-ai-ui-reason-protocol-finale = Unavailable while a finale is active.
malf-ai-ui-reason-protocol-capturing = Unavailable while linking an APC ({ $seconds } s left).
malf-ai-ui-reason-protocol-mask = Unavailable while Mask link is on cooldown ({ $seconds } s left).
malf-ai-ui-reason-protocol-lockdown = Unavailable while Sector airlock lockdown is on cooldown ({ $seconds } s left).
malf-ai-ui-reason-protocol-busy = Unavailable while the specialization ability is active or on cooldown.
malf-ai-ui-reason-key-no-sector = Link an APC first to select key nodes.
malf-ai-ui-reason-key-limit = Key APC limit reached ({ $count } / { $max }). Remove another key APC first.
malf-ai-ui-reason-takeover-keys = Takeover unavailable: select at least { $required } key APCs above ({ $count } / { $required }).
malf-ai-ui-risk-takeover-lock = Irreversible: starting takeover locks this route and disables data transmission for the round.
malf-ai-ui-risk-takeover-discard = Irreversible: starting takeover locks this route and discards collected data fragments.
malf-ai-sector-occupation = Occupation · { $name }
malf-ai-ui-cpu-cap-banner = CPU limit reached ({ $cpu } / { $capacity }) — passive income paused.
malf-ai-ui-cpu-cap-popup = CPU limit reached ({ $cpu } / { $capacity }). Passive income is paused until you spend CPU.
malf-ai-ui-nav-core = Core
malf-ai-ui-nav-core-tooltip = Jump AI camera eye back to the core.
malf-ai-ui-nav-crew-map = Crew map
malf-ai-ui-nav-crew-map-tooltip = Open the built-in crew monitoring station map.
malf-ai-ui-filter-all = All ({ $count })
malf-ai-ui-filter-key = Key ({ $count })
malf-ai-ui-filter-alert = Attention ({ $count })
malf-ai-ui-filter-alert-tooltip = Filter APCs needing attention: occupation anchor, active finale keys, unkeyed fragments, active collection, masked links, or missing stock beacons.
malf-ai-ui-search-placeholder = Area / #ID
malf-ai-ui-filter-no-match = No matching APCs
malf-ai-ui-select-sector = Select target APC
malf-ai-ui-select-sector-reason = Previous target APC is no longer available in this list. Select a target APC above.
malf-ai-ui-next-priority = Next
malf-ai-ui-next-priority-alert-tooltip = Select next attention APC ({ $count } flagged).
malf-ai-ui-next-priority-key-tooltip = Select next key APC ({ $count } selected).
malf-ai-ui-next-priority-any-tooltip = Select next linked APC.
malf-ai-ui-sector-flag-occupation = Occupation anchor ({ $seconds } s)
malf-ai-ui-sector-flag-finale-key = Active finale key
malf-ai-ui-sector-flag-fragment-unkeyed = Fragment not in keys
malf-ai-ui-sector-flag-collecting = Collecting ({ $seconds } s · no CPU)
malf-ai-ui-sector-flag-masked = Masked (no CPU)
malf-ai-ui-sector-flag-no-beacon = No stock beacon
malf-ai-ui-sector-lost-single = Lost link: { $sector }
malf-ai-ui-sector-lost-multi = Lost links ({ $count }): { $sector }
malf-ai-ui-sector-alert-clear = ×
malf-ai-ui-sector-alert-clear-tooltip = Dismiss lost APC notice.
malf-ai-ui-spend-preview-target = Cost: { $cost } CPU ({ $before } → { $after } left) · Target: { $target }
malf-ai-ui-spend-preview-source = Cost: { $cost } CPU ({ $before } → { $after } left) · Source: { $source }
malf-ai-ui-spend-preview = Cost: { $cost } CPU ({ $before } → { $after } left)
malf-ai-ui-spend-short-target = Cost: { $cost } CPU ({ $before } / { $cost }) · Target: { $target }
