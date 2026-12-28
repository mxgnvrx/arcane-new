#nullable enable
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Tools;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wires;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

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

    private async Task<(EntityUid[] Apcs, EntityUid First, EntityUid Second, EntityUid Medical, EntityUid Cut)> StartLvOccupationNetwork()
    {
        var (apcs, _) = await StartExtractionNetwork();
        EntityUid first = default, second = default, medical = default, cut = default;
        await Server.WaitAssertion(() =>
        {
            Config.SetCVar(ArcaneCVars.MalfAiOccupationEnabled, true);
            _role.Cpu = 120;
            cut = BuildMajorLvLine()[4];
            first = SpawnMajorLv("Autolathe", 7);
            second = SpawnMajorLv("Protolathe", 6);
            medical = SpawnMajorLv("MedicalTechFab", 5);
            // Do not mock receiver.Provider or NeedsPower. The real LV load is supplied by three
            // captured physical stations' APC batteries. Reserve avoids incidental drain.
            var batteries = SEntMan.System<SharedBatterySystem>();
            foreach (var apc in apcs)
            {
                batteries.SetMaxCharge(apc, 1_000_000);
                batteries.SetCharge(apc, 1_000_000);
            }
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertMajorLvReceiver(first, apcs[0]);
            AssertMajorLvReceiver(second, apcs[0]);
            AssertMajorLvReceiver(medical, apcs[0]);
            Assert.That(((ApcNet) SComp<ApcComponent>(apcs[0]).Net!).Apcs.Select(apc => apc.Owner),
                Is.EquivalentTo(apcs));
        });
        return (apcs, first, second, medical, cut);
    }

    private void RequestOccupation(EntityUid apc)
    {
        var net = SEntMan.GetNetEntity(apc);
        _rule.Window!.HandleMessage(new MalfAiOccupationPreviewMessage(net));
        _rule.Window!.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, net,
            occupationPreviewId: DeceptionState().OccupationPreviewId));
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
    public async Task DisablingOccupationWhilePausedReleasesMachinesBeforeResume()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        await Server.WaitAssertion(() =>
        {
            var uid = Ticker.GetActiveGameRules<MalfAiRuleComponent>().Single().Owner;
            var meta = SEntMan.System<MetaDataSystem>();
            var receiver = SComp<ApcPowerReceiverComponent>(machine);
            Assert.That(receiver.ExternalCircuitIsolated, Is.True);
            meta.SetEntityPaused(uid, true);
            Config.SetCVar(ArcaneCVars.MalfAiOccupationEnabled, false);
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(receiver.ExternalCircuitIsolated, Is.False);
            Config.SetCVar(ArcaneCVars.MalfAiOccupationEnabled, true);
            meta.SetEntityPaused(uid, false);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(occupation.Node), Is.True);
            Assert.That(_rule.Occupation, Is.Null);
        });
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
    public async Task WrenchCannotResetOccupationButLossOfAnchoringStillReleasesMachines()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        EntityUid guard = default;
        await Server.WaitAssertion(() =>
        {
            guard = FindOccupationGuard(occupation);
            var position = SComp<TransformComponent>(occupation.Node).Coordinates;
            var engineer = SEntMan.SpawnAttachedTo("MobHuman", position);
            var wrench = SEntMan.SpawnAttachedTo("Wrench", position);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(engineer, wrench), Is.True);
            Assert.That(SEntMan.System<SharedInteractionSystem>().InteractUsing(engineer, wrench, occupation.Node, position),
                Is.False);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);
            SEntMan.System<SharedTransformSystem>().Unanchor(occupation.Node);
            Assert.That(SComp<TransformComponent>(occupation.Node).Anchored, Is.False);
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(occupation.Node), Is.True);
            Assert.That(SEntMan.Deleted(guard), Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiOccupiedApcComponent>(apc), Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.True);
        });
    }

    [Test]
    public async Task DrainingTheAnchorBatteryEndsBothOccupationAndBastion()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Bastion, SEntMan.GetNetEntity(apc)));
            Assert.That(_rule.Bastion?.Apc, Is.EqualTo(apc));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);
            SEntMan.System<SharedBatterySystem>().SetCharge(apc, 0);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcComponent>(apc).MainBreakerEnabled, Is.True);
            Assert.That(SComp<PowerNetworkBatteryComponent>(apc).NetworkBattery.CurrentStorage, Is.Zero);
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SEntMan.Deleted(occupation.Node), Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
            Assert.That(_rule.Bastion, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(_core), Is.False);
            Assert.That(SEntMan.HasComponent<MalfAiBastionComponent>(apc), Is.False);
        });
    }

    [Test]
    public async Task OccupationCannotFollowItsLastMachineToAnotherGrid()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        var other = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.True);
            var transform = SEntMan.System<SharedTransformSystem>();
            transform.Unanchor(machine);
            transform.SetCoordinates(machine, other.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            Assert.That(transform.AnchorEntity(machine), Is.True);
            Assert.That(SComp<TransformComponent>(machine).GridUid, Is.EqualTo(other.Grid.Owner));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SEntMan.Deleted(occupation.Node), Is.True);
            Assert.That(SEntMan.HasComponent<MalfAiMachineIsolationComponent>(machine), Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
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
    public async Task OccupationNodeCanBeShotFromRangeWithoutBlockingPassageOrAdjacentApcAccess()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        EntityUid shooter = default, laser = default, bullet = default;
        Vector2 shotDir = default;
        FixedPoint2 damageAfterLaser = FixedPoint2.Zero;

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var xforms = SEntMan.System<SharedTransformSystem>();
            var turf = SEntMan.System<TurfSystem>();
            var physics = SEntMan.System<SharedPhysicsSystem>();
            var interaction = SEntMan.System<SharedInteractionSystem>();
            var gridComp = SComp<MapGridComponent>(occupation.Grid);
            var nodeCoords = SComp<TransformComponent>(occupation.Node).Coordinates;
            var apcCoords = SComp<TransformComponent>(apc).Coordinates;
            var nodeTile = maps.LocalToTile(occupation.Grid, gridComp, nodeCoords);

            Assert.That(turf.IsTileBlocked(occupation.Grid, nodeTile, CollisionGroup.MobMask, gridComp), Is.False,
                "The occupation relay must not block mob passage on its tile.");

            var nodeFixture = SComp<FixturesComponent>(occupation.Node).Fixtures["fix1"];
            Assert.That(nodeFixture.Hard, Is.True);
            Assert.That(nodeFixture.CollisionMask, Is.EqualTo((int) CollisionGroup.None));
            Assert.That(nodeFixture.CollisionLayer, Is.EqualTo((int) CollisionGroup.TabletopMachineLayer));

            var apcMap = xforms.ToMapCoordinates(apcCoords);
            var nodeMap = xforms.ToMapCoordinates(nodeCoords);
            var fromApc = nodeMap.Position - apcMap.Position;
            Assert.That(fromApc.Length(), Is.EqualTo(1f).Within(0.05f));

            var engineer = SEntMan.SpawnAttachedTo("MobHuman", nodeCoords.Offset(Vector2.Normalize(fromApc)));
            var mobFixture = SComp<FixturesComponent>(engineer).Fixtures["fix1"];
            Assert.That(mobFixture.CollisionMask & nodeFixture.CollisionLayer, Is.Zero);
            Assert.That(nodeFixture.CollisionMask & mobFixture.CollisionLayer, Is.Zero);

            var engineerMap = xforms.ToMapCoordinates(SComp<TransformComponent>(engineer).Coordinates);
            var toApc = apcMap.Position - engineerMap.Position;
            var opaqueHits = physics.IntersectRay(
                engineerMap.MapId,
                new CollisionRay(engineerMap.Position, Vector2.Normalize(toApc), (int) CollisionGroup.Opaque),
                toApc.Length(),
                engineer,
                returnOnFirstHit: false).ToList();
            Assert.That(opaqueHits, Is.Not.Empty);
            Assert.That(opaqueHits[0].HitEntity, Is.EqualTo(occupation.Node));
            Assert.That(interaction.InRangeUnobstructed(engineer, apc), Is.True,
                "An engineer must still be able to reach the adjacent APC through the relay's tile.");
            SEntMan.DeleteEntity(engineer);

            Vector2[] directions = [new(0, -1), new(0, 1), new(1, 0), new(-1, 0)];
            EntityCoordinates shooterCoords = default;
            var foundLane = false;
            foreach (var dir in directions)
            {
                var candidate = nodeCoords.Offset(dir * 4f);
                var candidateMap = xforms.ToMapCoordinates(candidate);
                var delta = nodeMap.Position - candidateMap.Position;
                var candidateDir = Vector2.Normalize(delta);
                var blocked = physics.IntersectRayWithPredicate(
                    candidateMap.MapId,
                    new CollisionRay(candidateMap.Position, candidateDir,
                        (int) (CollisionGroup.Opaque | CollisionGroup.BulletImpassable | CollisionGroup.Impassable)),
                    delta.Length(),
                    uid => uid == occupation.Node,
                    returnOnFirstHit: true).Any();
                if (blocked)
                    continue;

                shooterCoords = candidate;
                shotDir = candidateDir;
                foundLane = true;
                break;
            }

            Assert.That(foundLane, Is.True, "Expected a clear firing lane longer than guard radius.");
            var shooterTile = maps.LocalToTile(occupation.Grid, gridComp, shooterCoords);
            if (!maps.TryGetTileRef(occupation.Grid, gridComp, shooterTile, out var existing) || existing.Tile.IsEmpty)
                maps.SetTile((occupation.Grid, gridComp), shooterTile, maps.GetTileRef(occupation.Grid, gridComp, nodeTile).Tile);

            shooter = SEntMan.SpawnAttachedTo("MobHuman", shooterCoords);
            Assert.That((xforms.ToMapCoordinates(SComp<TransformComponent>(shooter).Coordinates).Position - nodeMap.Position).Length(),
                Is.GreaterThan(MalfAiRuleSystem.OccupationGuardRadius));

            laser = SEntMan.SpawnAttachedTo("BulletLaser", SComp<TransformComponent>(shooter).Coordinates);
            SEntMan.System<SharedGunSystem>().ShootProjectile(laser, shotDir, Vector2.Zero, shooter, shooter);
        });

        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var damage = SEntMan.System<DamageableSystem>();
            Assert.That(SEntMan.Deleted(laser), Is.True, "BulletLaser fired from >3 tiles must hit the relay.");
            damageAfterLaser = damage.GetTotalDamage(occupation.Node);
            Assert.That(damageAfterLaser, Is.GreaterThan(FixedPoint2.Zero));

            bullet = SEntMan.SpawnAttachedTo("BulletRifle", SComp<TransformComponent>(shooter).Coordinates);
            SEntMan.System<SharedGunSystem>().ShootProjectile(bullet, shotDir, Vector2.Zero, shooter, shooter);
        });

        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var damage = SEntMan.System<DamageableSystem>();
            Assert.That(SEntMan.Deleted(bullet), Is.True, "Ballistic projectile fired from >3 tiles must hit the relay.");
            Assert.That(damage.GetTotalDamage(occupation.Node), Is.GreaterThan(damageAfterLaser));
        });

        for (var shot = 0; shot < 16; shot++)
        {
            var destroyed = false;
            await Server.WaitAssertion(() =>
            {
                destroyed = SEntMan.Deleted(occupation.Node);
                if (destroyed)
                    return;

                var round = SEntMan.SpawnAttachedTo("BulletRifle", SComp<TransformComponent>(shooter).Coordinates);
                SEntMan.System<SharedGunSystem>().ShootProjectile(round, shotDir, Vector2.Zero, shooter, shooter);
            });

            if (destroyed)
                break;

            await RunTicksSync(2);
        }

        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(occupation.Node), Is.True);
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).ExternalCircuitIsolated, Is.False);
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.True);
            Assert.That(SComp<ApcComponent>(apc).MainBreakerEnabled, Is.True);
        });
    }

    [Test]
    public async Task OccupationRemainsWhileFinalizingAndTransfersMachineLeaseOnVictory()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        var occupation = await ActivateOccupation(apc);
        await Server.WaitAssertion(() =>
        {
            _rule.TransmissionDuration = 3;
            StartFinale();
            Assert.That(_rule.Finalizing, Is.True);
            Assert.That(SEntMan.System<MalfAiRuleSystem>().CanStartOccupation(_rule, _role), Is.False);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
            var blackout = SComp<MalfAiBlackoutComponent>(apc);
            Assert.That(SComp<MalfAiMachineIsolationComponent>(machine).Owners,
                Is.EquivalentTo(new object[] { occupation, blackout }));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.False);
        });
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.Occupation, Is.Null);
            var blackout = SComp<MalfAiBlackoutComponent>(apc);
            Assert.That(blackout.MajorMachines.ContainsKey(machine), Is.True);
            Assert.That(SComp<MalfAiMachineIsolationComponent>(machine).Owners, Is.EquivalentTo(new object[] { blackout }));
            Assert.That(SComp<ApcPowerReceiverComponent>(machine).Powered, Is.False);
        });
    }

    [Test]
    public async Task OccupationPreviewSeizesActualLvMachinesAndNeverRetargetsAfterCommit()
    {
        var (apcs, first, second, medical, cut) = await StartLvOccupationNetwork();
        MalfAiOccupation? occupation = null;
        EntityUid lateMachine = default;
        await Server.WaitAssertion(() =>
        {
            var sys = SEntMan.System<MalfAiRuleSystem>();
            Assert.That(sys.TryGetOccupationPreview(_rule, _role, apcs[0], out var machines, out var sources), Is.True);
            Assert.That(machines, Is.EquivalentTo(new[] { first, second }));
            Assert.That(sources, Is.EquivalentTo(apcs));
            RequestOccupation(apcs[0]);
            occupation = _rule.Occupation;
            Assert.That(occupation, Is.Not.Null);
            Assert.That(occupation!.Plan.Select(x => x.Uid), Is.EquivalentTo(machines));
            lateMachine = SpawnMajorLv("CircuitImprinter", 8);
        });
        await RunSeconds(MalfAiRuleComponent.OccupationWarmup + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.SameAs(occupation));
            Assert.That(occupation!.Active, Is.True);
            Assert.That(occupation.Machines.Keys, Is.EquivalentTo(new[] { first, second }));
            foreach (var uid in new[] { first, second })
            {
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).Powered, Is.False);
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).ExternalCircuitIsolated, Is.True);
            }
            foreach (var uid in new[] { medical, lateMachine })
            {
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).ExternalCircuitIsolated, Is.False);
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).Powered, Is.True);
            }
            SEntMan.DeleteEntity(cut);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SEntMan.Deleted(occupation!.Node), Is.True);
            foreach (var uid in new[] { first, second })
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).ExternalCircuitIsolated, Is.False);
            foreach (var apc in apcs)
                Assert.That(SEntMan.HasComponent<MalfAiOccupiedApcComponent>(apc), Is.False);
            // Physical wiring, not the departed attack, determines whether power is available.
            SpawnMajorLv("CableApcExtension", 4);
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(first).Powered, Is.True);
            Assert.That(SComp<ApcPowerReceiverComponent>(second).Powered, Is.True);
            Assert.That(_rule.Occupation, Is.Null);
        });
    }

    [Test]
    public async Task OccupationLvWarmupStopsWhenAnotherFeederIsRepaired()
    {
        var (apcs, first, second, _, _) = await StartLvOccupationNetwork();
        TimeSpan delay = default;
        await Server.WaitAssertion(() =>
        {
            RequestOccupation(apcs[0]);
            Assert.That(_rule.Occupation, Is.Not.Null);
            var (engineer, tool) = StartRepairAt(apcs[1]);
            delay = RunningToolAction(engineer, tool, apcs[1]).Args.Delay;
        });
        await RunSeconds((float) delay.TotalSeconds + 0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(_rule.Links.ContainsKey(apcs[1]), Is.False);
            Assert.That(_rule.Links.ContainsKey(apcs[0]), Is.True);
            foreach (var uid in new[] { first, second })
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).ExternalCircuitIsolated, Is.False);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OccupationLvLeaseTransfersToTransmissionAndReleasesOnContainment(bool loseController)
    {
        var (apcs, first, second, _, _) = await StartLvOccupationNetwork();
        var occupation = await ActivateOccupation(apcs[0]);
        await Server.WaitAssertion(() =>
        {
            var examine = SEntMan.System<ExamineSystemShared>();
            var inspector = SEntMan.SpawnAtPosition("MobHuman", SComp<TransformComponent>(first).Coordinates);
            var occupationText = examine.GetExamineText(first, inspector).ToString();
            Assert.That(occupationText, Does.Contain(Loc.GetString("malf-ai-major-device-examine"))
                .And.Not.Contain(Loc.GetString("malf-ai-major-device-examine-finale", ("sources", apcs.Length))));
            SEntMan.DeleteEntity(inspector);

            _rule.TransmissionDuration = 1;
            StartFinale();
            Assert.That(_rule.Finalizing, Is.True);
        });
        await RunSeconds(2);
        MalfAiBlackoutComponent? blackout = null;
        var contained = false;
        await Server.WaitAssertion(() =>
        {
            AssertVictory(MalfAiRoute.Extraction);
            Assert.That(_rule.Occupation, Is.Null);
            var primary = apcs.Single(uid => SEntMan.HasComponent<MalfAiBlackoutComponent>(uid));
            blackout = SComp<MalfAiBlackoutComponent>(primary);
            Assert.That(blackout.FullDomain, Is.True);
            Assert.That(blackout.SourceApcs, Is.EquivalentTo(apcs));
            foreach (var uid in new[] { first, second })
            {
                Assert.That(blackout.MajorMachines.ContainsKey(uid), Is.True);
                Assert.That(SComp<MalfAiMachineIsolationComponent>(uid).Owners, Is.EquivalentTo(new object[] { blackout }));
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).Powered, Is.False);
            }

            var examine = SEntMan.System<ExamineSystemShared>();
            var linkHint = Loc.GetString("malf-ai-major-device-examine");
            var finaleHint = Loc.GetString("malf-ai-major-device-examine-finale", ("sources", apcs.Length));
            foreach (var uid in new[] { first, second })
            {
                Assert.That(SComp<MalfAiMachineIsolationComponent>(uid).Owners, Is.EquivalentTo(new object[] { blackout! }));
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).Powered, Is.False);

                var inspector = SEntMan.SpawnAtPosition("MobHuman", SComp<TransformComponent>(uid).Coordinates);
                var text = examine.GetExamineText(uid, inspector).ToString();
                Assert.That(text, Does.Contain(finaleHint).And.Not.Contain(linkHint));
                SEntMan.DeleteEntity(inspector);
            }

            // Committed links stay live after transmission. Every feeder can be repaired before
            // the next wave, without needing to create a separate station-owned reset.
            var hands = SEntMan.System<SharedHandsSystem>();
            var wires = SEntMan.System<SharedWiresSystem>();
            var verbs = SEntMan.System<SharedVerbSystem>();
            var repairLabel = Loc.GetString("malf-ai-repair");
            var resetLabel = Loc.GetString("malf-ai-crisis-reset");
            foreach (var apc in apcs)
            {
                var coords = SComp<TransformComponent>(apc).Coordinates;
                var engineer = SEntMan.SpawnAttachedTo("MobHuman", coords);
                var tool = SEntMan.SpawnAttachedTo("Multitool", coords);
                Assert.That(hands.TryPickupAnyHand(engineer, tool), Is.True);

                var panel = SComp<WiresPanelComponent>(apc);
                if (!panel.Open)
                    Assert.That(wires.TogglePanel(apc, panel, true), Is.True);

                var options = verbs.GetLocalVerbs(apc, engineer, typeof(AlternativeVerb));
                Assert.That(options.Count(v => v.Text == repairLabel), Is.EqualTo(1));
                Assert.That(options.Any(v => v.Text == resetLabel), Is.False);
                SEntMan.DeleteEntity(tool);
                SEntMan.DeleteEntity(engineer);
            }

            if (loseController)
            {
                Remove(_brain);
                Insert(SpawnAtCenter("Intellicard"));
                SEntMan.QueueDeleteEntity(_core);
                contained = true;
            }
            else
            {
                // Even the other feeder in this shared domain releases that domain's isolation.
                // Only cutting the last actual signal source also contains the reinforcements.
                var secondary = apcs.First(uid => uid != blackout!.Owner);
                contained = GetSignalSources().Single() == secondary;
                var breakerAttempt = new ApcToggleMainBreakerAttemptEvent();
                SEntMan.EventBus.RaiseLocalEvent(secondary, ref breakerAttempt);
                Assert.That(breakerAttempt.Cancelled, Is.False);
                SEntMan.System<ApcSystem>().ApcToggleBreaker(secondary);
            }
        });
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Crisis, Is.EqualTo(contained ? MalfAiCrisisOutcome.Contained : MalfAiCrisisOutcome.Pending));
            Assert.That(_rule.Outcome, Is.EqualTo(MalfAiOutcome.Won));
            if (loseController)
            {
                Assert.That(SEntMan.Deleted(_core), Is.True);
                Assert.That(_rule.Links, Is.Empty);
                Assert.That(apcs.Any(uid => SEntMan.HasComponent<MalfAiLinkedComponent>(uid)), Is.False);
            }
            var examine = SEntMan.System<ExamineSystemShared>();
            var linkHint = Loc.GetString("malf-ai-major-device-examine");
            var finaleHint = Loc.GetString("malf-ai-major-device-examine-finale", ("sources", apcs.Length));
            foreach (var uid in new[] { first, second })
            {
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).ExternalCircuitIsolated, Is.False);
                Assert.That(SEntMan.HasComponent<MalfAiMachineIsolationComponent>(uid), Is.False);
                Assert.That(SComp<ApcPowerReceiverComponent>(uid).Powered, Is.True);

                var inspector = SEntMan.SpawnAtPosition("MobHuman", SComp<TransformComponent>(uid).Coordinates);
                var text = examine.GetExamineText(uid, inspector).ToString();
                Assert.That(text, Does.Not.Contain(finaleHint).And.Not.Contain(linkHint));
                SEntMan.DeleteEntity(inspector);
            }
            Assert.That(apcs.Any(uid => SEntMan.HasComponent<MalfAiBlackoutSourceComponent>(uid)), Is.False);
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
