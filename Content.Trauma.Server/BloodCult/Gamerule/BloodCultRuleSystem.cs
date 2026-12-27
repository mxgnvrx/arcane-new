// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Antag;
using Content.Server.Chat.Managers;
using Content.Server.RoundEnd;
using Content.Server.StationEvents.Components;
using Content.Shared.Antag;
using Content.Shared.Antag.Components;
using Content.Shared.Chat;
using Content.Shared.Cuffs.Components;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
using Content.Shared.Gibbing;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Station.Systems;
using Content.Trauma.Shared.BloodCult;
using Content.Trauma.Shared.BloodCult.Components;
using Content.Trauma.Shared.BloodCult.Constructs;
using Content.Trauma.Shared.BloodCult.Constructs.SoulShard;
using Content.Trauma.Shared.BloodCult.Gamerule;
using Content.Trauma.Shared.BloodCult.Items;
using Content.Trauma.Shared.BloodCult.Runes.Offering;
using Content.Trauma.Shared.BloodCult.Runes.Rending;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

// Arcane-Start
using Content.Server.Shuttles.Systems;
using Content.Shared._Arcane.Administration;
using Content.Shared.Ghost.Components;
using Content.Shared.Mobs.Components;
using Content.Trauma.Common.Roles;
using Content.Trauma.Shared.BloodCult.Spells;
using Content.Trauma.Shared.Roles;
using Robust.Shared.Prototypes;
// Arcane-End

namespace Content.Trauma.Server.BloodCult.Gamerule;

public sealed partial class BloodCultRuleSystem : GameRuleSystem<BloodCultRuleComponent>
{
    [Dependency] private AntagSelectionSystem _antag = default!;
    [Dependency] private BloodCultSystem _cult = default!;
    [Dependency] private EmergencyShuttleSystem _emergencyShuttle = default!; // Arcane
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private GibbingSystem _gibbing = default!;
    [Dependency] private HumanoidProfileSystem _humanoid = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private RoundEndSystem _roundEnd = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private MetaDataSystem _meta = default!; // Arcane
    [Dependency] private StationSystem _station = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<BloodCultistComponent> _cultistQuery = default!;
    [Dependency] private EntityQuery<BloodCultLeaderComponent> _leaderQuery = default!;
    [Dependency] private EntityQuery<BloodCultRuleComponent> _query = default!;
    [Dependency] private EntityQuery<BloodCultTargetComponent> _targetQuery = default!;
    [Dependency] private EntityQuery<ConstructComponent> _constructQuery = default!;
    [Dependency] private EntityQuery<SoulShardComponent> _soulShardQuery = default!;

    private static readonly Color AnnounceColor = Color.FromHex("#dc143c");

    private List<EntityUid> _targets = new();
    private int? _narSieSummonedRound; // Arcane

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        foreach (var ent in EntityQueryEnumerator<BloodCultTargetComponent>())
        {
            if (ent.Comp.NextExiled is not { } exiled || now < exiled) // Arcane-Edit: exiled < now > now < exiled
                continue;

            ReplaceLostTarget(ent); // Arcane-Edit: Inline target release > ReplaceLostTarget
            RemCompDeferred(ent, ent.Comp);
        }
    }

    // Arcane-Start: A removed winning rule must not allow another god in the same round.
    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        _narSieSummonedRound = null;
    }
    // Arcane-End

    // Arcane-Start: Reuse the active rule tick for the delayed cult victory.
    protected override void ActiveTick(EntityUid uid, BloodCultRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        if (GameTicker.RunLevel != GameRunLevel.InRound ||
            component.NarSieRoundEndAt is not { } end || _timing.CurTime < end)
            return;

        component.NarSieRoundEndAt = null;
        _roundEnd.EndRound();
    }
    // Arcane-End

    protected override void Started(Entity<BloodCultRuleComponent, GameRuleComponent> ent, ref GameRuleStartedEvent args)
    {
        base.Started(ent, ref args);

        if (!_station.TryGetRandomStation(out var station))
        {
            Log.Error($"Ending {ToPrettyString(ent)} since there is no station");
            ForceEndSelf((ent, ent.Comp2));
            return;
        }

        var comp = ent.Comp1;
        comp.Station = station.Value;

        PickTarget((ent, comp));
        /* // Arcane-Edit-Start: PickTarget now handles missing targets during selection and replacement.
        if (comp.OfferingTarget == null)
        {
            Log.Warning($"Couldn't find an offering target, cult won't need it");
            comp.TargetSacrificed = true;
            DirtyField(ent, comp, nameof(BloodCultRuleComponent.TargetSacrificed));
        }
        */ // Arcane-Edit-End

        while (comp.RitualAreas.Count < comp.AreaCount)
        {
            var area = _random.Pick(comp.AreaPool);
            // TODO: maybe verify that the map has the area, only really matters for reach but that shouldnt have a cult anyway
            if (!comp.RitualAreas.Contains(area))
                comp.RitualAreas.Add(area);
        }
        DirtyField(ent, comp, nameof(BloodCultRuleComponent.RitualAreas));
    }

    // Arcane-Start: Release the target for ended rules and direct component removal.
    protected override void Ended(Entity<BloodCultRuleComponent> rule, ref GameRuleEndedEvent args)
    {
        base.Ended(rule, ref args);
        SetOfferingTarget(rule, null);
    }

    [SubscribeLocalEvent]
    private void OnRuleShutdown(Entity<BloodCultRuleComponent> rule, ref ComponentShutdown args)
        => SetOfferingTarget(rule, null, dirty: false);
    // Arcane-End

    protected override void AppendRoundEndText(Entity<BloodCultRuleComponent> ent, ref RoundEndTextAppendEvent args)
    {
        base.AppendRoundEndText(ent, ref args);

        var (uid, comp) = ent;
        var winText = Loc.GetString($"blood-cult-condition-{comp.WinCondition.ToString().ToLower()}");
        args.AddLine(winText);

        args.AddLine(Loc.GetString("blood-cultists-list-start"));

        var sessionData = _antag.GetAntagIdentifiers(uid);
        foreach (var (_, data, name) in sessionData)
        {
            var lising = Loc.GetString("blood-cultists-list-name", ("name", name), ("user", data.UserName));
            args.AddLine(lising);
        }
    }

    [SubscribeLocalEvent]
    private void OnSacrificed(ref BloodCultSacrificedEvent args)
    {
        var rule = args.Rule;
        if (args.Target != rule.Comp.OfferingTarget)
            return;

        rule.Comp.TargetSacrificed = true;
        // Arcane-Edit-Start: Clear the target marker before the victim's queued deletion can reroll it.
        SetOfferingTarget(rule, null);
        DirtyField(rule, rule.Comp, nameof(BloodCultRuleComponent.TargetSacrificed));
        // Arcane-Edit-End
        AnnounceToCult(rule, "Nar'Sie's target has been sacrificed! Summon her to your realm and elevate your cult to godhood!");
    }

    [SubscribeLocalEvent]
    private void OnNarsieSummoned(ref BloodCultNarsieSummonedEvent args)
    {
        // Arcane-Edit-Start: Validate the source rune, invoker and active cult before granting victory.
        if (GameTicker.RunLevel == GameRunLevel.PostRound || !_cult.IsCultist(args.User) ||
            _cult.GetRule(args.User) is not { } rule || !HasComp<GameRuleComponent>(rule) ||
            !HasComp<ActiveGameRuleComponent>(rule) || !rule.Comp.TargetSacrificed ||
            TerminatingOrDeleted(args.Rune) || !TryComp<CultRuneRendingComponent>(args.Rune, out var rending) ||
            _cult.GetRule(args.Rune)?.Owner != rule.Owner)
        {
            Log.Debug($"Nar'Sie summon from {ToPrettyString(args.Rune)} by {ToPrettyString(args.User)} rejected.");
            return;
        }
        // Arcane-Edit-End

        // Arcane-Start: Do not grant a second Nar'Sie victory to another cult this round.
        if (rule.Comp.NarSieSummoned || _narSieSummonedRound == GameTicker.RoundId)
            return;

        _narSieSummonedRound = GameTicker.RoundId;
        // Arcane-End

        rule.Comp.NarSieSummoned = true;
        DirtyField(rule, rule.Comp, nameof(BloodCultRuleComponent.NarSieSummoned));
        rule.Comp.WinCondition = CultWinCondition.Win;
        rule.Comp.NarSieRoundEndAt = _timing.CurTime + rule.Comp.NarSieRoundEndDelay; // Arcane-Edit: _roundEnd.EndRound() > Schedule the victory deadline.

        var cultists = rule.Comp.Cultists;
        rule.Comp.Cultists = new();
        foreach (var ent in cultists)
        {
            if (Deleted(ent))
                continue;

            var harvester = Spawn(rule.Comp.HarvesterPrototype, Transform(ent).Coordinates);
            _cult.CopyMember(ent, harvester);
            if (_mind.GetMind(ent) is { } mind)
                _mind.TransferTo(mind, harvester, ghostCheckOverride: true); // Arcane-Edit: TransferTo(mind, harvester) > TransferTo(mind, harvester, ghostCheckOverride: true)
            _gibbing.Gib(ent);
        }

        Spawn(rending.NarsiePrototype, Transform(args.Rune).Coordinates); // Arcane
    }

    [SubscribeLocalEvent(before: [typeof(AntagObjectivesSystem)])]
    private void OnAntagEntitySelected(Entity<BloodCultRuleComponent> rule, ref AfterAntagEntitySelectedEvent args)
    {
        var mob = args.EntityUid;
        _cult.SetCultRule(mob, rule);
        if (!_constructQuery.HasComp(mob) && !_soulShardQuery.HasComp(mob))
        {
            // Arcane-Edit-Start: Do not register the same cultist twice.
            if (!rule.Comp.Cultists.Contains(mob))
                rule.Comp.Cultists.Add(mob);
            // Arcane-Edit-End
            UpdateCultistAppearance(mob, rule.Comp.Stage, rule.Comp.EyeColor);
            UpdateCultStage(rule.Comp);
        }

        // W pvs
        var query = EntityQueryEnumerator<BloodCultMemberComponent>();
        foreach (var ent in query)
        {
            if (ent.Comp.Rule != rule.Owner)
                continue;

            Dirty(ent);

            if (!_cultistQuery.TryComp(ent, out var cultist))
                continue;

            Dirty(ent, cultist);

            if (_leaderQuery.TryComp(ent, out var leader))
                Dirty(ent, leader);
        }
    }

    [SubscribeLocalEvent]
    private void OnCultistRemove(Entity<BloodCultistComponent> cultist, ref ComponentShutdown args)
    {
        CheckCultDefeat(cultist, removed: true); // Arcane-Edit: Remove member; CheckRoundShouldEnd > CheckCultDefeat(cultist, removed: true)

        if (TerminatingOrDeleted(cultist.Owner))
            return;

        RemoveAllCultItems(cultist);
        RemoveCultistAppearance(cultist.AsNullable());

        if (_cult.GetSpells(cultist) is { } spells)
        {
            // this should happen anyway from mind events but just incase
            RemComp(spells, spells.Comp);
        }
    }

    // Arcane-Start
    [SubscribeLocalEvent(after: [typeof(RoleEffectsSystem)])]
    private void OnCultistMindAdded(Entity<BloodCultistRoleComponent> role, ref RoleMindAddedEvent args)
    {
        if (!_query.TryComp(role.Comp.Rule, out var cult) || TerminatingOrDeleted(role.Comp.Rule) ||
            !HasComp<GameRuleComponent>(role.Comp.Rule) || !HasComp<ActiveGameRuleComponent>(role.Comp.Rule) ||
            !TryComp<BloodCultMemberComponent>(args.Mob, out var member))
            return;

        if (member.Rule != role.Comp.Rule)
            _cult.SetCultRule(args.Mob, role.Comp.Rule);

        if (cult.NarSieSummoned || !IsCultistBody(args.Mob))
            return;

        // The old body's cleanup removed the spell component and its prepared spells.
        EnsureComp<BloodCultSpellsComponent>(args.Mind);

        if (cult.Cultists.Contains(args.Mob))
            return;

        cult.Cultists.Add(args.Mob);
        UpdateCultistAppearance(args.Mob, cult.Stage, cult.EyeColor);
        UpdateCultStage(cult);
    }
    // Arcane-End

    [SubscribeLocalEvent]
    private void OnCultistsStateChanged(Entity<BloodCultistComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            CheckCultDefeat(ent); // Arcane-Edit: CheckRoundShouldEnd() > CheckCultDefeat(ent)
    }

    // Arcane-Start: Grid change notifications must be enabled while this target exists.
    [SubscribeLocalEvent]
    private void OnTargetStartup(Entity<BloodCultTargetComponent> ent, ref ComponentStartup args)
        => _meta.AddFlag(ent, MetaDataFlags.ExtraTransformEvents);

    [SubscribeLocalEvent]
    private void OnTargetRemove(Entity<BloodCultTargetComponent> ent, ref ComponentRemove args)
    {
        if (!TerminatingOrDeleted(ent))
            _meta.RemoveFlag(ent, MetaDataFlags.ExtraTransformEvents);
    }

    [SubscribeLocalEvent]
    private void OnTargetMetaFlagRemoveAttempt(Entity<BloodCultTargetComponent> ent, ref MetaFlagRemoveAttemptEvent args)
    {
        if (ent.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ToRemove &= ~MetaDataFlags.ExtraTransformEvents;
    }
    // Arcane-End

    [SubscribeLocalEvent]
    private void OnTargetShutdown(Entity<BloodCultTargetComponent> ent, ref ComponentShutdown args)
    {
        ReplaceLostTarget(ent); // Arcane-Edit: Inline target reassignment > ReplaceLostTarget
    }

    // Arcane-Start
    private void ReplaceLostTarget(Entity<BloodCultTargetComponent> target)
    {
        var rule = target.Comp.Rule;
        target.Comp.Rule = EntityUid.Invalid;
        if (TerminatingOrDeleted(rule) || !_query.TryComp(rule, out var comp) || comp.OfferingTarget != target.Owner)
            return;

        if (HasComp<GameRuleComponent>(rule) && HasComp<ActiveGameRuleComponent>(rule) &&
            !EntityManager.IsQueuedForDeletion(rule) && GameTicker.RunLevel != GameRunLevel.PostRound)
            PickTarget((rule, comp), target.Owner);
        else
            SetOfferingTarget((rule, comp), null);
    }
    // Arcane-End

    [SubscribeLocalEvent]
    private void OnTargetGridChanged(Entity<BloodCultTargetComponent> ent, ref GridUidChangedEvent args)
    {
        var rule = ent.Comp.Rule;
        if (TerminatingOrDeleted(ent) || !_query.TryComp(rule, out var comp) || comp.OfferingTarget != ent.Owner) // Arcane-Edit: Target and rule checks > also verify OfferingTarget ownership
            return; // shutdown will handle it when detaching

        var station = _station.GetOwningStation(args.NewGrid);
        // Arcane-Edit-Start: Only returning to the station resets the continuous exile deadline.
        if (station == comp.Station)
            ent.Comp.NextExiled = null;
        else
            ent.Comp.NextExiled ??= _timing.CurTime + ent.Comp.ExileTime;
        // Arcane-Edit-End
    }

    public bool Convert(EntityUid rule, EntityUid target, [ForbidLiteral] ProtoId<AntagSpecifierPrototype> specifier)
    {
        // Arcane-Start
        if (TryComp<PunishmentRestrictionComponent>(target, out var restriction) && restriction.HardRestricted)
            return false;
        // Arcane-End
        if (!TryComp<AntagSelectionComponent>(rule, out var antag))
        {
            Log.Error($"Bad gamerule {ToPrettyString(rule)} was missing AntagSelectionComponent!");
            return false;
        }

        if (!_actorQuery.TryComp(target, out var actor))
            return false;

        _antag.ForceMakeAntag(actor.PlayerSession, (rule, antag), ProtoMan.Index(specifier));
        return true;
    }

    // Arcane-Edit-Start: Revalidate defeat after synchronous mind and role effects have settled.
    private void CheckCultDefeat(EntityUid member, bool removed = false)
    {
        var query = AllEntityQuery<BloodCultRuleComponent>();
        while (query.MoveNext(out var uid, out var cult))
        {
            var wasMember = removed ? cult.Cultists.RemoveAll(cultist => cultist == member) > 0 : cult.Cultists.Contains(member);
            if (wasMember && CanEvaluateDefeat((uid, cult)) && !HasSurvivingCultists((uid, cult)))
                QueueLocalEvent(new CultDefeatCheckEvent(uid));
        }
    }

    private bool CanEvaluateDefeat(Entity<BloodCultRuleComponent> rule)
        => !TerminatingOrDeleted(rule) && HasComp<GameRuleComponent>(rule) &&
           HasComp<ActiveGameRuleComponent>(rule) && !rule.Comp.NarSieSummoned &&
           rule.Comp.WinCondition != CultWinCondition.Win && GameTicker.RunLevel != GameRunLevel.PostRound;

    private bool IsCultistBody(EntityUid body)
        => !TerminatingOrDeleted(body) && _cultistQuery.HasComp(body) && HasComp<MobStateComponent>(body) &&
           !HasComp<GhostComponent>(body) && !_constructQuery.HasComp(body) && !_soulShardQuery.HasComp(body);

    private bool HasSurvivingCultists(Entity<BloodCultRuleComponent> rule)
    {
        foreach (var cultist in rule.Comp.Cultists)
        {
            if (IsCultistBody(cultist) && (_mob.IsAlive(cultist) || _mob.IsCritical(cultist)) &&
                _mind.GetMind(cultist) is { } mind &&
                !TerminatingOrDeleted(mind) && TryComp<MindComponent>(mind, out var mindComp) &&
                mindComp.OwnedEntity == cultist && _cult.MindGetRule(mind)?.Owner == rule.Owner)
                return true;
        }

        return false;
    }

    private sealed class CultDefeatCheckEvent(EntityUid rule) : EntityEventArgs
    {
        public readonly EntityUid Rule = rule;
    }

    [SubscribeLocalEvent]
    private void OnCultDefeatCheck(CultDefeatCheckEvent args)
    {
        if (!_query.TryComp(args.Rule, out var cult) || !CanEvaluateDefeat((args.Rule, cult)) ||
            HasSurvivingCultists((args.Rule, cult)))
            return;

        cult.WinCondition = CultWinCondition.Failure;

        // In mixed modes the rest of the round continues after the cult is defeated.
        if (!cult.EndRoundOnCultDefeat || GameTicker.GetActiveGameRules().Any(HasComp<RampingStationEventSchedulerComponent>))
            return;

        // A defeated cult calls evacuation instead of skipping straight to the scoreboard.
        if (cult.DefeatEvacuationRequested || GameTicker.RunLevel != GameRunLevel.InRound ||
            _emergencyShuttle.EmergencyShuttleArrived)
            return;

        cult.DefeatEvacuationRequested = true;
        _roundEnd.RequestRoundEnd(checkCooldown: false);
    }
    // Arcane-Edit-End

    private void PickTarget(Entity<BloodCultRuleComponent> rule, EntityUid? excluded = null) // Arcane-Edit: PickTarget(rule) > PickTarget(rule, excluded)
    {
        var comp = rule.Comp;
        // Arcane-Edit-Start
        SetOfferingTarget(rule, comp.TargetSacrificed
            ? null
            : PickTarget(comp.Station, excluded));
        // Arcane-Edit-End

        if (comp.OfferingTarget is { } target)
        {
            AnnounceToCult(rule, $"Nar'Sie demands the sacrifice of {Name(target)}!");
            var ev = new CultTargetAssignedEvent(rule, target);
            RaiseLocalEvent(ref ev);
        }
        // Arcane-Start: As at round start, waive the sacrifice if no replacement exists.
        else if (!comp.TargetSacrificed)
        {
            Log.Warning($"Couldn't find an offering target, cult won't need it");
            comp.TargetSacrificed = true;
            DirtyField(rule, comp, nameof(BloodCultRuleComponent.TargetSacrificed));
        }
        // Arcane-End
    }

    // Arcane-Start
    private void SetOfferingTarget(Entity<BloodCultRuleComponent> rule, EntityUid? target, bool dirty = true)
    {
        var previous = rule.Comp.OfferingTarget;
        if (previous == target)
            return;

        rule.Comp.OfferingTarget = target;

        if (previous is { } old && _targetQuery.TryComp(old, out var marker) && marker.Rule == rule.Owner)
        {
            marker.Rule = EntityUid.Invalid;
            // Another rule may select this living target in the same tick.
            if (!TerminatingOrDeleted(old) && !EntityManager.IsQueuedForDeletion(old))
                RemComp(old, marker);
        }

        if (target is { } assigned)
            EnsureComp<BloodCultTargetComponent>(assigned).Rule = rule.Owner;

        if (dirty && !TerminatingOrDeleted(rule))
            DirtyField(rule, rule.Comp, nameof(BloodCultRuleComponent.OfferingTarget));
    }
    // Arcane-End

    private EntityUid? PickTarget(EntityUid station, EntityUid? excluded) // Arcane-Edit: PickTarget(station) > PickTarget(station, excluded)
    {
        _targets.Clear();
        // TODO: use mind pools, prioritize command and sec before literally everyone
        var query = EntityQueryEnumerator<ActorComponent, HumanoidProfileComponent, MindContainerComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var mc))
        {
            // never include cultists as targets or people off station
            // Arcane-Edit-Start
            if (uid == excluded || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                mc.Mind is not { } mind || _cult.IsMindCultist(mind) || _station.GetOwningStation(uid) != station)
                continue;
            // Arcane-Edit-End

            // multiple cults cant target the same guy
            if (_targetQuery.HasComp(uid))
                continue;

            _targets.Add(uid);
        }

        return _targets.Count > 0 ? _random.Pick(_targets) : null;
    }

    public void AnnounceToCult(Entity<BloodCultRuleComponent> rule, string message)
    {
        var clients = new List<INetChannel>();
        foreach (var cultist in rule.Comp.Cultists)
        {
            if (_actorQuery.TryComp(cultist, out var actor))
                clients.Add(actor.PlayerSession.Channel);
        }
        var channel = ChatChannel.Server;
        _chat.ChatMessageToMany(channel, message, message, rule, false, true, clients, AnnounceColor);
    }

    private void RemoveAllCultItems(Entity<BloodCultistComponent> cultist)
    {
        if (!_inventory.TryGetContainerSlotEnumerator(cultist.Owner, out var enumerator))
            return;

        while (enumerator.MoveNext(out var container))
        {
            if (container.ContainedEntity != null && HasComp<CultItemComponent>(container.ContainedEntity.Value))
                _container.Remove(container.ContainedEntity.Value, container, true, true);
        }

        foreach (var item in _hands.EnumerateHeld(cultist.Owner))
        {
            if (TryComp(item, out CultItemComponent? cultItem) && !cultItem.AllowUseToEveryone &&
                !_hands.TryDrop(cultist.Owner, item, null, false, false))
                QueueDel(item);
        }
    }

    private void RemoveCultistAppearance(Entity<BloodCultistComponent?> cultist)
    {
        if (!Resolve(cultist, ref cultist.Comp))
            return;

        if (cultist.Comp.OriginalEyeColor is { } eyeColor)
            _humanoid.SetEyeColor(cultist, eyeColor);
        RemComp<PentagramComponent>(cultist);
    }

    private void UpdateCultStage(BloodCultRuleComponent cultRule)
    {
        var cultistsCount = cultRule.Cultists.Count;
        var prevStage = cultRule.Stage;

        if (cultistsCount >= cultRule.PentagramThreshold)
        {
            cultRule.Stage = CultStage.Pentagram;
            SelectRandomLeader(cultRule);
        }
        else if (cultistsCount >= cultRule.RedEyeThreshold)
            cultRule.Stage = CultStage.RedEyes;
        else
            cultRule.Stage = CultStage.Start;

        if (cultRule.Stage != prevStage)
            UpdateCultistsAppearance(cultRule);
    }

    private void UpdateCultistsAppearance(BloodCultRuleComponent cultRule)
    {
        var stage = cultRule.Stage;
        var eyeColor = cultRule.EyeColor;
        foreach (var cultist in cultRule.Cultists)
        {
            UpdateCultistAppearance(cultist, stage, eyeColor);
        }
    }

    private void UpdateCultistAppearance(EntityUid uid, CultStage stage, Color ruleEyeColor)
    {
        if (stage == CultStage.Pentagram)
            EnsureComp<PentagramComponent>(uid);
        else
            RemComp<PentagramComponent>(uid);

        if (stage == CultStage.Start)
        {
            RemoveCultistAppearance(uid);
            return;
        }

        if (!TryComp<BloodCultistComponent>(uid, out var cultist) || cultist.OriginalEyeColor != null)
            return;

        if (_humanoid.GetEyeColor(uid) is { } eyeColor)
            cultist.OriginalEyeColor = eyeColor;
        _humanoid.SetEyeColor(uid, ruleEyeColor);
    }

    /// <summary>
    ///     A crutch while we have no NORMAL voting system. The DarkRP one fucking sucks.
    /// </summary>
    private void SelectRandomLeader(BloodCultRuleComponent cultRule)
    {
        if (cultRule.LeaderSelected)
            return;

        var candidates = new List<EntityUid>(cultRule.Cultists);
        candidates.RemoveAll(
            entity =>
                TryComp(entity, out PullableComponent? pullable) && pullable.BeingPulled ||
                TryComp(entity, out CuffableComponent? cuffable) && cuffable.CuffedHandCount > 0);

        if (candidates.Count == 0)
            return;

        var leader = _random.Pick(candidates);
        AddComp<BloodCultLeaderComponent>(leader);
        cultRule.LeaderSelected = true;
        cultRule.CultLeader = leader;
    }
}
