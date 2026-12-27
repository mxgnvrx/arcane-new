// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Blob;
using Content.Shared.Mind;
using Robust.Shared.Audio;

namespace Content.Goobstation.Shared.GameTicking.Rules;

[RegisterComponent]
public sealed partial class BlobRuleComponent : Component
{
    [DataField]
    public SoundSpecifier? DetectedAudio = new SoundPathSpecifier("/Audio/_Goobstation/Announcements/blob_detected.ogg");

    [DataField]
    public SoundSpecifier? CriticalAudio = new SoundPathSpecifier("/Audio/_Trauma/StationEvents/assimilation.ogg");

    [DataField]
    public BlobStage Stage = BlobStage.Default;

    // Arcane-Edit-Start
    /// <summary>
    /// Maximum time an outbreak can remain unannounced after core placement.
    /// </summary>
    [DataField]
    public TimeSpan DetectionDelay = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Grace period between reaching critical mass and winning the round.
    /// </summary>
    [DataField]
    public TimeSpan VictoryWarning = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Lead time for the station siren, as in the nuclear device countdown.
    /// </summary>
    [DataField]
    public TimeSpan VictoryAlarmTime = TimeSpan.FromSeconds(10);

    [DataField]
    public SoundSpecifier VictoryWarningAudio = new SoundPathSpecifier("/Audio/Machines/Nuke/nuke_alarm.ogg");
    // Arcane-Edit-End

    /// <summary>
    /// The shuttle event used for the blob CBurn autocall.
    /// </summary>
    [DataField]
    public EntProtoId BlobCBurnEvent = "SpawnCBURNNoAnnounce";

    /// <summary>
    /// Whether or not a CBurn shuttle for blob has been sent.
    /// </summary>
    [DataField]
    public bool BlobCBurnCalled;
}

public enum BlobStage : byte
{
    Default,
    Begin,
    Critical,
    TheEnd,
}
