// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;

namespace Content.Goobstation.Common.HoloCigar; // Arcane-Edit: Content.Goobstation.Shared.HoloCigar > Content.Goobstation.Common.HoloCigar

/// <summary>
/// This is used to identify a Holo Cigar User
/// </summary>
[RegisterComponent, NetworkedComponent] // Arcane-Edit: RegisterComponent > RegisterComponent, NetworkedComponent
public sealed partial class TheManWhoSoldTheWorldComponent : Component
{
    [DataField]
    public EntityUid? HoloCigarEntity = null;

    // Arcane-Start
    // Disabled during shutdown before held guns refresh their modifiers.
    public bool Active = true;
    // Arcane-End

    [DataField]
    public SoundSpecifier DeathAudio = new SoundPathSpecifier("/Audio/_Goobstation/Items/TheManWhoSoldTheWorld/ouchies.ogg");
}
