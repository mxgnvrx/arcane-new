// Arcane-Start
#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Preferences.Managers;
using Content.Shared.Antag;
using Content.Shared.Antag.Components;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class AbductorSpawnAppearanceTest : GameTest
{
    [TestCase("LoneAbductorSpawn", "LoneAbductor")]
    [TestCase("DuoAbductorSpawn", "AbductorScientist")]
    [TestCase("DuoAbductorSpawn", "AbductorAgent")]
    public async Task ForcedAbductorBodyDoesNotInheritThePlayersSpeciesAppearance(string ruleId, string roleId)
    {
        var map = await Pair.CreateTestMap();
        var preferences = Server.ResolveDependency<IServerPreferencesManager>();
        var session = ServerSession!;
        var saved = preferences.GetPreferences(session.UserId);
        var slot = saved.SelectedCharacterIndex;
        var previous = saved.SelectedCharacter;
        Task saveProfile = Task.CompletedTask;

        try
        {
            await Server.WaitPost(() =>
            {
                var vulpkanin = HumanoidCharacterProfile.DefaultWithSpecies("Vulpkanin");
                vulpkanin = vulpkanin.WithCharacterAppearance(vulpkanin.Appearance.WithEyeColor(Color.Red));
                saveProfile = preferences.SetProfile(session.UserId, slot, vulpkanin);
            });
            await saveProfile;

            await Server.WaitAssertion(() =>
            {
                var selected = preferences.GetValidatedSelectedCharacter(session);
                Assert.That(selected.Species.Id, Is.EqualTo("Vulpkanin"));
                Assert.That(selected.Appearance.EyeColor, Is.EqualTo(Color.Red));

                var rule = SSpawnAtPosition(ruleId, map.GridCoords);
                var role = Server.ResolveDependency<IPrototypeManager>().Index<AntagSpecifierPrototype>(roleId);
                var select = new AntagSelectEntityEvent((rule, SComp<AntagSelectionComponent>(rule)), role, map.MapCoords, session);
                SEntMan.EventBus.RaiseLocalEvent(rule, ref select, true);

                Assert.That(select.Entity, Is.Not.Null);
                var mob = select.Entity!.Value;
                Assert.That(SComp<MetaDataComponent>(mob).EntityPrototype?.ID, Is.EqualTo("MobAbductor"));
                Assert.That(SComp<HumanoidProfileComponent>(mob).Species.Id, Is.EqualTo("Abductor"));

                var body = SEntMan.System<BodySystem>();
                var head = body.GetOrgan(mob, "Head");
                Assert.That(head, Is.Not.Null);
                Assert.That(SComp<MetaDataComponent>(head!.Value).EntityPrototype?.ID, Is.EqualTo("OrganAbductorHead"));
                Assert.That(body.GetOrgan(mob, "Tail"), Is.Null);

                var eyes = body.GetOrgan(mob, "Eyes");
                Assert.That(eyes, Is.Not.Null);
                var expected = HumanoidCharacterAppearance.DefaultWithSpecies("Abductor", selected.Sex);
                Assert.That(SComp<VisualOrganComponent>(eyes!.Value).Profile.EyeColor, Is.EqualTo(expected.EyeColor));
            });
        }
        finally
        {
            await Server.WaitPost(() => saveProfile = preferences.SetProfile(session.UserId, slot, previous));
            await saveProfile;
        }
    }
}
// Arcane-End
