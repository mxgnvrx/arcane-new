using Content.Medical.Common.Targeting;
using Content.Medical.Shared.Targeting;
using Content.Shared.Body;
using Content.Shared.Standing;

namespace Content.IntegrationTests.Tests._Arcane.Body;

[TestFixture]
public sealed class TargetingValidationTest : GameTest
{
    [Test]
    public async Task SelectionAndWeightedAttacksUseTheirOwnPartContracts()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var patient = SSpawnAtPosition("MobHuman", map.GridCoords);
            var targeting = Server.System<SharedTargetingSystem>();
            var body = Server.System<BodySystem>();
            var standing = Server.System<StandingStateSystem>();
            var comp = SEntMan.GetComponent<TargetingComponent>(patient);

            targeting.SetTarget(patient, TargetBodyPart.LeftHand);
            Assert.That(comp.Target, Is.EqualTo(TargetBodyPart.LeftHand));
            targeting.SetTarget(patient, TargetBodyPart.FullArms);
            targeting.SetTarget(patient, 0);
            targeting.SetTarget(patient, (TargetBodyPart) (1 << 15));
            Assert.That(comp.Target, Is.EqualTo(TargetBodyPart.LeftHand));

            Assert.That(standing.Stand(patient), Is.True);
            foreach (var part in new[] { TargetBodyPart.Tail, TargetBodyPart.Wings })
            {
                targeting.SetTarget(patient, part);
                Assert.That(comp.Target, Is.EqualTo(part));
                Assert.That(comp.TargetOdds.ContainsKey(part), Is.False);
                Assert.That(body.GetRandomBodyPart(patient, part, comp), Is.EqualTo(TargetBodyPart.Chest));
            }

            Assert.That(standing.Down(patient), Is.True);
            Assert.That(body.GetRandomBodyPart(patient, TargetBodyPart.Tail, comp), Is.EqualTo(TargetBodyPart.Tail));
        });
    }
}
