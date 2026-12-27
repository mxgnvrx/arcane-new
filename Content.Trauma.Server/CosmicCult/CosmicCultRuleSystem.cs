// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Common.Conversion;
using Content.Goobstation.Shared.Religion;
using Content.Goobstation.Shared.Religion.Nullrod;
using Content.Server.Actions;
using Content.Server.Atmos.Rotting;
using Content.Server.Audio;
using Content.Server.Chat.Systems;
using Content.Server.Communications;
using Content.Server.Cuffs;
using Content.Server.EUI;
using Content.Server.Ghost;
using Content.Server.RoundEnd;
using Content.Shared.Administration.Systems;
using Content.Shared.Antag;
using Content.Shared.Audio;
using Content.Shared.Bible.Components;
using Content.Shared.Cuffs.Components;
using Content.Shared.Eye;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
using Content.Shared.Gibbing;
using Content.Shared.Humanoid;
using Content.Shared.Light.Components;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mindshield;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Radio.Components;
using Content.Shared.Roles;
using Content.Shared.RoundEnd;
using Content.Shared.Station.Systems;
using Content.Shared.StatusEffectNew;
using Content.Shared.Zombies;
using Content.Trauma.Server.CosmicCult.Components;
using Content.Trauma.Server.Objectives.Components;
using Content.Trauma.Shared.CosmicCult;
using Content.Trauma.Shared.CosmicCult.Components;
using Content.Trauma.Shared.CosmicCult.Components.Examine;
using Content.Trauma.Shared.CosmicCult.Prototypes;
using Content.Trauma.Shared.Roles;
using Content.Trauma.Shared.Temperature;
using Robust.Server.Audio;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;
// Arcane-Start
using Content.Server.Spawners.Components;
using Content.Server.Spawners.EntitySystems;
using Content.Shared._Arcane.Administration;
// Arcane-End

namespace Content.Trauma.Server.CosmicCult;

/// <summary>
/// Where all the main stuff for Cosmic Cultists happens.
/// </summary>
public sealed partial class CosmicCultRuleSystem : GameRuleSystem<CosmicCultRuleComponent>
{
    [Dependency] private ActionsSystem _actions = default!;
    [Dependency] private AntagSelectionSystem _antag = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private EuiManager _euiMan = default!;
    [Dependency] private GhostSystem _ghost = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _rand = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] private RoundEndSystem _roundEnd = default!;
    [Dependency] private ServerGlobalSoundSystem _sound = default!;
    [Dependency] private GibbingSystem _gibbing = default!;
    [Dependency] private SharedEyeSystem _eye = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedRoleSystem _role = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private CuffableSystem _cuffable = default!;
    [Dependency] private MindShieldSystem _mindShield = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private StatusEffectsSystem _status = default!;
    [Dependency] private RottingSystem _rotting = default!;
    [Dependency] private RejuvenateSystem _rejuvenate = default!;
    [Dependency] private EntityQuery<CosmicCultComponent> _cultistQuery = default!;

    private const int MaxTier = 3; // Arcane

    private static readonly EntProtoId PressureImmunity = "StatusEffectPressureImmunity";

    private readonly SoundSpecifier _briefingSound = new SoundPathSpecifier("/Audio/_DV/CosmicCult/antag_cosmic_briefing.ogg");
    private readonly SoundSpecifier _deconvertSound = new SoundPathSpecifier("/Audio/_DV/CosmicCult/antag_cosmic_deconvert.ogg");
    private readonly SoundSpecifier _tier3Sound = new SoundPathSpecifier("/Audio/_DV/CosmicCult/tier3.ogg");
    private readonly SoundSpecifier _tier1Sound = new SoundPathSpecifier("/Audio/_DV/CosmicCult/tier1.ogg");

    public List<List<InfluencePrototype>> TierInfluences = new();

    public override void Initialize()
    {
        base.Initialize();

        LoadInfluences();
    }

    #region Starting Events

    protected override void ActiveTick(EntityUid uid, CosmicCultRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        if (GameTicker.RunLevel == GameRunLevel.InRound && component.ExtraRiftTimer is { } riftTimer && _timing.CurTime >= riftTimer && !component.RiftStop) // Arcane-Edit: Any run level > InRound only
        {
            component.ExtraRiftTimer = _timing.CurTime + _rand.Next(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(6));
            SpawnRift();
        }
        if (component.UpdateAllCultists)
        {
            component.UpdateAllCultists = false;
            UpdateCultData((uid, component));
            // Arcane-Start: Component removal can eliminate the last cultist without a mob-state event.
            if (component.RecheckDefeat)
            {
                component.RecheckDefeat = false;
                CheckCultDefeat((uid, component));
            }
            // Arcane-End
        }
    }

    [SubscribeLocalEvent]
    private void OnAntagSelect(Entity<CosmicCultRuleComponent> ent, ref AfterAntagEntitySelectedEvent args)
    {
        ent.Comp.UpdateAllCultists = true; // Update all the numbers at the next tick, when all the cultist roles are (hopefuly) already assigned
        TryStartCult(args.EntityUid, ent);
    }

    /// <summary>
    /// Spawns a malign rift in a random spot on the station.
    /// </summary>
    public void SpawnRift()
    {
        if (_station.TryFindRandomTile(out var _, out var _, out var _, out var coords))
        {
            Spawn("CosmicMalignRift", coords);
        }
    }

    public void UpdateCultData(Entity<CosmicCultComponent> ent)
    {
        if (AssociatedGamerule(ent) is { } cult) UpdateCultData(cult);
    }

    /// <summary>
    /// Recalculates some values for a given cult gamerule.
    /// </summary>
    private void UpdateCultData(Entity<CosmicCultRuleComponent> rule)
    {
        // Arcane-Edit-Start: Dead cultists contribute to neither side of the tier threshold.
        var totalCult = 0;
        var cultistsAtNextLevel = 0;
        var speedrunning = false;
        foreach (var cultist in rule.Comp.Cultists)
        {
            if (TerminatingOrDeleted(cultist) || EntityManager.IsQueuedForDeletion(cultist) ||
                !_cultistQuery.TryComp(cultist, out var comp) || _mobState.IsDead(cultist))
                continue;

            totalCult++;
            if (comp.CurrentLevel > rule.Comp.CurrentTier)
                cultistsAtNextLevel++;

            if (comp.CurrentLevel > rule.Comp.CurrentTier + 1)
                speedrunning = true;
        }
        // Arcane-Edit-End

        rule.Comp.CultistsForNextTier = (int) Math.Ceiling(totalCult / 2f);

        foreach (var cultist in rule.Comp.Cultists)
        {
            if (!_cultistQuery.TryComp(cultist, out var comp))
                continue;

            comp.CultTier = rule.Comp.CurrentTier;
            comp.CultistsForNextLevel = rule.Comp.CurrentTier >= comp.MaxLevel ? 0 : rule.Comp.CultistsForNextTier - cultistsAtNextLevel;
            Dirty(cultist, comp);
        }

        rule.Comp.TotalCrew = _player.Sessions.Count(session
            => session.Status == SessionStatus.InGame
                && HasComp<HumanoidProfileComponent>(session.AttachedEntity));

        // Arcane-Edit-Start: Zero living cultists and maximum tier must never advance the cult.
        rule.Comp.TotalCult = totalCult;
        rule.Comp.CultistsAtNextLevel = cultistsAtNextLevel;

        if (totalCult > 0 && rule.Comp.CurrentTier < MaxTier &&
            (speedrunning || (cultistsAtNextLevel >= rule.Comp.CultistsForNextTier && !rule.Comp.IncreasingTier)))
            IncreaseCultTier(rule);
        // Arcane-Edit-End
    }

    /// <summary>
    /// Moves the cosmic cult to a next tier.
    /// </summary>
    private void IncreaseCultTier(Entity<CosmicCultRuleComponent> ent)
    {
        ent.Comp.IncreasingTier = true; // don't recurse, prevent infinite UpdateCultData-IncreaseCultTier loop
        ent.Comp.CurrentTier++;
        var component = ent.Comp;
        var lights = EntityQueryEnumerator<PoweredLightComponent>();
        switch (ent.Comp.CurrentTier)
        {
            case 1:
                _chat.DispatchGlobalAnnouncement(
                    Loc.GetString("cosmiccult-announce-tier1-warning"),
                    sender: null,
                    true,
                    _tier1Sound,
                    Color.FromHex("#cae8e8"));

                for (var i = 0; i <= component.TotalCrew / 4; i++)
                    SpawnRift();

                while (lights.MoveNext(out var light, out _))
                {
                    if (_rand.Prob(0.30f))
                        _ghost.DoGhostBooEvent(light);
                }

                break;

            case 2:
                break;

            case MaxTier: // Arcane-Edit: 3 > MaxTier
                var sender = Loc.GetString("cosmiccult-announcement-sender");
                _chat.DispatchGlobalAnnouncement(
                    Loc.GetString("cosmiccult-announce-tier3-fluff"),
                    sender,
                    false,
                    null,
                    Color.FromHex("#4cabb3"));
                _chat.DispatchGlobalAnnouncement(
                    Loc.GetString("cosmiccult-announce-tier3-warning"),
                    null,
                    false,
                    null,
                    Color.FromHex("#cae8e8"));
                _audio.PlayGlobal(_tier3Sound, Filter.Broadcast(), false, AudioParams.Default);

                while (lights.MoveNext(out var light, out _))
                {
                    if (_rand.Prob(0.90f))
                        _ghost.DoGhostBooEvent(light);
                }

                break;
            default:
                throw new ArgumentException("Cosmic cult rule progressed to a stage with no defined behaviour");
        }
        UpdateCultData(ent); // Update all the data again
        ent.Comp.IncreasingTier = false;

        var query = EntityQueryEnumerator<CosmicTierConditionComponent>();

        while (query.MoveNext(out _, out var comp))
        {
            comp.Tier = ent.Comp.CurrentTier;
        }
    }

    #endregion

    #region Round & Objectives
    // Arcane-Edit-Start: Only the current monument of an active rule may complete its finale.
    internal Entity<CosmicCultRuleComponent>? ActiveAssociatedRule(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            !HasComp<CosmicCultAssociatedRuleComponent>(uid) || AssociatedGamerule(uid) is not { } rule ||
            !IsLiveActiveRule(rule))
            return null;

        return rule;
    }

    private bool IsLiveActiveRule(Entity<CosmicCultRuleComponent> rule)
        => GameTicker.RunLevel == GameRunLevel.InRound &&
           !TerminatingOrDeleted(rule.Owner) && !EntityManager.IsQueuedForDeletion(rule.Owner) &&
           HasComp<ActiveGameRuleComponent>(rule.Owner) && HasComp<GameRuleComponent>(rule.Owner);

    internal Entity<CosmicCultRuleComponent>? ActiveCultistRule(EntityUid uid)
    {
        // The cult role follows a mind during body transfers.
        if (_mind.TryGetMind(uid, out var mind, out _) && _role.MindHasRole<CosmicCultRoleComponent>(mind))
            return ActiveAssociatedRule(mind);

        return ActiveAssociatedRule(uid);
    }

    internal void BeginFinaleSummon(Entity<MonumentComponent> monument)
    {
        if (ActiveAssociatedRule(monument.Owner) is not { } rule ||
            rule.Comp.MonumentInGame is not { } current || current.Owner != monument.Owner ||
            !monument.Comp.Active || rule.Comp.FinaleAnimation != null || rule.Comp.WinType == CosmicWinType.CultWin)
            return;

        if (rule.Comp.RiftStop || !CultistsAlive(rule))
        {
            CheckCultDefeat(rule);
            ClearMonument(rule);
            return;
        }

        var summon = Spawn(monument.Comp.CosmicGod, Transform(monument).Coordinates);
        // The default prototype is a timed spawn animation, not the actual god.
        if (HasComp<SpawnOnDespawnComponent>(summon))
        {
            TransferCultAssociation(monument.Owner, summon);
            Comp<CosmicCultAssociatedRuleComponent>(summon).FinaleAnimation = true;
            rule.Comp.FinaleAnimation = summon;
        }
        else if (HasComp<CosmicGodComponent>(summon))
        {
            CompleteFinale(rule, monument, summon);
        }
        else
        {
            QueueDel(summon);
            ClearMonument(rule);
        }
    }

    private bool TryGetPendingFinale(Entity<CosmicCultAssociatedRuleComponent> animation,
        out Entity<CosmicCultRuleComponent> rule, out Entity<MonumentComponent> monument)
    {
        rule = default;
        monument = default;
        if (ActiveAssociatedRule(animation.Owner) is not { } activeRule || activeRule.Comp.FinaleAnimation != animation.Owner ||
            activeRule.Comp.RiftStop || activeRule.Comp.WinType == CosmicWinType.CultWin || !CultistsAlive(activeRule) ||
            activeRule.Comp.MonumentInGame is not { } current || ActiveAssociatedRule(current.Owner) is not { } monumentRule ||
            monumentRule.Owner != activeRule.Owner || !TryComp<MonumentComponent>(current.Owner, out var comp) || !comp.Active)
            return false;

        rule = activeRule;
        monument = (current.Owner, comp);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnFinaleSummonAttempt(Entity<CosmicCultAssociatedRuleComponent> animation, ref SpawnOnDespawnAttemptEvent args)
    {
        // A despawn can become due on the same tick that its monument is destroyed.
        if (!animation.Comp.FinaleAnimation || TryGetPendingFinale(animation, out _, out _))
            return;

        args.Cancelled = true;
        RejectPendingFinale(animation);
    }

    private void RejectPendingFinale(Entity<CosmicCultAssociatedRuleComponent> animation)
    {
        if (AssociatedGamerule(animation.Owner) is not { } rule || rule.Comp.FinaleAnimation != animation.Owner)
            return;

        // Defeat still needs its normal one-shot evacuation when the last eligible cultist vanished.
        CheckCultDefeat(rule);
        ClearMonument(rule);
    }

    [SubscribeLocalEvent]
    private void OnFinaleSummoned(Entity<CosmicCultAssociatedRuleComponent> animation, ref SpawnOnDespawnSpawnedEvent args)
    {
        if (!animation.Comp.FinaleAnimation)
            return;

        if (!TryGetPendingFinale(animation, out var rule, out var monument) || !HasComp<CosmicGodComponent>(args.Spawned))
        {
            QueueDel(args.Spawned);
            RejectPendingFinale(animation);
            return;
        }

        CompleteFinale(rule, monument, args.Spawned);
    }

    private void CompleteFinale(Entity<CosmicCultRuleComponent> rule, Entity<MonumentComponent> monument, EntityUid god)
    {
        if (rule.Comp.WinType == CosmicWinType.CultWin)
            return;

        if (!IsLiveActiveRule(rule) || rule.Comp.RiftStop || !CultistsAlive(rule) ||
            ActiveAssociatedRule(monument.Owner) is not { } currentRule || currentRule.Owner != rule.Owner ||
            rule.Comp.MonumentInGame is not { } current || current.Owner != monument.Owner || !monument.Comp.Active)
        {
            QueueDel(god);
            CheckCultDefeat(rule);
            ClearMonument(rule);
            return;
        }

        rule.Comp.WinType = CosmicWinType.CultWin;
        rule.Comp.MonumentInGame = null;
        rule.Comp.FinaleAnimation = null;

        // The round summary reads objectives synchronously when the round ends.
        var minds = AllEntityQuery<MindComponent, CosmicCultAssociatedRuleComponent>();
        while (minds.MoveNext(out var mind, out var mindComp, out var association))
        {
            if (association.CultGamerule != rule.Owner || !_role.MindHasRole<CosmicCultRoleComponent>(mind))
                continue;

            foreach (var objective in mindComp.Objectives)
            {
                if (TryComp<CosmicVictoryConditionComponent>(objective, out var victory))
                    victory.Victory = true;
            }
        }

        try
        {
            try
            {
                _sound.StopStationEventMusic(god, StationEventMusicType.CosmicCult);
            }
            finally
            {
                _roundEnd.EndRound();
            }

            // Gibbing a cultist removes their membership; iterate a snapshot.
            foreach (var cultist in rule.Comp.Cultists.ToArray())
            {
                if (!TryComp(cultist, out MobStateComponent? state)
                    || state.CurrentState == MobState.Dead
                    || !TryComp(cultist, out MindContainerComponent? mindContainer)
                    || mindContainer.Mind is not { } mind)
                    continue;

                var ascendant = Spawn("MobCosmicAstralAscended", Transform(cultist).Coordinates);
                _mind.UnVisit(mind);
                _mind.TransferTo(mind, ascendant, ghostCheckOverride: true);
                _metaData.SetEntityName(ascendant, Loc.GetString("cosmiccult-astral-ascendant", ("name", cultist)));
                _gibbing.Gib(cultist);
            }
        }
        finally
        {
            QueueDel(monument);
        }
    }

    internal void CancelFinaleSummon(Entity<CosmicCultRuleComponent> rule)
    {
        if (rule.Comp.FinaleAnimation is not { } animation)
            return;

        rule.Comp.FinaleAnimation = null;
        if (TerminatingOrDeleted(animation))
            return;

        // Removing the spawn component prevents a due timer in this tick from spawning the god.
        RemComp<SpawnOnDespawnComponent>(animation);
        QueueDel(animation);
    }

    private void ClearMonument(Entity<CosmicCultRuleComponent> rule, bool deleteMonument = true)
    {
        CancelFinaleSummon(rule);
        if (rule.Comp.MonumentInGame is not { } monument)
            return;

        rule.Comp.MonumentInGame = null;
        if (deleteMonument)
            QueueDel(monument);

        if (!TerminatingOrDeleted(monument.Owner))
            _sound.StopStationEventMusic(monument, StationEventMusicType.CosmicCult);
        else if (TryComp(monument.Owner, out TransformComponent? xform) &&
                 xform.GridUid is { } grid && !TerminatingOrDeleted(grid))
            _sound.StopStationEventMusic(grid, StationEventMusicType.CosmicCult);
    }

    [SubscribeLocalEvent]
    private void OnMonumentShutdown(Entity<MonumentComponent> monument, ref ComponentShutdown args)
    {
        // The association component may already be gone during entity deletion.
        // Match the exact current monument instead of relying on shutdown order.
        var query = EntityQueryEnumerator<CosmicCultRuleComponent>();
        while (query.MoveNext(out var uid, out var rule))
        {
            if (rule.MonumentInGame is { } current && current.Owner == monument.Owner)
                ClearMonument((uid, rule), deleteMonument: false);
        }
    }

    [SubscribeLocalEvent]
    private void OnFinaleAnimationShutdown(Entity<CosmicCultAssociatedRuleComponent> animation, ref ComponentShutdown args)
    {
        if (!animation.Comp.FinaleAnimation ||
            !TryComp<CosmicCultRuleComponent>(animation.Comp.CultGamerule, out var cult) ||
            cult.FinaleAnimation != animation.Owner)
            return;

        var rule = (animation.Comp.CultGamerule, cult);
        CheckCultDefeat(rule);
        ClearMonument(rule);
    }

    protected override void Ended(Entity<CosmicCultRuleComponent> rule, ref GameRuleEndedEvent args)
    {
        base.Ended(rule, ref args);
        ClearMonument(rule);
    }

    private bool CultistsAlive(Entity<CosmicCultRuleComponent> rule)
    {
        foreach (var cultist in rule.Comp.Cultists)
        {
            if (TerminatingOrDeleted(cultist) || EntityManager.IsQueuedForDeletion(cultist) ||
                !_cultistQuery.HasComp(cultist) || !TryComp<MobStateComponent>(cultist, out var mob))
                continue;

            if (TryComp<CuffableComponent>(cultist, out var cuffComp) && _cuffable.IsCuffed((cultist, cuffComp)))
                continue; // Restrained cultists cannot contribute to the victory condition.

            if (mob.Running && mob.CurrentState == MobState.Alive)
                return true;
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<CosmicCultComponent> ent, ref MobStateChangedEvent args)
    {
        if (ActiveAssociatedRule(ent.Owner) is not { } rule)
            return;

        UpdateCultData(rule);
        CheckCultDefeat(rule);
    }

    private void CheckCultDefeat(Entity<CosmicCultRuleComponent> rule)
    {
        if (!IsLiveActiveRule(rule) || rule.Comp.WinType == CosmicWinType.CultWin ||
            rule.Comp.RiftStop || CultistsAlive(rule))
            return;

        var behavior = rule.Comp.RoundEndBehavior;
        rule.Comp.RoundEndBehavior = RoundEndBehavior.Nothing;
        rule.Comp.RiftStop = true;
        ClearMonument(rule);

        _roundEnd.DoRoundEndBehavior(behavior,
            rule.Comp.EvacShuttleTime,
            rule.Comp.RoundEndTextSender,
            rule.Comp.RoundEndTextShuttleCall,
            rule.Comp.RoundEndTextAnnouncement);
    }

    [SubscribeLocalEvent]
    private void OnEvacAttempt(ref CommunicationConsoleCallShuttleAttemptEvent args)
    {
        var query = EntityQueryEnumerator<MonumentComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Active && ActiveAssociatedRule(uid) is { } rule && !rule.Comp.RiftStop &&
                rule.Comp.MonumentInGame is { } current && current.Owner == uid)
            {
                args.Cancelled = true;
                return;
            }
        }
    }
    // Arcane-Edit-End

    protected override void AppendRoundEndText(Entity<CosmicCultRuleComponent> ent, ref RoundEndTextAppendEvent args)
    {
        var (uid, comp) = ent;
        var ftlKey = comp.WinType.ToString().ToLower();
        var winType = Loc.GetString($"cosmiccult-roundend-{ftlKey}");
        var summaryText = Loc.GetString($"cosmiccult-summary-{ftlKey}");
        args.AddLine(winType);
        args.AddLine(summaryText);
        args.AddLine(Loc.GetString("cosmiccult-roundend-cultist-count", ("initialCount", comp.InitialCult)));
        args.AddLine(Loc.GetString("cosmiccult-roundend-entropy-count", ("count", comp.EntropySiphoned)));
        args.AddLine(Loc.GetString("cosmiccult-roundend-list-start"));

        var antags = _antag.GetAntagIdentifiers(uid);

        foreach (var (mind, sessionData, name) in antags)
        {
            if (!_role.MindHasRole<CosmicCultRoleComponent>(mind, out _)) continue;
            args.AddLine(Loc.GetString("cosmiccult-roundend-list-name-user", ("name", name), ("user", sessionData.UserName)));
        }
    }

    public void IncrementCultObjectiveEntropy(Entity<CosmicCultComponent> ent, int amount)
    {
        if (AssociatedGamerule(ent) is not { } cult)
            return;

        cult.Comp.EntropySiphoned += amount;
        var query = EntityQueryEnumerator<CosmicEntropyConditionComponent>();

        while (query.MoveNext(out _, out var entropyComp))
            entropyComp.Siphoned = cult.Comp.EntropySiphoned;
    }
    #endregion

    #region De- & Conversion
    public void TryStartCult(EntityUid uid, Entity<CosmicCultRuleComponent> rule)
    {
        // Arcane-Start
        if (TryComp<PunishmentRestrictionComponent>(uid, out var restriction) && restriction.HardRestricted)
            return;
        // Arcane-End
        if (!_mind.TryGetMind(uid, out var mindId, out var mind))
            return;

        var cultComp = EnsureComp<CosmicCultComponent>(uid);
        EnsureComp<IntrinsicRadioReceiverComponent>(uid);
        var associatedComp = EnsureComp<CosmicCultAssociatedRuleComponent>(uid);
        EnsureComp<ZombieImmuneComponent>(uid);

        foreach (var influence in TierInfluences[cultComp.CurrentLevel])
        {
            cultComp.UnlockedInfluences.Add(influence.ID);
        }

        associatedComp.CultGamerule = rule;
        EnsureComp<CosmicCultAssociatedRuleComponent>(mindId).CultGamerule = rule; // Arcane

        if (!_role.MindHasRole<CosmicCultRoleComponent>(mindId, out _))
            _role.MindAddRole(mindId, "MindRoleCosmicCult", mind, true); // It applies twice for some reason?
        _role.MindHasRole<CosmicCultRoleComponent>(mindId, out var cosmicRole);

        _antag.SendBriefing(uid, Loc.GetString("cosmiccult-role-roundstart-fluff"), Color.FromHex("#4cabb3"), _briefingSound);
        _antag.SendBriefing(uid, Loc.GetString("cosmiccult-role-short-briefing"), Color.FromHex("#cae8e8"), null);

        var transmitter = EnsureComp<IntrinsicRadioTransmitterComponent>(uid);
        var radio = EnsureComp<ActiveRadioComponent>(uid);
        radio.Channels.Add("CosmicRadio");
        transmitter.Channels.Add("CosmicRadio");

        if (_player.TryGetSessionById(mind.UserId, out var session))
        {
            _euiMan.OpenEui(new CosmicRoundStartEui(), session);
        }

        cultComp.WasWeakToHoly = HasComp<WeakToHolyComponent>(uid);
        if (!cultComp.WasWeakToHoly)
        {
            EnsureComp<WeakToHolyComponent>(uid);
        }

        rule.Comp.TotalCult++;

        Dirty(uid, cultComp);

        rule.Comp.Cultists.Add(uid);
        rule.Comp.InitialCult++;
    }

    [SubscribeLocalEvent]
    private void OnAssociateRule(ref CosmicCultAssociateRuleEvent args)
    {
        TransferCultAssociation(args.Originator, args.Target);
    }

    public void TransferCultAssociation(EntityUid from, EntityUid to)
    {
        if (!TryComp<CosmicCultAssociatedRuleComponent>(from, out var source))
            return;

        var destination = EnsureComp<CosmicCultAssociatedRuleComponent>(to);
        destination.CultGamerule = source.CultGamerule;
    }

    public Entity<CosmicCultRuleComponent>? AssociatedGamerule(EntityUid uid)
    {
        if (!TryComp<CosmicCultAssociatedRuleComponent>(uid, out var associated))
        {
            Log.Debug("{0} has no associated rule", uid);
            return null;
        }

        if (!TryComp<CosmicCultRuleComponent>(associated.CultGamerule, out var cult))
        {
            Log.Debug("Associated gamerule {0} is not a cult gamerule", associated.CultGamerule);
            return null;
        }

        return (associated.CultGamerule, cult);
    }

    public void CosmicConversion(EntityUid converter, EntityUid uid)
    {
        // Arcane-Start
        if (TryComp<PunishmentRestrictionComponent>(uid, out var restriction) && restriction.HardRestricted)
            return;
        // Arcane-End
        if (AssociatedGamerule(converter) is not { } cult
        || !_mind.TryGetMind(uid, out var mindId, out var mind)
        || _mindShield.IsShielded(uid)
        || HasComp<BibleUserComponent>(uid)
        || _rotting.IsRotten(uid))
            return;

        var ev = new BeforeConversionEvent();
        RaiseLocalEvent(uid, ref ev);
        if (ev.Blocked)
            return;

        _rejuvenate.PerformRejuvenate(uid);

        _role.MindAddRole(mindId, "MindRoleCosmicCult", mind, true);
        EnsureComp<CosmicCultAssociatedRuleComponent>(mindId).CultGamerule = cult; // Arcane

        if (!_player.TryGetSessionById(mind.UserId, out var session))
            return;

        _antag.SendBriefing(session, Loc.GetString("cosmiccult-role-conversion-fluff"), Color.FromHex("#4cabb3"), _briefingSound);
        _antag.SendBriefing(uid, Loc.GetString("cosmiccult-role-conversion-briefing"), Color.FromHex("#cae8e8"), null);

        var cultComp = EnsureComp<CosmicLesserCultistComponent>(uid);
        TransferCultAssociation(converter, uid);
        Dirty(uid, cultComp);

        EnsureComp<CosmicSubtleMarkComponent>(uid);
        _status.TrySetStatusEffectDuration(uid, PressureImmunity);
        EnsureComp<SpecialLowTempImmunityComponent>(uid);
        EnsureComp<CosmicNonRespiratingComponent>(uid);

        cultComp.WasWeakToHoly = HasComp<WeakToHolyComponent>(uid);
        if (!cultComp.WasWeakToHoly)
        {
            EnsureComp<WeakToHolyComponent>(uid);
        }

        EnsureComp<IntrinsicRadioReceiverComponent>(uid);
        var transmitter = EnsureComp<IntrinsicRadioTransmitterComponent>(uid);
        var radio = EnsureComp<ActiveRadioComponent>(uid);
        radio.Channels = ["CosmicRadio"];
        transmitter.Channels = ["CosmicRadio"];

        cultComp.DamageTransferActionEntity = _actions.AddAction(uid, cultComp.DamageTransferAction);

        if (TryComp(uid, out EyeComponent? eyeComp))
            _eye.SetVisibilityMask(uid, eyeComp.VisibilityMask | (int) VisibilityFlags.CosmicCultMonument);

        _mind.TryAddObjective(mindId, mind, "CosmicFinalityObjective");
        _mind.TryAddObjective(mindId, mind, "CosmicMonumentObjective");

        _euiMan.OpenEui(new CosmicConvertedEui(), session);
    }

    [SubscribeLocalEvent]
    private void OnCultistShutdown(Entity<CosmicCultComponent> ent, ref ComponentShutdown args)
    {
        if (AssociatedGamerule(ent) is not { } rule)
            return;

        // Arcane-Edit-Start: Remove membership before any shutdown path returns.
        if (rule.Comp.Cultists.Remove(ent.Owner))
        {
            rule.Comp.InitialCult--;
            rule.Comp.UpdateAllCultists = true;
            rule.Comp.RecheckDefeat = true;
        }
        // Arcane-Edit-End

        if (TerminatingOrDeleted(ent))
            return;

        foreach (var action in ent.Comp.BoughtActions)
        {
            _actions.RemoveAction(action);
        }

        if (TryComp<IntrinsicRadioTransmitterComponent>(ent, out var transmitter))
            transmitter.Channels.Remove("CosmicRadio");

        if (TryComp<ActiveRadioComponent>(ent, out var radio))
            radio.Channels.Remove("CosmicRadio");

        RemComp<InfluenceVitalityComponent>(ent);
        RemComp<InfluenceStrideComponent>(ent);
        _status.TryRemoveStatusEffect(ent, PressureImmunity);
        RemComp<SpecialLowTempImmunityComponent>(ent);
        RemComp<CosmicNonRespiratingComponent>(ent);
        RemComp<CosmicStarMarkComponent>(ent);
        RemComp<CosmicSubtleMarkComponent>(ent);

        var ev = new UnholyStatusChangedEvent(ent, ent, false);
        RaiseLocalEvent(ent, ref ev);

        _antag.SendBriefing(ent, Loc.GetString("cosmiccult-role-deconverted-fluff"), Color.FromHex("#4cabb3"), _deconvertSound);
        _antag.SendBriefing(ent, Loc.GetString("cosmiccult-role-deconverted-briefing"), Color.FromHex("#cae8e8"), null);

        if (!_mind.TryGetMind(ent, out var mindId, out _)
            || !TryComp<MindComponent>(mindId, out var mindComp))
            return;

        _mind.ClearObjectives((mindId, mindComp));
        _role.MindRemoveRole<CosmicCultRoleComponent>(mindId);
        RemComp<CosmicCultAssociatedRuleComponent>(mindId); // Arcane

        if (_player.TryGetSessionById(mindComp.UserId, out var session))
            _euiMan.OpenEui(new CosmicDeconvertedEui(), session);

        _eye.SetVisibilityMask(ent, 1);
        /* // Arcane-Edit-Start: Membership and total are updated by the owning rule above.
        rule.Comp.TotalCult--;
        rule.Comp.Cultists.Remove(ent);
        */ // Arcane-Edit-End

        _movementSpeed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    [SubscribeLocalEvent]
    private void OnLesserCultistShutdown(Entity<CosmicLesserCultistComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent))
            return;

        _actions.RemoveAction(ent.Comp.DamageTransferActionEntity);

        if (TryComp<IntrinsicRadioTransmitterComponent>(ent, out var transmitter))
            transmitter.Channels.Remove("CosmicRadio");

        if (TryComp<ActiveRadioComponent>(ent, out var radio))
            radio.Channels.Remove("CosmicRadio");

        _status.TryRemoveStatusEffect(ent, PressureImmunity);
        RemComp<SpecialLowTempImmunityComponent>(ent);
        RemComp<CosmicNonRespiratingComponent>(ent);
        RemComp<CosmicSubtleMarkComponent>(ent);

        if (!ent.Comp.WasWeakToHoly)
        {
            RemComp<WeakToHolyComponent>(ent);
            var ev = new UnholyStatusChangedEvent(ent, ent, false);
            RaiseLocalEvent(ent, ref ev);
        }

        _antag.SendBriefing(ent, Loc.GetString("cosmiccult-role-deconverted-fluff"), Color.FromHex("#4cabb3"), _deconvertSound);
        _antag.SendBriefing(ent, Loc.GetString("cosmiccult-role-deconverted-briefing"), Color.FromHex("#cae8e8"), null);
        _eye.SetVisibilityMask(ent, 1);

        if (!_mind.TryGetMind(ent, out var mindId, out _)
            || !TryComp<MindComponent>(mindId, out var mindComp))
            return;

        _mind.ClearObjectives((mindId, mindComp));
        _role.MindRemoveRole<CosmicCultRoleComponent>(mindId);
        RemComp<CosmicCultAssociatedRuleComponent>(mindId); // Arcane

        if (_player.TryGetSessionById(mindComp.UserId, out var session))
            _euiMan.OpenEui(new CosmicDeconvertedEui(), session);
    }
    #endregion

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<InfluencePrototype>())
            LoadInfluences();
    }

    private void LoadInfluences()
    {
        foreach (var list in TierInfluences)
        {
            list.Clear();
        }

        foreach (var proto in ProtoMan.EnumeratePrototypes<InfluencePrototype>())
        {
            var tier = proto.Tier;
            while (tier >= TierInfluences.Count)
            {
                TierInfluences.Add(new());
            }

            TierInfluences[tier].Add(proto);
        }
    }
}
