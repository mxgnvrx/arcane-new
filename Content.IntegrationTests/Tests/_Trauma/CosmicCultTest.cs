// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Actions;
using Content.Trauma.Server.Antag;
using Content.Trauma.Shared.Antag;
using Content.Trauma.Shared.CosmicCult;
using Content.Trauma.Shared.CosmicCult.Components;
// Arcane-Start
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Trauma.Server.CosmicCult;
using Content.Trauma.Server.CosmicCult.Components;
using Content.Trauma.Shared.CosmicCult.Components.Examine;
using Robust.Shared.Spawners;
// Arcane-End

namespace Content.IntegrationTests.Tests._Trauma;

[Category("GameRuleTests")]
public sealed class CosmicCultTest : InteractionTest
{
    private static readonly EntProtoId Urist = "MobHuman";
    private static readonly ProtoId<AntagSmitePrototype> Smite = "CosmicCultist";
    // Arcane-Start
    private static readonly EntProtoId God = "MobCosmicGod";
    private static readonly EntProtoId GodAnimation = "MobCosmicGodSpawn";
    private static readonly EntProtoId Monument = "MonumentCosmicCult";
    // Arcane-End

    protected override string PlayerPrototype => Urist;

    [SidedDependency(Side.Server)] private AntagVerbSystem _smite = default!;
    [SidedDependency(Side.Server)] private SharedActionsSystem _actions = default!;
    [SidedDependency(Side.Server)] private SharedUserInterfaceSystem _ui = default!;

    /// <summary>
    /// Checks that levelling up the cult works by siphoning entropy.
    /// Can't check the UI from a player's perspective so it's not foolproof.
    /// </summary>
    [Test]
    public async Task CultLevelUpTest()
    {
        await Server.WaitPost(() =>
        {
            _smite.MakeAntag(ServerSession, Smite);
        });

        var cultist = SComp<CosmicCultComponent>(SPlayer);
        Assert.That(cultist.ShopActionEntity, Is.Not.Null);

        var start = cultist.CurrentLevel;

        _actions.SetUseDelay(cultist.SiphonActionEntity, null); // need to spam it
        while (cultist.EntropyBudget < cultist.EntropyForNextLevel)
        {
            await Siphon(cultist);
        }

        await Server.WaitAssertion(() =>
        {
            var shop = cultist.ShopActionEntity!.Value;
            var netShop = SEntMan.GetNetEntity(shop);

            Assert.That(cultist.LevelUpAwaitingConfirmation, "Should be able to level up after siphoning enough entropy");

            var args = new RequestPerformActionEvent(netShop);
            Assert.That(_actions.TryPerformAction(SPlayer, args), $"Failed to use shop action {SEntMan.ToPrettyString(shop)}");
            var msg = new LevelUpconfirmedMessage()
            {
                Actor = SPlayer
            };
            SEntMan.EventBus.RaiseLocalEvent(shop, msg);
            Assert.That(_ui.IsUiOpen(shop, CosmicShopKey.Key, SPlayer), "Shop action did not open the shop");

            Assert.That(!cultist.LevelUpAwaitingConfirmation, "Level up message should have levelled up");
            Assert.That(cultist.CurrentLevel, Is.GreaterThan(start), "Level up did not increase cultist level");
        });
    }

    // Arcane-Start
    [Test]
    public async Task OnlyCurrentMonumentCanWin()
    {
        EntityUid animation = default;
        EntityUid ruleUid = default;
        await Server.WaitAssertion(() =>
        {
            _smite.MakeAntag(ServerSession, Smite);
            var cult = SEntMan.System<CosmicCultRuleSystem>();
            var rule = cult.AssociatedGamerule(SPlayer)!.Value;
            ruleUid = rule.Owner;
            var coordinates = SComp<TransformComponent>(SPlayer).Coordinates;

            // An admin-spawned god is not the successful finale of this rule.
            var god = SEntMan.SpawnEntity(God, coordinates);
            Assert.That(rule.Comp.WinType, Is.EqualTo(CosmicWinType.CrewWin));
            SEntMan.DeleteEntity(god);

            // Removing the current monument must clear its pointer even during component shutdown.
            var monument = SEntMan.SpawnEntity(Monument, coordinates);
            cult.TransferCultAssociation(SPlayer, monument);
            rule.Comp.MonumentInGame = (monument, SComp<MonumentComponent>(monument));
            SEntMan.DeleteEntity(monument);
            Assert.That(rule.Comp.MonumentInGame, Is.Null);

            // Deleting the pending animation also clears the exact monument rather than leaving it active.
            monument = SEntMan.SpawnEntity(Monument, coordinates);
            cult.TransferCultAssociation(SPlayer, monument);
            rule.Comp.MonumentInGame = (monument, SComp<MonumentComponent>(monument));
            var removedAnimation = SEntMan.SpawnEntity(GodAnimation, coordinates);
            var pending = SEntMan.EnsureComponent<CosmicCultAssociatedRuleComponent>(removedAnimation);
            pending.CultGamerule = rule.Owner;
            pending.FinaleAnimation = true;
            rule.Comp.FinaleAnimation = removedAnimation;
            SEntMan.DeleteEntity(removedAnimation);
            Assert.That(rule.Comp.FinaleAnimation, Is.Null);
            Assert.That(rule.Comp.MonumentInGame, Is.Null);
            Assert.That(SEntMan.IsQueuedForDeletion(monument), Is.True);

            // The final cultist dying cannot advance an already max-tier rule.
            rule.Comp.CurrentTier = 3;
            SEntMan.System<MobStateSystem>().ChangeMobState(SPlayer, MobState.Dead);
            cult.UpdateCultData((SPlayer, SComp<CosmicCultComponent>(SPlayer)));
            Assert.That(rule.Comp.CurrentTier, Is.EqualTo(3));
            Assert.That(rule.Comp.TotalCult, Is.Zero);

            // A due animation from a finale with no current monument must not create another god.
            animation = SEntMan.SpawnEntity(GodAnimation, coordinates);
            var association = SEntMan.EnsureComponent<CosmicCultAssociatedRuleComponent>(animation);
            association.CultGamerule = rule.Owner;
            association.FinaleAnimation = true;
            rule.Comp.FinaleAnimation = animation;
            SComp<TimedDespawnComponent>(animation).Lifetime = 0;
        });

        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(animation), Is.False);
            Assert.That(SComp<CosmicCultRuleComponent>(ruleUid).FinaleAnimation, Is.Null);
            Assert.That(SEntMan.EntityQueryEnumerator<CosmicGodComponent>().MoveNext(out _, out _), Is.False);
        });
    }
    // Arcane-End

    private async Task Siphon(CosmicCultComponent cultist)
    {
        var start = cultist.EntropyBudget;

        Assert.That(cultist.SiphonActionEntity, Is.Not.Null);

        var action = SEntMan.GetNetEntity(cultist.SiphonActionEntity);
        Target ??= await SpawnTarget(Urist);

        await Server.WaitAssertion(() =>
        {
            var args = new RequestPerformActionEvent(action.Value, Target.Value);
            Assert.That(_actions.TryPerformAction(SPlayer, args), "Failed to use siphon entropy action");
        });
        await AwaitDoAfters();
        Assert.That(cultist.EntropyBudget, Is.GreaterThan(start), "Siphon action should've increased entropy");
    }
}
