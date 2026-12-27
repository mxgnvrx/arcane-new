// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Station.Systems;
using Content.Shared.Antag;
using Content.Shared.Antag.Components;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Rules.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Station.Components;
using Content.Trauma.Server.BloodCult.Objectives;
using Content.Trauma.Shared.BloodCult;
using Content.Trauma.Shared.BloodCult.Constructs.SoulShard;
using Content.Trauma.Shared.BloodCult.Gamerule;
using Content.Trauma.Shared.BloodCult.Runes;
using Robust.Shared.Map;
using Robust.Shared.Player;
using System.Linq;

// Arcane-Start
using Content.Server.Ghost;
using Content.Shared.GameTicking.Components;
using Content.Trauma.Shared.BloodCult.Runes.Rending;
using Content.Trauma.Shared.BloodCult.Spells;
using Content.Trauma.Shared.Wizard.Teleport;
using Robust.Shared.Timing;
// Arcane-End

namespace Content.IntegrationTests.Tests._Trauma;

[Category("GameRuleTests")]
public sealed class BloodCultTest : InteractionTest
{
    private static readonly EntProtoId CultRuneOffering = "CultRuneOffering";
    // Arcane-Start
    private static readonly EntProtoId CultRuneRending = "CultRuneDimensionalRending";
    private static readonly EntProtoId NarSieSpawn = "MobNarsieSpawn";
    private static readonly EntProtoId CultRuneSummoning = "CultRuneSummoning";
    // Arcane-End
    private static readonly EntProtoId Dagger = "RitualDagger";
    private static readonly EntProtoId GameRule = "BloodCult";
    private static readonly EntProtoId TestStation = "TestStation";
    private static readonly EntProtoId Urist = "MobHuman";
    private static readonly ProtoId<AntagSpecifierPrototype> CultistSpecifier = "BloodCultist";
    private static readonly ProtoId<AntagSpecifierPrototype> ConstructSpecifier = "BloodCultConstruct";

    protected override string PlayerPrototype => Urist; // needs bloodstream and stuff

    [SidedDependency(Side.Server)] private AntagSelectionSystem _antag = default!;
    [SidedDependency(Side.Server)] private BloodCultSystem _cult = default!;
    [SidedDependency(Side.Server)] private CultRuneSystem _rune = default!;
    [SidedDependency(Side.Server)] private GameTicker _ticker = default!;
    [SidedDependency(Side.Server)] private ServerStationSystem _station = default!;
    [SidedDependency(Side.Server)] private SharedMindSystem _mind = default!;

    [Test]
    public async Task CultConversionTest()
    {
        var coords = SEntMan.GetCoordinates(PlayerCoords);

        var specifier = SProtoMan.Index(CultistSpecifier);

        var dummies = await Server.AddDummySessions(2);
        // Arcane-Start
        BloodCultRuleComponent testedRule = default!;
        EntityUid originalBody = default;
        EntityUid replacementBody = default;
        // Arcane-End
        await Server.WaitPost(() =>
        {
            var (helper, helperMind) = SpawnWithMind(dummies[0], coords);

            var (antag, rule) = StartRule();

            // spawned after starting the rule so its not picked to be sacrificed
            var (initiate, initiateMind) = SpawnWithMind(dummies[1], coords);

            Assert.That(_antag.IsEntityValid(SPlayer, specifier), "Player entity somehow wasnt valid");
            Assert.That(_antag.IsSessionValid(ServerSession, antag, specifier), "Session wasnt valid for some reason");

            Assert.That(_antag.TryAssignNextAvailableAntag(antag, ServerSession, checkPref: false), "Couldn't give the main player cultist antag");
            Assert.That(_antag.TryAssignNextAvailableAntag(antag, dummies[0], checkPref: false), "Couldn't give the helper player cultist antag");

            var cultistMinds = _antag.GetAntagIdentifiers(antag).Select(tuple => tuple.Item1).ToList();
            Assert.That(cultistMinds.Count, Is.EqualTo(2), "Wrong number of cultists picked, expected 1 leader and 1 cultist");

            Assert.That(SHasComp<BloodCultistComponent>(SPlayer), "Main player did not get cultist");
            Assert.That(SHasComp<BloodCultistComponent>(helper), "Helper player did not cultist");
            Assert.That(!SHasComp<BloodCultistComponent>(initiate), "Initiate player wrongly got cultist");
            Assert.That(SComp<BloodCultMemberComponent>(SPlayer).Rule, Is.EqualTo(antag.Owner));

            Assert.That(initiate, Is.Not.EqualTo(rule.OfferingTarget), "Can't convert the sacrifice target!");

            // spawn the rune to convert with
            var rune = SSpawn(CultRuneOffering, coords);
            var runeComp = SComp<CultRuneComponent>(rune);

            // convert the inititate
            Assert.That(_rune.InvokeRune((rune, runeComp), SPlayer), Is.Null, "Failed to invoke the offering rune!");

            Assert.That(SHasComp<BloodCultistComponent>(initiate));

            Assert.That(_antag.GetAntagIdentifiers(antag).Count(), Is.EqualTo(3), "Conversion didn't work");

            // Arcane-Start: A paid summoning invocation offers one destination selection.
            Transform.SetCoordinates(initiate, coords.Offset(new(2f, 0f)));
            var summoningRune = SSpawn(CultRuneSummoning, coords);
            var summoningComp = SComp<CultRuneComponent>(summoningRune);
            var ui = SEntMan.System<SharedUserInterfaceSystem>();
            var key = WizardTeleportUiKey.Key;
            Assert.That(ui.TryOpenUi(summoningRune, key, SPlayer), Is.False);
            Assert.That(_rune.InvokeRune((summoningRune, summoningComp), SPlayer), Is.Null);
            Assert.That(ui.IsUiOpen(summoningRune, key, SPlayer), Is.True);

            var selection = new WizardTeleportLocationSelectedMessage(SEntMan.GetNetEntity(initiate))
            {
                Actor = SPlayer,
                UiKey = key,
            };
            ui.RaiseUiMessage(summoningRune, key, selection);
            Assert.That(Transform.GetWorldPosition(initiate), Is.EqualTo(Transform.GetWorldPosition(summoningRune)));
            Assert.That(ui.IsUiOpen(summoningRune, key, SPlayer), Is.False);
            Assert.That(ui.TryGetUiState<WizardTeleportState>(summoningRune, key, out _), Is.False);
            Assert.That(ui.TryOpenUi(summoningRune, key, SPlayer), Is.False);
            SDel(summoningRune);
            // Arcane-End

            // Arcane-Start: Losing a member must not defeat a different, unpopulated cult.
            Assert.That(_ticker.StartGameRule(GameRule, out var other), Is.True);
            var otherRule = other!.Value.Owner;
            var otherCult = SComp<BloodCultRuleComponent>(otherRule);
            SRemComp<BloodCultistComponent>(helper);
            Assert.That(rule.Cultists, Does.Not.Contain(helper));
            Assert.That(rule.WinCondition, Is.EqualTo(CultWinCondition.Draw));
            Assert.That(otherCult.WinCondition, Is.EqualTo(CultWinCondition.Draw));

            // EndGameRule removes GameRuleComponent, but the cult's roster must still be cleaned up.
            otherCult.Cultists.Add(initiate);
            otherCult.Cultists.Add(initiate);
            Assert.That(_ticker.EndGameRule(other.Value.AsNullable()), Is.True);
            Assert.That(SHasComp<GameRuleComponent>(otherRule), Is.False);
            SRemComp<BloodCultistComponent>(initiate);
            Assert.That(otherCult.Cultists, Is.Empty);
            Assert.That(otherCult.WinCondition, Is.EqualTo(CultWinCondition.Draw));
            // The final living cultist changes bodies; its roster entry and spell UI must be restored.
            testedRule = rule;
            originalBody = SPlayer;
            replacementBody = SSpawn(Urist, coords);
            var mainMind = _mind.GetMind(originalBody)!.Value;
            var spells = SComp<BloodCultSpellsComponent>(mainMind);
            _mind.TransferTo(mainMind, replacementBody);
            Assert.That(rule.Cultists, Is.EqualTo(new[] { replacementBody }));
            Assert.That(SComp<BloodCultMemberComponent>(replacementBody).Rule, Is.EqualTo(antag.Owner));
            Assert.That(SComp<BloodCultSpellsComponent>(mainMind), Is.Not.SameAs(spells));
            Assert.That(rule.WinCondition, Is.EqualTo(CultWinCondition.Draw));
            SDel(otherRule);
            // Arcane-End

            SDel(initiateMind);
            SDel(helperMind);
            SDel(rune);
            SDel(initiate);
            SDel(helper);
        });

        // Arcane-Start
        await RunTicks(1);
        await Server.WaitPost(() =>
        {
            Assert.That(testedRule.WinCondition, Is.EqualTo(CultWinCondition.Draw));
            var mainMind = _mind.GetMind(replacementBody)!.Value;
            Assert.That(SHasComp<BloodCultSpellsComponent>(mainMind));
            _mind.TransferTo(mainMind, originalBody);
            SDel(replacementBody);

            SRemComp<BloodCultistComponent>(originalBody);
            Assert.That(testedRule.Cultists, Is.Empty);
        });
        await RunTicks(1);
        await Server.WaitPost(() =>
        {
            Assert.That(testedRule.WinCondition, Is.EqualTo(CultWinCondition.Failure));
            var mainMind = _mind.GetMind(originalBody)!.Value;
            Assert.That(SHasComp<BloodCultSpellsComponent>(mainMind), Is.False);
            SDel(mainMind);
            SDel(testedRule.Owner);
        });
        // Arcane-End

        /*
        var dagger = SSpawn(Dagger, coords);
        Hands.TryPickupAnyHand(cultist, dagger);

        Assert.That(SEntMan.Count<CultRuneDrawingComponent>(), Is.Zero);

        // start the rune

        Assert.That(SEntMan.Count<CultRuneComponent>(), Is.Zero);
        Assert.That(SEntMan.Count<CultRuneDrawingComponent>(), Is.EqualTo(1), "drawing rune should have worked");

        // draw it

        Assert.That(SEntMan.Count<CultRuneComponent>(), Is.EqualTo(1), "drawing rune should have worked");
        var rune = GetFirst<CultRuneComponent>();
        */
    }

    /// <summary>
    /// Checks that a cult starts with an offering target and enough ritual sites.
    /// </summary>
    [Test]
    public async Task CultStartTest()
    {
        try
        {
        var coords = SEntMan.GetCoordinates(PlayerCoords);

        var specifier = SProtoMan.Index(CultistSpecifier);

        var dummies = await Server.AddDummySessions(5); // Arcane-Edit: AddDummySession() > AddDummySessions(5)

        await Server.WaitAssertion(() =>
        {
            AssignMind(ServerSession, SPlayer);

            var (antag, rule) = StartRule();
            Assert.That(rule.OfferingTarget, Is.EqualTo(SPlayer), "Blood cult rule didn't pick an offering target");
            Assert.That(SComp<BloodCultTargetComponent>(SPlayer).Rule, Is.EqualTo(rule.Owner)); // Arcane
            Assert.That(rule.RitualAreas.Count, Is.EqualTo(rule.AreaCount), "Blood cult rule didn't start with enough ritual areas");

            var (mob, mind) = SpawnWithMind(dummies[0], coords); // Arcane-Edit: dummy > dummies[0]
            // force set it since the test playercount is too low for 3 cultists naturally
            _antag.ForceMakeAntag(dummies[0], antag, specifier); // Arcane-Edit: dummy > dummies[0]

            Assert.That(_antag.GetAntagIdentifiers(antag).Count, Is.EqualTo(1));
            Assert.That(_cult.GetRule(mob)?.Owner, Is.EqualTo(rule.Owner), "Cultist did not get its cult rule set");
            Assert.That(mind.Comp.Objectives.Count, Is.EqualTo(2), "Wrong number of objectives assigned to mind of {mind.Comp.CharacterName}");
            var obj = FindObjectiveWith<KillTargetCultComponent>(mind.Comp);
            Assert.That(SName(obj), Does.Contain(SName(SPlayer)), "Sacrifice objective does not include the target's name");
            // Arcane-Start: Verify the actual authoritative spawn and deadline without waiting.
            var (observerCultist, observerMind) = SpawnWithMind(dummies[1], coords);
            _antag.ForceMakeAntag(dummies[1], antag, specifier);
            var ghost = SEntMan.System<GhostSystem>().SpawnGhost(observerMind.AsNullable(), coords.Offset(new(8, 0)), canReturn: true);
            Assert.That(ghost, Is.Not.Null);
            Assert.That(dummies[1].AttachedEntity, Is.EqualTo(ghost));

            // Give the second rule its own eligible sacrifice target on the existing station.
            var (otherTarget, otherTargetMind) = SpawnWithMind(dummies[2], coords);
            Assert.That(_ticker.StartGameRule(GameRule, out var other), Is.True);
            var otherAntag = new Entity<AntagSelectionComponent>(other!.Value.Owner, SComp<AntagSelectionComponent>(other.Value));
            var otherRule = SComp<BloodCultRuleComponent>(other.Value);
            Assert.That(otherRule.OfferingTarget, Is.EqualTo(otherTarget));
            var (otherCultist, otherMind) = SpawnWithMind(dummies[3], coords);
            _antag.ForceMakeAntag(dummies[3], otherAntag, specifier);

            // The marker owns transform notifications and preserves the deadline off station.
            var targetMarker = SComp<BloodCultTargetComponent>(otherTarget);
            Assert.That(targetMarker.Rule, Is.EqualTo(otherRule.Owner));
            var metadata = SEntMan.System<MetaDataSystem>();
            metadata.RemoveFlag(otherTarget, MetaDataFlags.ExtraTransformEvents);
            Assert.That(SComp<MetaDataComponent>(otherTarget).Flags.HasFlag(MetaDataFlags.ExtraTransformEvents), Is.True);

            var originalCoords = SComp<TransformComponent>(otherTarget).Coordinates;
            var offStation = MapSystem.CreateGridEntity(MapData.MapId);
            Transform.SetCoordinates(offStation, new EntityCoordinates(MapData.MapUid, new Vector2(30f, 0f)));
            MapSystem.SetTile(offStation, Vector2i.Zero, new Tile(TileMan["Plating"].TileId));
            var exileTime = Server.ResolveDependency<IGameTiming>().CurTime;
            Transform.SetCoordinates(otherTarget, new EntityCoordinates(offStation, new Vector2(0.5f, 0.5f)));
            Assert.That(SComp<TransformComponent>(otherTarget).GridUid, Is.EqualTo(offStation.Owner));
            Assert.That(targetMarker.NextExiled, Is.EqualTo(exileTime + targetMarker.ExileTime));

            // Model elapsed exile without spending 30 seconds of integration ticks.
            targetMarker.NextExiled = exileTime + TimeSpan.FromSeconds(5);
            Transform.SetCoordinates(otherTarget, new EntityCoordinates(MapData.MapUid, new Vector2(40f, 0f)));
            Assert.That(SComp<TransformComponent>(otherTarget).GridUid, Is.Null);
            Assert.That(targetMarker.NextExiled, Is.EqualTo(exileTime + TimeSpan.FromSeconds(5)));
            Transform.SetCoordinates(otherTarget, originalCoords);
            Assert.That(SComp<TransformComponent>(otherTarget).GridUid, Is.EqualTo(MapData.Grid.Owner));
            Assert.That(targetMarker.NextExiled, Is.Null);
            SDel(offStation.Owner);

            // Removing one cult's target must update only that cult, before networking its next state.
            var (replacementTarget, replacementTargetMind) = SpawnWithMind(dummies[4], coords);
            SDel(otherTargetMind);
            SDel(otherTarget);
            Assert.That(otherRule.OfferingTarget, Is.EqualTo(replacementTarget));
            Assert.That(SComp<BloodCultTargetComponent>(replacementTarget).Rule, Is.EqualTo(otherRule.Owner));
            Assert.That(otherRule.TargetSacrificed, Is.False);
            Assert.That(rule.OfferingTarget, Is.EqualTo(SPlayer));

            SDel(replacementTargetMind);
            SDel(replacementTarget);
            Assert.That(otherRule.OfferingTarget, Is.Null);
            Assert.That(otherRule.TargetSacrificed, Is.True, "Without another eligible victim, the cult cannot be left with an impossible sacrifice.");
            Assert.That(rule.OfferingTarget, Is.EqualTo(SPlayer));
            var otherRending = SSpawn(CultRuneRending, coords);
            _cult.SetCultRule(otherRending, otherAntag);
            Assert.That(_cult.GetRule(otherCultist)?.Owner, Is.EqualTo(otherRule.Owner));

            var rending = SSpawn(CultRuneRending, coords);
            _cult.SetCultRule(rending, antag);
            Assert.That(SEntMan.AllEntities<MetaDataComponent>().Any(e => e.Comp.EntityPrototype?.ID == NarSieSpawn.Id), Is.False);
            var summon = new BloodCultNarsieSummonedEvent(mob, rending);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref summon);
            Assert.That(rule.NarSieSummoned, Is.False, "Cannot summon before completing the sacrifice.");
            Assert.That(SEntMan.AllEntities<MetaDataComponent>().Any(e => e.Comp.EntityPrototype?.ID == NarSieSpawn.Id), Is.False);

            rule.TargetSacrificed = true;
            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref summon);
            Assert.That(rule.NarSieSummoned, Is.True);
            Assert.That(rule.WinCondition, Is.EqualTo(CultWinCondition.Win));
            Assert.That(rule.NarSieRoundEndAt, Is.EqualTo(now + rule.NarSieRoundEndDelay));
            var spawned = SEntMan.AllEntities<MetaDataComponent>().Single(e => e.Comp.EntityPrototype?.ID == NarSieSpawn.Id);
            Assert.That(mind.Comp.CurrentEntity, Is.Not.Null.And.Not.EqualTo(mob));
            var harvester = mind.Comp.CurrentEntity!.Value;
            Assert.That(observerMind.Comp.OwnedEntity, Is.Not.Null.And.Not.EqualTo(observerCultist));
            var observerHarvester = observerMind.Comp.OwnedEntity!.Value;
            Assert.That(observerMind.Comp.VisitingEntity, Is.Null);
            Assert.That(dummies[1].AttachedEntity, Is.EqualTo(observerHarvester));
            Assert.That(_cult.GetRule(observerHarvester)?.Owner, Is.EqualTo(rule.Owner));

            // Simulate elapsed time; a repeated summon must not shift the deadline or spawn again.
            var deadline = now + rule.NarSieRoundEndDelay - TimeSpan.FromSeconds(1);
            rule.NarSieRoundEndAt = deadline;
            summon = new BloodCultNarsieSummonedEvent(harvester, rending);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref summon);
            Assert.That(rule.NarSieRoundEndAt, Is.EqualTo(deadline));
            Assert.That(mind.Comp.CurrentEntity, Is.EqualTo(harvester));
            Assert.That(SEntMan.AllEntities<MetaDataComponent>().Count(e => e.Comp.EntityPrototype?.ID == NarSieSpawn.Id), Is.EqualTo(1));

            summon = new BloodCultNarsieSummonedEvent(otherCultist, otherRending);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref summon);
            Assert.That(otherRule.NarSieSummoned, Is.False);
            Assert.That(otherRule.NarSieRoundEndAt, Is.Null);
            Assert.That(SEntMan.AllEntities<MetaDataComponent>().Count(e => e.Comp.EntityPrototype?.ID == NarSieSpawn.Id), Is.EqualTo(1));
            SDel(otherMind);
            SDel(otherCultist);
            SDel(otherRending);
            SDel(otherAntag);
            SDel(rending);
            SDel(spawned.Owner);
            SDel(observerMind);
            SDel(observerHarvester);
            // Arcane-End
            SDel(mind);
            SDel(harvester); // Arcane
            // Arcane-Start: Releasing a target must not remove another component's transform notification flag.
            var tracker = SEntMan.AddComponent<StationTrackerComponent>(SPlayer);
            _station.SetStation((SPlayer, tracker), rule.Station);
            // Arcane-End
            SDel(antag);
            // Arcane-Start: A removed rule must release its target for immediate same-tick reselection.
            Assert.That(SHasComp<BloodCultTargetComponent>(SPlayer), Is.False);
            Assert.That(SComp<MetaDataComponent>(SPlayer).Flags.HasFlag(MetaDataFlags.ExtraTransformEvents), Is.True);
            Assert.That(_ticker.StartGameRule(GameRule, out var next), Is.True);
            var nextRule = SComp<BloodCultRuleComponent>(next!.Value.Owner);
            Assert.That(nextRule.OfferingTarget, Is.EqualTo(SPlayer));
            SDel(next.Value.Owner);
            SRemComp<StationTrackerComponent>(SPlayer);
            // Arcane-End
        });
        }
        catch (Exception e)
        {
            Assert.Fail($"FUCK {e}");
        }
    }

    /// <summary>
    /// Verifies that the cult can sacrifice their target and the gamerule counts it.
    /// </summary>
    [Test]
    public async Task CultSacrificeTest()
    {
        var coords = SEntMan.GetCoordinates(PlayerCoords);

        var specifier = SProtoMan.Index(CultistSpecifier);

        var dummies = await Server.AddDummySessions(3);
        await Server.WaitPost(() =>
        {
            var mind = AssignMind(ServerSession, SPlayer); // cap his ass

            var (antag, rule) = StartRule();
            Assert.That(rule.OfferingTarget, Is.EqualTo(SPlayer), "Rule should have picked the only player as the target");
            Assert.That(!rule.TargetSacrificed, "Target should not start as sacrificed");

            // now add the evil cultists
            var mobs = new EntityUid[dummies.Length];
            for (var i = 0; i < dummies.Length; i++)
            {
                var (mob, _) = SpawnWithMind(dummies[i], coords);
                // force set it since the test playercount is too low for 3 cultists naturally
                _antag.ForceMakeAntag(dummies[i], antag, specifier);
                Assert.That(SHasComp<BloodCultistComponent>(mob), $"Dummy {i} should be a cultist");
                mobs[i] = mob;
            }

            Assert.That(_antag.GetAntagIdentifiers(antag).Count(), Is.EqualTo(3), "Wrong number of cultists picked, expected 1 leader and 2 cultists");

            Assert.That(!SHasComp<BloodCultistComponent>(SPlayer), "Sac target should not be a cultist");

            // spawn the rune to sac with
            var rune = SSpawn(CultRuneOffering, coords);
            var runeComp = SComp<CultRuneComponent>(rune);

            // hit hard ye
            Assert.That(_rune.InvokeRune((rune, runeComp), SPlayer), Is.Not.Null, "The target shouldn't be able to sacrifice himself");
            // Arcane-Start: A victim who is already observing must still receive the construct role.
            var observer = SEntMan.System<GhostSystem>().SpawnGhost(mind.AsNullable(), coords.Offset(new(8, 0)), canReturn: true);
            Assert.That(observer, Is.Not.Null);
            Assert.That(ServerSession.AttachedEntity, Is.EqualTo(observer));
            // Arcane-End
            Assert.That(_rune.InvokeRune((rune, runeComp), mobs[0]), Is.Null, "Failed to invoke the offering rune!");

            Assert.That(rule.TargetSacrificed, "Gamerule didn't recgonize the target being sacrificedn");

            Assert.That(_antag.GetAntagIdentifiers(antag).Count() - _antag.GetAssignedAntagCount(antag, ConstructSpecifier), Is.EqualTo(3), "Sacrifice should not have converted");

            var shard = GetFirst<SoulShardComponent>();
            // Arcane-Start
            Assert.That(ServerSession.AttachedEntity, Is.EqualTo(shard.Owner));
            Assert.That(_cult.GetRule(shard)?.Owner, Is.EqualTo(antag.Owner));
            // Arcane-End

            // Arcane-Start: The shell copies cult ownership before transferring the mind.
            var construct = SSpawn(rule.HarvesterPrototype, coords);
            _cult.CopyMember(shard.Owner, construct);
            var shardMind = _mind.GetMind(shard)!.Value;
            _mind.TransferTo(shardMind, construct);
            Assert.That(rule.Constructs.Count(member => member == construct), Is.EqualTo(1));
            Assert.That(_cult.GetRule(construct)?.Owner, Is.EqualTo(antag.Owner));
            SDel(shardMind);
            SDel(construct);
            // Arcane-End
            SDel(shard);
            foreach (var mob in mobs)
            {
                SDel(_mind.GetMind(mob));
                SDel(mob);
            }
            SDel(_mind.GetMind(SPlayer));
            SDel(rune);
            SDel(antag);
        });
    }

    private Entity<MindComponent> AssignMind(ICommonSession session, EntityUid mob)
    {
        var mind = _mind.CreateMind(session.UserId);
        _mind.TransferTo(mind, mob);
        Assert.That(session.AttachedEntity, Is.EqualTo(mob));
        Assert.That(SHasComp<ActorComponent>(mob));
        Assert.That(SHasComp<HumanoidProfileComponent>(mob));
        Assert.That(_mind.GetMind(mob), Is.EqualTo(mind.Owner));
        return mind;
    }

    private (EntityUid, Entity<MindComponent>) SpawnWithMind(ICommonSession session, EntityCoordinates coords)
    {
        var mob = SSpawn(Urist, coords);
        var mind = AssignMind(session, mob);
        return (mob, mind);
    }

    private EntityUid FindObjectiveWith<T>(MindComponent mind) where T: IComponent
    {
        var query = SEntMan.GetEntityQuery<T>();
        foreach (var obj in mind.Objectives)
        {
            if (query.HasComp(obj))
                return obj;
        }

        throw new Exception($"No objective with {typeof(T)} found for mind of {mind.CharacterName}");
    }

    private (Entity<AntagSelectionComponent>, BloodCultRuleComponent) StartRule()
    {
        // dummy station for the rule to use, needs comp for the event to target it
        var station = SSpawn(TestStation);
        _station.AddGridToStation(station, MapData.Grid);
        SEnsureComp<StationEventEligibleComponent>(station);

        if (!_ticker.StartGameRule(GameRule, out var rule))
            throw new Exception($"Failed to start gamerule {GameRule}");

        var antag = (rule.Value.Owner, SComp<AntagSelectionComponent>(rule.Value));
        var ruleComp = SComp<BloodCultRuleComponent>(rule.Value);
        return (antag, ruleComp);
    }

    private Entity<T> GetFirst<T>() where T : IComponent
    {
        var query = SEntMan.EntityQueryEnumerator<T>();
        foreach (var ent in query)
        {
            return ent;
        }

        throw new Exception($"Missing an entity with {typeof(T)}!");
    }
}
