using System.Linq;
using Content.Goobstation.Common.HoloCigar;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Trauma.Common.CCVar;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class MultishotHoloCigarTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task IdenticalPairsKeepTheSingleGunCadence()
    {
        await OverrideCVar(Side.Server, TraumaCVars.SkillsEnabled, false);
        var first = await PlaceInHands("WeaponSubMachineGunDrozd");
        var second = await PickupSecond(first, "WeaponSubMachineGunDrozd");
        var groupSize = 0;
        await Server.WaitAssertion(() =>
        {
            var gun = SComp<GunComponent>(ToServer(first));
            Assert.That(gun.SelectedMode, Is.EqualTo(SelectiveFire.Burst));
            Assert.That(gun.ShotsPerBurstModified, Is.GreaterThan(1));
            groupSize = gun.ShotsPerBurstModified;
        });
        var count = groupSize * 4;
        await SetCombatMode(true);
        await Server.WaitAssertion(() =>
            Assert.That(HandSys.TryDrop(SPlayer, ToServer(second), checkActionBlocker: false), Is.True));
        await RunTicks(5);
        var single = await RecordShots(first, null, count);
        await Server.WaitAssertion(() =>
        {
            Assert.That(HandSys.TryPickupAnyHand(SPlayer, ToServer(second), checkActionBlocker: false), Is.True);
            Assert.That(HandSys.IsHolding(SPlayer, ToServer(first), out var hand), Is.True);
            HandSys.TrySetActiveHand(SPlayer, hand);
        });
        await RunTicks(5);
        var paired = await RecordShots(first, second, count);

        Assert.That(paired.Select(shot => shot.Hand), Is.EqualTo(Enumerable.Range(0, count).Select(i => i / groupSize % 2)));
        for (var i = 0; i < paired.Count; i++)
            Assert.That(paired[i].Tick, Is.EqualTo(single[i].Tick));
    }

    [Test]
    public async Task EmptyPairCleansUpBothArcaneBarrages()
    {
        var first = await PlaceInHands("ArcaneBarrage");
        var second = await PickupSecond(first, "ArcaneBarrage");
        await EquipCigar();
        await SetCombatMode(true);
        var firstUid = ToServer(first);
        var secondUid = ToServer(second);
        await Server.WaitAssertion(() =>
        {
            foreach (var uid in new[] { firstUid, secondUid })
            {
                Assert.That(SGun.UpdateBasicEntityAmmoCount(uid, 0), Is.True);
                Assert.That(SGun.GetAmmoCount(uid), Is.Zero);
            }
        });
        await Pair.RunSeconds(2f);
        await Pair.SyncTicks(targetDelta: 0);
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(
            new RequestShootEvent { Gun = first, Coordinates = TargetCoords }));
        await Server.WaitRunTicks(2); // Process the native queued entity deletions.
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(firstUid), Is.True);
            Assert.That(SEntMan.Deleted(secondUid), Is.True);
        });
    }

    private async Task<List<(int Tick, int Hand)>> RecordShots(NetEntity first, NetEntity? second, int count)
    {
        await Pair.RunSeconds(2f);
        var firstAmmo = SGun.GetAmmoCount(ToServer(first));
        var secondAmmo = second is {} other ? SGun.GetAmmoCount(ToServer(other)) : 0;
        var shots = new List<(int Tick, int Hand)>();
        for (var tick = 0; tick < STiming.TickRate * 8 && shots.Count < count; tick++)
        {
            var bursting = false;
            await Server.WaitAssertion(() =>
                bursting = SComp<GunComponent>(ToServer(first)).BurstActivated ||
                           second is {} offhand && SComp<GunComponent>(ToServer(offhand)).BurstActivated);
            if (!bursting)
                await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(
                    new RequestShootEvent { Gun = first, Coordinates = TargetCoords, Continuous = true }));
            await Server.WaitRunTicks(1);
            await Server.WaitAssertion(() =>
            {
                var a = SGun.GetAmmoCount(ToServer(first));
                var b = second is {} offhand ? SGun.GetAmmoCount(ToServer(offhand)) : 0;
                Assert.That(firstAmmo - a + secondAmmo - b, Is.InRange(0, 1),
                    "A slot may accept at most one shot.");
                if (a < firstAmmo)
                    shots.Add((tick, 0));
                if (b < secondAmmo)
                    shots.Add((tick, 1));
                firstAmmo = a;
                secondAmmo = b;
            });
        }
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new RequestStopShootEvent { Gun = first }));
        await Server.WaitRunTicks(STiming.TickRate);
        Assert.That(shots.Count, Is.EqualTo(count));
        var start = shots[0].Tick;
        return shots.Select(shot => (shot.Tick - start, shot.Hand)).ToList();
    }

    private async Task<NetEntity> PickupSecond(NetEntity first, string prototype)
    {
        await AddAtmosphere();
        TargetCoords = SEntMan.GetNetCoordinates(
            Transform.WithEntityId(SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(8f, 0f)), MapData.MapUid));
        NetEntity second = default;
        await Server.WaitAssertion(() =>
        {
            var item = SSpawnAtPosition(prototype, SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(HandSys.TryPickupAnyHand(SPlayer, item, checkActionBlocker: false), Is.True);
            Assert.That(HandSys.IsHolding(SPlayer, ToServer(first), out var hand), Is.True);
            HandSys.TrySetActiveHand(SPlayer, hand);
            Assert.That(HandSys.GetActiveItem(SPlayer), Is.EqualTo(ToServer(first)));
            foreach (var gun in new[] { ToServer(first), item })
            {
                if (SEntMan.TryGetComponent<ChamberMagazineAmmoProviderComponent>(gun, out var chamber) && chamber.BoltClosed == false)
                {
                    SGun.UseChambered(gun, chamber, SPlayer);
                    Assert.That(chamber.BoltClosed, Is.True);
                }
            }
            second = SEntMan.GetNetEntity(item);
        });
        await RunTicks(5);
        return second;
    }

    private async Task EquipCigar()
    {
        await Server.WaitAssertion(() =>
        {
            var cigar = SSpawnAtPosition("HoloCigar", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(SPlayer, cigar, "mask", force: true), Is.True);
            Assert.That(SHasComp<TheManWhoSoldTheWorldComponent>(SPlayer), Is.True);
        });
        await RunTicks(5);
    }
}
