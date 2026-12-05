using System;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Input;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Timing.Components;
using Content.Shared.Timing.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._Arcane.Security;

public sealed class BatonPredictionTest : InteractionTest
{
    [TestCase("ContractorBaton")]
    [TestCase("TelescopicBaton")]
    public async Task UseInHandPreservesTheClientCooldownSnapshot(string prototype)
    {
        var baton = await PlaceInHands(prototype, enableToggleable: false);
        await RunUntilSynced();

        UseDelayComponentState snapshot = default!;
        TimeSpan initialEndTime = default;
        await Client.WaitAssertion(() =>
        {
            var delay = CComp<UseDelayComponent>(ToClient(baton));
            snapshot = (UseDelayComponentState) CEntMan.GetComponentState(CEntMan.EventBus, delay, null, GameTick.Zero)!;
            initialEndTime = snapshot.Delays[UseDelaySystem.DefaultId].EndTime;
            Assert.That(snapshot.Delays.ContainsKey("telebaton"), Is.True);
        });

        await PressKey(ContentKeyFunctions.UseItemInHand);
        await RunUntilSynced();

        await Client.WaitAssertion(() =>
        {
            var item = ToClient(baton);
            var delays = CEntMan.System<UseDelaySystem>();
            Assert.That(CComp<ItemToggleComponent>(item).Activated, Is.True);
            Assert.That(delays.IsDelayed(item), Is.True);
            Assert.That(snapshot.Delays.ContainsKey("telebaton"), Is.True);
            Assert.That(snapshot.Delays[UseDelaySystem.DefaultId].EndTime, Is.EqualTo(initialEndTime));
        });
        await Server.WaitAssertion(() => Assert.That(SComp<ItemToggleComponent>(ToServer(baton)).Activated, Is.True));
    }
}
