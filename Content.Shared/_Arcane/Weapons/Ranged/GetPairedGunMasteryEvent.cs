namespace Content.Shared._Arcane.Weapons.Ranged;

/// <summary>
/// Raised on the holder to ask whether they can pair unmarked guns and use the one-handed wield bonus.
/// </summary>
[ByRefEvent]
public record struct GetPairedGunMasteryEvent(bool Granted = false);
