// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Goobstation.Common.Weapons.Ranged;

[ByRefEvent]
// Arcane-Edit-Start: Share the effective spread calculation between firing and its preview.
public record struct GetRecoilModifiersEvent(EntityUid Gun, EntityUid User, float Modifier = 1f, Angle FlatAngle = default)
{
    /// <summary>
    /// Applies the multiplier and the additional angle to the base spread.
    /// </summary>
    public readonly Angle Apply(Angle angle) => new(Math.Max(0.0, angle.Theta * Modifier + FlatAngle.Theta));
}
// Arcane-Edit-End
