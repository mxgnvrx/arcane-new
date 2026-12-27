// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;

namespace Content.Goobstation.Shared.FloorGoblin;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CrawlUnderFloorComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? ToggleHideAction;

    [DataField, AutoNetworkedField]
    public EntProtoId? ActionProto;

    [DataField, AutoNetworkedField]
    public bool Enabled = false;

    [DataField, AutoNetworkedField]
    public List<(string key, int originalMask)> ChangedFixtures = new();

    /// <!-- Arcane-Start -->
    /// <summary>
    /// Collision layer bits removed while under intact floor cover, restored without overwriting other layers.
    /// </summary>
    /// <!-- Arcane-End -->
    [DataField, AutoNetworkedField]
    public List<(string key, int originalLayer)> ChangedFixtureLayers = new();

    [DataField]
    public int? OriginalDrawDepth;

    /// <!-- Arcane-Start -->
    /// <summary>
    /// Whether the previous crawl position was exposed, including space.
    /// </summary>
    /// <!-- Arcane-End -->
    [DataField, AutoNetworkedField]
    public bool WasOnSubfloor;

    /// <summary>
    /// What sound to play when opening floor panels
    /// </summary>
    [DataField]
    public SoundSpecifier PrySound = new SoundPathSpecifier("/Audio/Items/crowbar.ogg");
}
