// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Goobstation.Shared.Blob.Components;

[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState]
public sealed partial class BlobFactoryComponent : Component
{
    public static readonly EntProtoId<BlobMobComponent> DefaultPod = "MobBlobPod"; // Arcane

    [DataField]
    public float SpawnLimit = 3;

    [DataField]
    public EntProtoId<BlobMobComponent> Pod = DefaultPod; // Arcane-Edit: literal prototype > shared default

    [DataField]
    public EntProtoId<BlobbernautComponent> BlobbernautId = "MobBlobBlobbernaut";

    [DataField]
    public EntityUid? Blobbernaut;

    /// <summary>
    /// Whether <see cref="Blobbernaut"/> exists serverside, client might not have it in PVS range.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool HasBlobbernaut;

    [DataField, AutoNetworkedField]
    public List<EntityUid> BlobPods = new ();

    [DataField, AutoNetworkedField]
    public int Accumulator = 0;

    [DataField]
    public int AccumulateToSpawn = 3;
}
