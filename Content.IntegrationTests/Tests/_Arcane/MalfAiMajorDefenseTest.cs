#nullable enable
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task BastionChargesOnceShieldsTwoMachinesAndDropsOnBreaker()
    {
        var other = await StartDeception();
        await Server.WaitAssertion(() =>
        {
            // One link is not enough. Both denials must leave the CPU and cooldown untouched.
            _role.Cpu = 80;
            UseDeception(MalfAiModule.Bastion);
            Assert.That(_role.Cpu, Is.EqualTo(80));
            Assert.That(_role.BastionReady, Is.EqualTo(TimeSpan.Zero));
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_core), Is.False);
            Capture(other);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Links, Has.Count.EqualTo(2));
            _role.Cpu = _rule.BastionCost - 1;
            UseDeception(MalfAiModule.Bastion);
            Assert.That(_role.Cpu, Is.EqualTo(_rule.BastionCost - 1));
            Assert.That(_role.BastionReady, Is.EqualTo(TimeSpan.Zero));
            var ordinaryCore = Hit(_core);
            var ordinaryApc = Hit(_apc);
            Assert.That(ordinaryCore, Is.Positive);
            Assert.That(ordinaryApc, Is.Positive);
            _role.Cpu = 80;
            var spent = _rule.CpuSpent;
            UseDeception(MalfAiModule.Bastion);
            UseDeception(MalfAiModule.Bastion);
            Assert.That(_role.Cpu, Is.EqualTo(80 - _rule.BastionCost));
            Assert.That(_rule.CpuSpent, Is.EqualTo(spent + _rule.BastionCost));
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_core), Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_apc), Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(other), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_brain), Is.False);
            Assert.That(Hit(_core), Is.EqualTo(ordinaryCore / 4).Within(0.011));
            Assert.That(Hit(_apc), Is.EqualTo(ordinaryApc / 4).Within(0.011));
            var engineer = SpawnAtCenter("MobHuman");
            Assert.That(InspectApc(_apc, engineer), Does.Contain(Loc.GetString("malf-ai-bastion-node-examine")));

            // A physical breaker is an immediate counter; there is no grace frame of invulnerability.
            SEntMan.System<ApcSystem>().ApcToggleBreaker(_apc);
            Assert.That(Hit(_core), Is.EqualTo(ordinaryCore));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_core), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_apc), Is.False);
            Assert.That(_role.BastionReady, Is.GreaterThan(TimeSpan.Zero));
        });

        float Hit(EntityUid uid) => SEntMan.System<DamageableSystem>().ChangeDamage(uid,
            new DamageSpecifier { DamageDict = { ["Blunt"] = 30 } }).GetTotal().Float();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BastionDoesNotOutliveLeaseOrRule(bool disable)
    {
        var other = await StartDeception();
        await Server.WaitAssertion(() =>
        {
            _rule.BastionDuration = TimeSpan.FromSeconds(1);
            Capture(other);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            UseDeception(MalfAiModule.Bastion);
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_core), Is.True);
            if (disable)
                Config.SetCVar(ArcaneCVars.MalfAiEnabled, false);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_core), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_apc), Is.False);
            if (disable)
                return;

            var spent = _rule.CpuSpent;
            UseDeception(MalfAiModule.Bastion);
            Assert.That(_rule.CpuSpent, Is.EqualTo(spent));
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_core), Is.False);
        });
    }
}
