// Arcane-Start
#nullable enable
using System.Linq;
using Content.Arcane.Client.Achievements;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Achievements;
using Content.Arcane.Shared.Achievements;
using Content.Goobstation.Common.Traits.Components;
using Content.IntegrationTests.Tests.Interaction;
using Content.Medical.Shared.Abductor;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Surgery;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.Materials;
using Content.Server.Suicide;
using Content.Shared.Body;
using Content.Shared.Damage.Components;
using Content.Shared.GameTicking.Events;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Roles;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Content.Medical.Common.Body;
using Content.Medical.Common.Traumas;
using Content.Medical.Shared.Traumas;
using Content.Shared.Armor;
using Content.Shared.FixedPoint;

namespace Content.IntegrationTests.Tests._Arcane;

[EnsureCVar(Side.Server, typeof(ArcaneCVars), nameof(ArcaneCVars.AchievementsEnabled), true)]
public sealed class AchievementRuntimeTest : InteractionTest
{
    private const string MinerAchievement = "LegendaryMiner";
    protected override string PlayerPrototype => "TestArcaneAchievementHuman";
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };
    // This test broadcasts a synthetic round start without changing the ticker's round ID.
    private static PoolSettings LobbyPair => new() { InLobby = true, Fresh = true, Destructive = true };

    [TestPrototypes]
    private const string Prototypes = """
- type: entity
  id: TestArcaneAchievementHuman
  parent: MobHuman
  components:
  - type: InteractionPopup
    successChance: 1
    interactDelay: 0

- type: entity
  id: TestArcaneAchievementRecycler
  parent: Recycler
  components:
  - type: ApcPowerReceiver
    needsPower: false
  - type: Emagged
    emagType: Interaction
  - type: MaterialReclaimer
    powered: true
    enabled: true

- type: entity
  id: TestArcaneAchievementZeroRecycler
  parent: TestArcaneAchievementRecycler
  components:
  - type: MaterialReclaimer
    damageOnEmag:
      types:
        Slash: 0

- type: entity
  id: TestArcaneAchievementHeartSurgery
  components:
  - type: SurgeryOrganCondition
    organ: Heart
""";

    [Test]
    [PairConfig(nameof(LobbyPair))]
    public async Task ProgressIsCappedPersistedAndSentWithoutRevealingLockedSecrets()
    {
        var manager = SEntMan.System<AchievementManager>();
        AchievementPrototype counter = null!;
        AchievementPrototype secret = null!;
        await Server.WaitAssertion(() =>
        {
            Assert.That(manager.IsLoaded(ServerSession!), Is.True);
            counter = SProtoMan.Index<AchievementPrototype>(MinerAchievement);
            secret = SProtoMan.EnumeratePrototypes<AchievementPrototype>().First(p => p.Hidden
                && p.Condition is not Content.Arcane.Server.Achievements.Conditions.AchievementCountCondition
                && p.Condition is not Content.Arcane.Server.Achievements.Conditions.PlaytimeCondition);
            var locked = manager.BuildData(ServerSession!, secret);
            Assert.Multiple(() =>
            {
                Assert.That(locked.Name, Is.Null);
                Assert.That(locked.Description, Is.Null);
                Assert.That(locked.Icon, Is.Null);
            });
        });
        var received = 0;
        await Client.WaitPost(() => CEntMan.System<AchievementsSystem>().Unlocked += data =>
        {
            if (data.Id == counter.ID)
                received++;
        });
        await Server.WaitPost(() =>
        {
            manager.AddProgress(ServerSession!, counter, counter.Condition.Count - 1);
            Assert.That(manager.BuildData(ServerSession!, counter).UnlockedAt, Is.Null);
            manager.AddProgress(ServerSession!, counter, int.MaxValue);
            manager.AddProgress(ServerSession!, counter, int.MaxValue);
        });
        Assert.That(await RunServerTask(() => manager.SaveAll(drain: true)), Is.True);
        var rows = await Server.ResolveDependency<IServerDbManager>().GetAchievementProgressAsync(ServerSession!.UserId);
        var stored = rows.Single(r => r.AchievementId == counter.ID);
        Assert.That(stored.Progress, Is.EqualTo(counter.Condition.Count));
        Assert.That(stored.UnlockedAt, Is.Not.Null);
        await Client.WaitPost(() => CEntMan.System<AchievementsSystem>().RequestState());
        await Pair.ReallyBeIdle(10);
        await Client.WaitAssertion(() =>
        {
            var data = CEntMan.System<AchievementsSystem>().Achievements!;
            Assert.That(data, Is.Not.Null.And.Not.Empty);
            Assert.That(data.Single(d => d.Id == counter.ID).Progress, Is.EqualTo(counter.Condition.Count));
            Assert.That(data.Single(d => d.Id == secret.ID).Name, Is.Null);
            Assert.That(received, Is.EqualTo(1));
            var controller = Client.ResolveDependency<Robust.Client.UserInterface.IUserInterfaceManager>()
                .GetUIController<AchievementsUIController>();
            controller.ToggleWindow();
            controller.ToggleWindow();
        });
        await Server.WaitAssertion(() =>
        {
            PrepareMind();
            var cfg = Server.ResolveDependency<IConfigurationManager>();
            cfg.SetCVar(ArcaneCVars.AchievementsExcludedPresets, "");
            cfg.SetCVar(ArcaneCVars.AchievementsExcludedMaps, "");
            var achievements = SEntMan.System<AchievementSystem>();
            Assert.That(achievements.CanProgress(SPlayer, out _), Is.True);
            SEntMan.System<ServerGameTicker>().ShowRoundEndScoreboard();
            Assert.That(achievements.CanProgress(SPlayer, out _), Is.False);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundStartingEvent(1));
            Assert.That(achievements.CanProgress(SPlayer, out _), Is.True);
        });

        var name = ServerSession!.Name;
        var network = Client.ResolveDependency<IClientNetManager>();
        await Client.WaitPost(() => network.ClientDisconnect("Achievement persistence regression"));
        await Pair.RunTicksSync(20);
        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => network.ClientConnect(null!, 0, name));
        await Pair.RunTicksSync(20);
        await Pair.RunUntilSynced();
        ClientSession = Client.Session!;
        await RunServerTask(async () =>
        {
            await Server.ResolveDependency<UserDbDataManager>().WaitLoadComplete(Server.PlayerMan.GetSessionById(ClientSession.UserId));
            return true;
        });
        await Server.WaitAssertion(() =>
        {
            var session = Server.PlayerMan.GetSessionById(ClientSession.UserId);
            Assert.That(manager.IsLoaded(session), Is.True);
            var restored = manager.BuildData(session, counter);
            Assert.That(restored.Progress, Is.EqualTo(counter.Condition.Count));
            Assert.That(restored.UnlockedAt, Is.EqualTo(stored.UnlockedAt));
        });
    }

    [Test]
    public async Task PhysicalHugRetaliationAndSparseArmourDeductionsWork()
    {
        await Server.WaitAssertion(() =>
        {
            SEntMan.EnsureComponent<SocialAnxietyComponent>(SPlayer);
            var human = SEntMan.SpawnAtPosition("TestArcaneAchievementHuman", SComp<TransformComponent>(SPlayer).Coordinates);
            var helmet = SSpawnAtPosition("ClothingHeadHelmetKendoMen", SComp<TransformComponent>(human).Coordinates);
            Assert.That(Server.System<Content.Shared.Inventory.InventorySystem>().TryEquip(human, helmet, "head"), Is.True);
            // Legacy or custom armor may specify only its nonzero deductions.
            var armor = SComp<ArmorComponent>(helmet);
            var inflicter = SSpawnAtPosition(null, SComp<TransformComponent>(human).Coordinates);
            var traumaInflicter = SEntMan.AddComponent<TraumaInflicterComponent>(inflicter);
            traumaInflicter.AllowArmourDeduction = [TraumaType.Dismemberment, TraumaType.BoneDamage];
            var traumas = Server.System<TraumaSystem>();
            var boneDeduction = armor.TraumaDeductions[TraumaType.BoneDamage];
            Assert.That(boneDeduction, Is.GreaterThan(FixedPoint2.Zero));
            armor.TraumaDeductions.Remove(TraumaType.Dismemberment);
            var missingDeduction = traumas.GetArmourChanceDeduction(human, (inflicter, traumaInflicter), TraumaType.Dismemberment, BodyPartType.Head);
            Assert.That(missingDeduction, Is.EqualTo(FixedPoint2.Zero));
            armor.TraumaDeductions[TraumaType.Dismemberment] = FixedPoint2.Zero;
            Assert.That(traumas.GetArmourChanceDeduction(human, (inflicter, traumaInflicter), TraumaType.Dismemberment, BodyPartType.Head),
                Is.EqualTo(missingDeduction));
            Assert.That(traumas.GetArmourChanceDeduction(human, (inflicter, traumaInflicter), TraumaType.BoneDamage, BodyPartType.Head),
                Is.EqualTo(boneDeduction));
            armor.TraumaDeductions.Remove(TraumaType.Dismemberment);
            // The ordinary physical hug still retains Trauma's trait behavior.
            var retaliation = SComp<Content.Arcane.Server.Traits.SocialAnxietyRetaliationComponent>(SPlayer);
            retaliation.RepeatChance = 1;
            retaliation.WindowUntil = SGameTiming.CurTime + TimeSpan.FromSeconds(30);
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new InteractHandEvent(human, SPlayer));
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(SPlayer), Is.True);
        });
    }

    [Test]
    public async Task RecyclerZeroDamageDoesNotAwardAndDamageOrSuicideNeverGibsTheBody()
    {
        EntityUid newBody = default;
        await Server.WaitAssertion(() =>
        {
            var mind = PrepareMind();
            var zero = SEntMan.SpawnAtPosition("TestArcaneAchievementZeroRecycler", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            var recycler = SEntMan.SpawnAtPosition("TestArcaneAchievementRecycler", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            var system = SEntMan.System<MaterialReclaimerSystem>();
            var manager = SEntMan.System<AchievementManager>();
            Assert.That(system.CanDamageAndGib(recycler, SPlayer,
                SEntMan.GetComponent<Content.Shared.Materials.MaterialReclaimerComponent>(recycler)), Is.True);
            system.Reclaim(zero, SPlayer);
            Assert.That(manager.IsUnlocked(ServerSession!, "FreakWorkplaceAccident"), Is.False);
            system.Reclaim(recycler, SPlayer);
            Assert.That(manager.IsUnlocked(ServerSession!, "FreakWorkplaceAccident"), Is.True);
            Assert.That(SEntMan.HasComponent<BodyComponent>(SPlayer), Is.True);
            newBody = SEntMan.SpawnAtPosition("TestArcaneAchievementHuman", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            SEntMan.System<SharedMindSystem>().TransferTo(mind, newBody);
            Assert.That(SEntMan.System<SuicideSystem>().Suicide(newBody), Is.True);
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(SPlayer), Is.True);
            Assert.That(SEntMan.EntityExists(newBody), Is.True);
            Assert.That(SEntMan.HasComponent<BodyComponent>(newBody), Is.True);
            Assert.That(SEntMan.System<MobStateSystem>().IsDead(newBody), Is.True,
                "The explicit suicide command must not leave a healthy body alive after detaching its mind.");
        });
    }

    private EntityUid PrepareMind()
    {
        var minds = SEntMan.System<SharedMindSystem>();
        var mind = minds.CreateMind(ServerSession!.UserId);
        minds.TransferTo(mind, SPlayer);
        SEntMan.System<SharedRoleSystem>().MindAddJobRole(mind, silent: true, jobPrototype: "Passenger");
        return mind;
    }

    private async Task<T> RunServerTask<T>(Func<Task<T>> action)
    {
        Task<T>? task = null;
        await Server.WaitPost(() => task = action());
        return await task!;
    }
}
// Arcane-End
