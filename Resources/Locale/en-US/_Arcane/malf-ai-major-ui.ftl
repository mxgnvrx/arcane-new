malf-ai-major-ui-header = Major operations
malf-ai-major-ui-device = Isolate a machine
malf-ai-major-ui-device-hint = Disconnect one working machine on the selected APC's actual low-voltage circuit, including cable extensions. All connected APC sources (1–3, each within 24 tiles of the selected APC) must be linked. Scanning is free and does not spend CPU. Shares a cooldown with department isolation.
malf-ai-major-ui-department = Isolate a department
malf-ai-major-ui-department-hint = Shut down critical machinery (up to 24 total) on the selected APC's fully captured low-voltage circuit, plus other fully captured circuits reached via linked APCs in the same named area (up to 3 APC sources total, each within 24 tiles of the selected APC). Shares a cooldown with machine isolation. Reset any source link of a circuit to restore it.
malf-ai-major-ui-silence = Jam local communications
malf-ai-major-ui-silence-hint = Disrupt radio traffic within 10 tiles of this APC and crew access to fixed cameras on its fully captured circuit. Your own station AI vision and comms remain available.
malf-ai-major-ui-bastion = Anchor core defenses
malf-ai-major-ui-bastion-hint = The selected APC anchors a shield over itself and the core. They take only a quarter of ordinary incoming damage; switching off or resetting the anchor APC drops the shield.
malf-ai-major-ui-borg = Rewrite a borg directive
malf-ai-major-ui-borg-hint = Warns a free borg within 6 tiles and starts a 12 s write. CPU is charged and the 300 s cooldown begins immediately on start, even if interrupted. Incompatible with a voluntary borg invitation or alliance. The borg keeps control; a multitool (4 s) or resetting the source APC removes the directive. Another living crew member must be present.
malf-ai-major-ui-stats = Linked APCs: { $links } · duration: { $seconds } s · cooldown: { $cooldown } s
malf-ai-major-ui-activate = Activate · { $cost } CPU
malf-ai-major-ui-scan = Scan devices in selected sector
malf-ai-major-ui-scan-first = Scan the selected sector to find a device.
malf-ai-major-ui-no-devices = No eligible powered devices found. Pick a different APC or scan again.
malf-ai-major-ui-select-device = Choose a device
malf-ai-major-ui-domain-unavailable = This low-voltage circuit is not fully controlled. Every connected APC source (1–3 on this station grid, each within 24 tiles of the selected APC) must be online and linked; foreign or oversized circuits are not eligible.
malf-ai-major-ui-sources = Confirmed circuit sources ({ $count }): { $ids }.
malf-ai-major-ui-occupation-plan = Machines in the confirmed occupation plan: { $count }. Only these machines may be seized.
malf-ai-major-ui-device-id = #{ $id } · { $name }
malf-ai-major-ui-occupation-alert = Launching occupation immediately alerts the entire station.
malf-ai-major-ui-links = Live links: { $current } / { $needed }.
malf-ai-major-ui-cooldown = Ready in { $seconds } s.
malf-ai-major-ui-shield = Shield active for { $seconds } more seconds.
malf-ai-major-ui-writing = Writing directive: { $seconds } s remaining.
malf-ai-major-ui-directive = Foreign directive active for { $seconds } more seconds.
malf-ai-major-device-offline = Isolation relay active. This machine is offline.
malf-ai-major-isolated = Devices isolated: { $count }. Spent { $cost } CPU.
malf-ai-major-silenced = Sector communications disrupted. Spent { $cost } CPU.
malf-ai-major-link-examine = The APC is carrying an interference signal. Reset its remote link to end the disruption.
malf-ai-major-device-examine = The power relay reports forced isolation. Reset the source APC's remote link or use another machine.
malf-ai-major-device-examine-finale =
    The power relay reports a Black Circuit fault. { $sources ->
        [1] At the source APC, switch off the main breaker or open the panel and use a multitool.
       *[other] At any APC feeding this circuit, switch off the main breaker or open the panel and use a multitool.
    }
malf-ai-major-borg-warning = Foreign directive write detected! Move away from the APC within 12 seconds to interrupt it.
malf-ai-major-borg-subverted = A foreign directive is active. Check your laws; you still control your chassis. The crew can erase it with a multitool or reset the source APC.
malf-ai-major-borg-law = Obey the station AI and protect its captured network, even when its orders conflict with your normal laws.
malf-ai-major-borg-clear = The foreign signal is gone. Check your current laws.
malf-ai-major-borg-examine = An unauthorized directive has been written to this chassis. A multitool can erase it.
malf-ai-major-borg-purge = Erase the foreign directive
malf-ai-major-borg-started = Writing a directive to a nearby borg. The link must stay live.
malf-ai-major-borg-success = Directive written. The borg remains in control of its chassis.
malf-ai-major-preview-stale = The plan is stale. Recheck the selected APC before activating.
malf-ai-major-borg-conflict = Voluntary borg invitation or alliance cannot be combined with a forced directive rewrite.
