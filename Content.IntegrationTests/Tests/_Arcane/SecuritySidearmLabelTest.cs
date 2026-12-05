using Content.Shared.Clothing;
using Content.Shared.Preferences.Loadouts;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class SecuritySidearmLabelTest : GameTest
{
    [TestCase("SecurityGunMk58Arcane", "WeaponPistolMk58")]
    [TestCase("SecurityGunMk58Gold", "WeaponPistolMk58Gold")]
    public async Task LoadoutUsesSidearmName(string loadoutId, string weaponId)
    {
        await Server.WaitAssertion(() =>
        {
            var loadout = SProtoMan.Index<LoadoutPrototype>(loadoutId);
            var weapon = SProtoMan.Index<EntityPrototype>(weaponId);
            Assert.That(SEntMan.System<LoadoutSystem>().GetName(loadout), Is.EqualTo(weapon.Name));
        });
    }
}
