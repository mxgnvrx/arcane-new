// Arcane-Start
#nullable enable
using Content.Arcane.Common.Medical.Heart;
using Content.Arcane.Common.Medical.Defibrillator;
using Content.Arcane.Shared.Medical.Heart;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Body;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;

namespace Content.IntegrationTests.Tests._Arcane.Medical;

public sealed class AbductorGlandTest : GameTest
{
    [TestCase("OrganDubiousHealth")]
    [TestCase("OrganDubiousAA")]
    [TestCase("OrganDubiousSpaceAdaptation")]
    public async Task StoredGlandKeepsItsPulseAndWorksAsAHeart(string prototype)
    {
        var map = await Pair.CreateTestMap();
        var body = SEntMan.System<BodySystem>();
        var pulses = SEntMan.System<HeartRateSystem>();
        EntityUid gland = default, looseHeart = default;

        await Server.WaitAssertion(() =>
        {
            gland = SSpawnAtPosition(prototype, map.GridCoords);
            looseHeart = SSpawnAtPosition("OrganHumanHeart", map.GridCoords);

            // Force the normal loose-organ stop roll to succeed without depending on random chance.
            SComp<HeartRateComponent>(gland).CriticalStopChance = 1f;
            SComp<HeartRateComponent>(looseHeart).CriticalStopChance = 1f;
        });

        await RunSeconds(1.1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(pulses.GetState(SComp<HeartRateComponent>(looseHeart)), Is.EqualTo(HeartState.Stopped));
            var glandPulse = SComp<HeartRateComponent>(gland);
            Assert.That(pulses.GetState(glandPulse), Is.EqualTo(HeartState.Stable));

            var patient = SSpawnAtPosition("MobHuman", map.GridCoords);
            var original = body.GetOrgan(patient, "Heart");
            Assert.That(original, Is.Not.Null);
            Assert.That(body.RemoveOrgan(patient, original!.Value), Is.True);
            Assert.That(body.InsertOrgan(patient, gland), Is.True);
            Assert.That(body.GetOrgan(patient, "Heart"), Is.EqualTo(gland));

            var circulation = new FindWorkingHeartEvent();
            SEntMan.EventBus.RaiseLocalEvent(patient, ref circulation);
            Assert.That(circulation.Found, Is.True);
            Assert.That(SComp<MobStateComponent>(patient).CurrentState, Is.EqualTo(MobState.Alive));

            pulses.SetRate(gland, glandPulse, 0f, false);
            var defib = SSpawnAtPosition("DefibrillatorCompact", map.GridCoords);
            var zap = new DefibrillatorTreatmentEvent(defib, patient, true);
            SEntMan.EventBus.RaiseLocalEvent(patient, ref zap);
            Assert.That(pulses.GetState(glandPulse), Is.EqualTo(HeartState.Stable));
        });
    }
}
// Arcane-End
