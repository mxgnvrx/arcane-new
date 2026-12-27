#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Maps;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Tools;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    // One playable open industrial room, three legitimately captured APCs, and a medical device on
    // the same circuit. Discover the actual receiver/provider relationship instead of guessing it.
    private async Task<(EntityUid Apc, EntityUid Machine, EntityUid Medical)> StartOccupationNetwork(bool enabled = true)
    {
        var (apcs, _) = await StartExtractionNetwork();
        EntityUid machine = default, medical = default, anchor = default;
        await Server.WaitAssertion(() =>
        {
            Config.SetCVar(ArcaneCVars.MalfAiOccupationEnabled, enabled);
            _role.Cpu = 120;

            var maps = SEntMan.System<SharedMapSystem>();
            Entity<MapGridComponent> grid = (_center.EntityId, SComp<MapGridComponent>(_center.EntityId));
            var tile = maps.GetTileRef(grid, _center).Tile;
            for (var x = -4; x <= 6; x++)
            for (var y = -4; y <= 4; y++)
                maps.SetTile(grid, new Vector2i(x, y), tile);

            machine = SEntMan.SpawnAttachedTo("Autolathe", _center.Offset(new Vector2(0, 2)));
            // Place a paired test load at the same electrical origin to prove the medical exclusion,
            // not merely that the medical machine was outside the selected circuit.
            medical = SEntMan.SpawnAttachedTo("MedicalTechFab", _center.Offset(new Vector2(0, 2)));
            var power = SEntMan.System<SharedPowerReceiverSystem>();
            power.SetNeedsPower(machine, false);
            power.SetNeedsPower(medical, false);
        });
        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            var receiver = SComp<ApcPowerReceiverComponent>(machine);
            Assert.That(receiver.Provider, Is.Not.Null);
            anchor = receiver.Provider!.Owner;
            Assert.That(apcs, Does.Contain(anchor));
            Assert.That(SComp<ApcPowerReceiverComponent>(medical).Provider?.Owner, Is.EqualTo(anchor));
            Assert.That(receiver.Powered, Is.True);
        });
        return (anchor, machine, medical);
    }

    private void RequestOccupation(EntityUid apc)
    {
        var net = SEntMan.GetNetEntity(apc);
        _rule.Window!.HandleMessage(new MalfAiOccupationPreviewMessage(net));
        _rule.Window!.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, net));
    }

    private async Task<MalfAiOccupation> ActivateOccupation(EntityUid apc)
    {
        MalfAiOccupation? occupation = null;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<MalfAiRuleSystem>().CanStartOccupation(_rule, _role, apc), Is.True);
            RequestOccupation(apc);
            occupation = _rule.Occupation;
            Assert.That(occupation, Is.Not.Null);
            Assert.That(occupation!.Active, Is.False);
        });
        await RunSeconds(MalfAiRuleComponent.OccupationWarmup + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
            Assert.That(occupation!.Active, Is.True);
        });
        return occupation!;
    }

    [Test]
    public async Task OccupationWarmupSeizesOnlyIndustrialMachinesAndChargesOnce()
    {
        var (apc, machine, medical) = await StartOccupationNetwork();
        MalfAiOccupation? occupation = null;
        var cpu = 0;
        await Server.WaitAssertion(() =>
        {
            // The test grid has no generator. SetNeedsPower(false) preserves device availability,
            // not the APC's actual consumption. A 50 kJ APC drains under the core + lathes in this
            // long test, which legitimately ends the occupation. Model a normally supplied sector
            // by giving the selected physical battery sufficient reserve for the entire interval.
            var batteries = SEntMan.System<SharedBatterySystem>();
            batteries.SetMaxCharge(apc, 1_000_000);
            batteries.SetCharge(apc, 1_000_000);
            cpu = _role.Cpu;
            RequestOccupation(apc);
            occupation = _rule.Occupation;
            Assert.That(occupation, Is.Not.Null);
            Assert.That(_role.Cpu, Is.EqualTo(cpu - MalfAiRuleComponent.OccupationCost));
            Assert.That(SEntMan.HasComponent<MalfAiOccupationNodeComponent>(occupation!.Node), Is.True);
            Assert.That(SComp<TransformComponent>(occupation.Node).Anchored, Is.True);
            Assert.That(occupation.Active, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.True);
            RequestOccupation(apc);
            Assert.That(_role.Cpu, Is.EqualTo(cpu - MalfAiRuleComponent.OccupationCost));
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
        });
        await RunSeconds(MalfAiRuleComponent.OccupationWarmup - 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(occupation!.Active, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(occupation!.Active, Is.True);
            Assert.That(occupation.Machines.Keys, Is.EquivalentTo(new[] { machine }));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(medical).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(medical).Powered, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(_core).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(_camera).ExternalCircuitIsolated, Is.False);
        });
        await RunSeconds(65);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<PowerNetworkBatteryComponent>(apc).NetworkBattery.CurrentStorage, Is.Positive,
                "This scenario measures a sustained occupation of a live circuit, not shutdown on battery depletion.");
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
            Assert.That(occupation!.Active, Is.True, "Occupation is sustained, not an ordinary minute-long switch interruption.");
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.False);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(apc);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SEntMan.Deleted(occupation!.Node), Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcComponent>(apc).MainBreakerEnabled, Is.False, "Cleanup cannot silently enable an APC.");
        });
    }

    [Test]
    public async Task PhysicalOccupationResetUsesMultitoolEvenWithSectorSilenceAndPreservesOwnSwitch()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        TimeSpan delay = default;
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.SectorSilence, SEntMan.GetNetEntity(apc)));
            Assert.That(SEntMan.HasComponent<MalfAiSectorSilenceComponent>(apc), Is.True);
            var position = SComp<TransformComponent>(occupation.Node).Coordinates;
            var engineer = SEntMan.SpawnAttachedTo("MobHuman", position);
            var tool = SEntMan.SpawnAttachedTo("Multitool", position);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(engineer, tool), Is.True);
            var verbs = SEntMan.System<SharedVerbSystem>();
            var reset = verbs.GetLocalVerbs(occupation.Node, engineer, typeof(AlternativeVerb))
                .Single(v => v.Text == Loc.GetString("malf-ai-occupation-reset"));
            verbs.ExecuteVerb(reset, engineer, occupation.Node);
            delay = RunningToolAction(engineer, tool, occupation.Node).Args.Delay;
            var expected = new GetToolUseDelayEvent(tool, TimeSpan.FromSeconds(5));
            SEntMan.EventBus.RaiseLocalEvent(engineer, ref expected);
            Assert.That(delay, Is.EqualTo(expected.Delay));
            SEntMan.System<SharedPowerReceiverSystem>().SetPowerDisabled(machine, true);
        });
        await RunSeconds((float) delay.TotalSeconds - 0.25f);
        await Server.WaitAssertion(() => Assert.That(_rule.Occupation, Is.SameAs(occupation)));
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SEntMan.Deleted(occupation.Node), Is.True);
            var receiver = SComp<ApcPowerReceiverComponent>(machine);
            Assert.That(receiver.ExternalCircuitIsolated, Is.False);
            Assert.That(receiver.PowerDisabled, Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiSectorSilenceComponent>(apc), Is.True,
                "The local recovery does not depend on radio contact or clearing another ability.");
        });
    }

    [Test]
    public async Task OccupationNodeCanBeDestroyedByOrdinaryDamage()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<DamageableSystem>().ChangeDamage(occupation.Node,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 200 } });
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SEntMan.Deleted(occupation.Node), Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.True);
            Assert.That(SComp<ApcComponent>(apc).MainBreakerEnabled, Is.True);
            Assert.That(_rule.Links.ContainsKey(apc), Is.True);
        });
    }

    [Test]
    public async Task OccupationRemainsWhileFinalizingAndTransfersMachineLeaseOnVictory()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        await Server.WaitAssertion(() =>
        {
            _rule.HoldDuration = 3;
            StartFinale();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(SEntMan.System<MalfAiRuleSystem>().CanStartOccupation(_rule, _role), Is.False);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.False);
        });
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Takeover);
            Assert.That(_rule.Occupation, Is.Null);
            var blackout = SComp<MalfAiBlackoutComponent>(apc);
            Assert.That(blackout.MajorMachines.ContainsKey(machine), Is.True);
            Assert.That(SComp<MalfAiMachineIsolationComponent>(machine).Owners, Is.EquivalentTo(new object[] { blackout }));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.False);
        });
    }

    [Test]
    public async Task OccupationRejectsNoVacantTileAndNeverChargesAnInvalidTarget()
    {
        var (apc, _, _) = await StartOccupationNetwork();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var turf = SEntMan.System<TurfSystem>();
            var xform = SComp<TransformComponent>(apc);
            var grid = xform.GridUid!.Value;
            var gridComp = SComp<MapGridComponent>(grid);
            var origin = maps.LocalToTile(grid, gridComp, xform.Coordinates);

            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
            {
                if (x == 0 && y == 0)
                    continue;
                if (maps.TryGetTileRef(grid, gridComp, origin + new Vector2i(x, y), out var tile) && !tile.Tile.IsEmpty)
                    SEntMan.SpawnAttachedTo("WallSolid", turf.GetTileCenter(tile));
            }
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var cpu = _role.Cpu;
            Assert.That(SEntMan.System<MalfAiRuleSystem>().CanStartOccupation(_rule, _role, apc), Is.False);
            RequestOccupation(apc);
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(_role.Cpu, Is.EqualTo(cpu));
        });
    }
}
