#nullable enable
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Silicons.StationAi;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task SmallCrewTakeoverSpreadsToThreeKeyCircuits()
    {
        var (apcs, _) = await StartExtractionNetwork(count: 5);
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 1f;
            StartFinale();
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            var affected = 0;
            foreach (var apc in apcs)
            {
                if (SEntMan.HasComponent<MalfAiBlackoutComponent>(apc))
                    affected++;
            }
            Assert.That(affected, Is.EqualTo(3));
        });
    }

    private async Task<EntityUid> WinWithBlackout()
    {
        await StartSabotage();
        EntityUid vendor = default;
        await Server.WaitAssertion(() => vendor = SpawnInSector("VendingMachineCola", 2));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 0.001f;
            StartFinale();
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.True);
        });
        return vendor;
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BlackoutClearsOnRepairOrBreakerWithoutLink(bool repair)
    {
        var vendor = await WinWithBlackout();
        await Server.WaitAssertion(() =>
        {
            var user = SpawnInSector("MobHuman");
            Assert.That(OpenVendor(vendor, user), Is.False);
            var cpu = _role.Cpu;
            UseDeception(MalfAiModule.Overload);
            Assert.That(_role.Cpu, Is.EqualTo(cpu));
            AssertClear(vendor);
            var order = new BoundUserInterfaceMessageAttempt(user, vendor, VendingMachineUiKey.Key,
                new VendingMachineEjectMessage(InventoryType.Regular, "DrinkColaCan"));
            SEntMan.EventBus.RaiseLocalEvent(vendor, ref order);
            Assert.That(order.Cancelled, Is.True);
            if (repair)
                StartRepairAt(_apc);
            else
                SEntMan.System<SharedStationAiSystem>().SetWhitelistEnabled((_apc, SComp<StationAiWhitelistComponent>(_apc)), false);
        });
        if (!repair)
        {
            await RunSeconds(1.5f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
                Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.True);
                SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            });
        }

        await RunSeconds(repair ? 6f : 2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Repairs, Is.EqualTo(repair ? 1 : 0));
            Assert.That(SEntMan.HasComponent<MalfAiLinkedComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            if (!repair)
                SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(OpenVendor(vendor, SpawnInSector("MobHuman")), Is.True);
            AssertVictory(MalfAiRoute.Takeover);
        });
    }

    [Test]
    public async Task BlackoutPulsesPreserveSwitchesAndMedicalVendingAndStopAtRoundEnd()
    {
        var vendor = await WinWithBlackout();
        EntityUid light = default, medical = default, other = default;
        await Server.WaitAssertion(() =>
        {
            light = SpawnAtCenter("Poweredlight");
            other = SpawnInSector("Poweredlight", 1);
            medical = SpawnInSector("VendingMachineMedical", 3);
            foreach (var uid in new[] { light, other, medical })
                SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(uid, false);
            SEntMan.AddComponent<BlinkingPoweredLightComponent>(other);
        });
        await RunSeconds(14);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(other), Is.True);
        });
        await RunSeconds(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(medical).SuppressOrderPrediction, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.True);
            SEntMan.System<SharedPoweredLightSystem>().SetState(light, false);
            EndRoundWithReport();
            Assert.That(SEntMan.HasComponent<MalfAiBlackoutComponent>(_apc), Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(light), Is.False);
            Assert.That(SComp<PoweredLightComponent>(light).On, Is.False);
            Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(other), Is.True);
            Assert.That(SComp<VendingMachineEjectComponent>(vendor).SuppressOrderPrediction, Is.False);
        });
    }
}
