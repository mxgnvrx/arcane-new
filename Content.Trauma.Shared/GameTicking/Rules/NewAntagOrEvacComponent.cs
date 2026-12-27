// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Trauma.Shared.GameTicking.Rules;

[RegisterComponent]
public sealed partial class NewAntagOrEvacComponent : Component
{
    /// <summary>
    /// Number of living humanoid players at round start, or when a rule is activated mid-round. <!-- Arcane-Edit -->
    /// </summary>
    [DataField]
    public int PlayersOnStart;

    /// <summary>
    /// The percent required for a new antag to be spawned.
    /// </summary>
    [DataField]
    public float Percent = 0.6f;

    /// <summary>
    /// The event to start.
    /// </summary>
    [DataField]
    public EntProtoId Event = "ModerateAntagEventScheduler";
}
