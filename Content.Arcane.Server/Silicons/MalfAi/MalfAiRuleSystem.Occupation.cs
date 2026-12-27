using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Cargo.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Server.Research.Components;
using Content.Shared.Cargo.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Lathe;
using Content.Shared.Research.Components;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    internal static readonly EntProtoId OccupationNodeProto = "MalfAiOccupationNode";
    private static readonly TimeSpan OccupationResetDelay = TimeSpan.FromSeconds(5);

    private void InitializeOccupation()
    {
        SubscribeLocalEvent<MalfAiOccupationNodeComponent, ExaminedEvent>(OnOccupationExamine);
        SubscribeLocalEvent<MalfAiOccupiedApcComponent, ExaminedEvent>(OnOccupiedApcExamine);
        SubscribeLocalEvent<MalfAiOccupationNodeComponent, GetVerbsEvent<AlternativeVerb>>(OnOccupationResetVerb);
        SubscribeLocalEvent<MalfAiOccupationNodeComponent, MalfAiRepairEvent>(OnOccupationReset);
        SubscribeLocalEvent<MalfAiOccupationNodeComponent, ComponentShutdown>(OnOccupationNodeShutdown);
        SubscribeLocalEvent<MalfAiOccupiedApcComponent, ComponentShutdown>(OnOccupiedApcShutdown);
        SubscribeLocalEvent<MalfAiOccupationNodeComponent, EntityTerminatingEvent>(OnOccupationNodeTerminating);
        SubscribeLocalEvent<MalfAiOccupationNodeComponent, AnchorStateChangedEvent>(OnOccupationAnchorChanged);
        SubscribeLocalEvent<MalfAiOccupationNodeComponent, EmpPulseEvent>(OnOccupationEmp, after: [typeof(ApcSystem)]);
        InitializeOccupationGuards();
    }

    internal int OccupationStage(MalfAiRuleComponent rule) =>
        rule.Occupation is { } occupation ? occupation.Active ? 2 : 1 : 0;

    internal int OccupationSeconds(MalfAiRuleComponent rule) =>
        rule.Occupation is { } occupation
            ? SecondsLeft(occupation.Active ? occupation.ActiveUntil : occupation.WarmupUntil)
            : 0;

    internal int OccupationCooldownSeconds(MalfAiRuleComponent rule) => SecondsLeft(rule.OccupationReady);
    internal EntityUid? OccupationApc(MalfAiRuleComponent rule) => rule.Occupation?.Apc;

    internal bool CanStartOccupation(MalfAiRuleComponent rule, MalfAiRoleComponent role) =>
        _config.GetCVar(ArcaneCVars.MalfAiOccupationEnabled) && rule.Occupation == null &&
        Timing.CurTime >= rule.OccupationReady &&
        role.Cpu >= MalfAiRuleComponent.OccupationCost && !role.Completed && !rule.Finalizing && !rule.Cured &&
        rule.Outcome == MalfAiOutcome.Pending && rule.Brain is { } brain &&
        TryActive(brain, out var current, out var currentRole) && current == rule && role == currentRole &&
        ActiveLinks(rule) >= MalfAiRuleComponent.OccupationLinks;

    internal bool CanStartOccupation(MalfAiRuleComponent rule, MalfAiRoleComponent role, EntityUid apc) =>
        TryGetOccupationPreview(rule, role, apc, out _, out _);

    internal bool TryGetOccupationPreview(MalfAiRuleComponent rule, MalfAiRoleComponent role, EntityUid apc,
        out EntityUid[] machineIds, out EntityUid[] sourceApcs)
    {
        machineIds = [];
        sourceApcs = [];
        if (!TryPlanOccupation(rule, role, apc, out _, out var sources, out var plan, out _, out _))
            return false;
        machineIds = plan.Select(device => device.Uid).ToArray();
        sourceApcs = sources;
        return true;
    }

    private bool TryPlanOccupation(MalfAiRuleComponent rule, MalfAiRoleComponent role, EntityUid apc,
        [NotNullWhen(true)] out ApcNet? domain, out EntityUid[] sourceApcs,
        out List<(EntityUid Uid, ApcPowerReceiverComponent Receiver)> plan, out EntityCoordinates coords, out EntityUid grid)
    {
        domain = default!;
        sourceApcs = [];
        plan = [];
        coords = default;
        grid = default;
        if (!CanStartOccupation(rule, role) ||
            !TryMajorDomain(rule, apc, out domain, out sourceApcs) ||
            sourceApcs.Any(source => HasComp<MalfAiOccupiedApcComponent>(source)) ||
            !TryOccupationPlacement(rule.Station, apc, out coords, out grid))
            return false;

        plan = OccupationCandidates(apc, domain);
        return plan.Count > 0;
    }

    private bool TryStartOccupation(MalfAiRuleComponent rule, MalfAiRoleComponent role, EntityUid apc)
    {
        if (!TryPlanOccupation(rule, role, apc, out var domain, out var sourceApcs, out var plan, out var coords, out var grid))
            return false;

        var now = Timing.CurTime;
        var warmupUntil = now + TimeSpan.FromSeconds(MalfAiRuleComponent.OccupationWarmup);
        var node = Spawn(OccupationNodeProto, coords);
        if (!TryComp<MalfAiOccupationNodeComponent>(node, out var marker) ||
            Transform(node).GridUid != grid || !Transform(node).Anchored)
        {
            QueueDel(node);
            return false;
        }

        var occupation = new MalfAiOccupation(rule, node, apc, grid,
            new MalfAiSector(GetNetEntity(apc), StockArea(apc) ?? string.Empty).DisplayName(),
            warmupUntil,
            warmupUntil + TimeSpan.FromSeconds(MalfAiRuleComponent.OccupationDuration), domain, sourceApcs, plan)
        {
            Position = Transform(node).LocalPosition,
        };
        rule.Occupation = occupation;
        marker.Occupation = occupation;
        foreach (var source in occupation.SourceApcs)
            EnsureComp<MalfAiOccupiedApcComponent>(source).Occupation = occupation;
        rule.OccupationReady = now + TimeSpan.FromSeconds(MalfAiRuleComponent.OccupationCooldown);
        rule.Window?.MarkDirty();

        _sparks.DoSparks(node);
        _popup.PopupEntity(Loc.GetString("malf-ai-occupation-local-warmup"), node);
        _chat.DispatchStationAnnouncement(rule.Station, Loc.GetString("malf-ai-occupation-warmup-announcement",
            ("sector", occupation.Sector), ("seconds", MalfAiRuleComponent.OccupationWarmup)), playDefaultSound: false);
        return true;
    }

    // Only stationary industrial/supply machinery, never medical equipment even if it is technically a lathe.
    // Unknown/future prototypes opt out rather than accidentally denying life-saving treatment.
    private bool IsOccupationMachine(EntityUid uid)
    {
        if (HasComp<CargoOrderConsoleComponent>(uid) || HasComp<CargoPalletConsoleComponent>(uid) ||
            HasComp<CargoBountyConsoleComponent>(uid) || HasComp<ResearchConsoleComponent>(uid) ||
            HasComp<ResearchServerControlConsoleComponent>(uid))
            return true;

        if (!HasComp<LatheComponent>(uid))
            return false;

        return MetaData(uid).EntityPrototype?.ID is
            "Autolathe" or "Protolathe" or "CircuitImprinter" or "ExosuitFabricator" or
            "EngineeringTechFab" or "CargoTechFab" or "ScienceTechFab" or "ServiceTechFab" or
            "SecurityTechFab" or "AmmoTechFab" or "OreProcessor" or "Sheetifier" or "CutterMachine" or "UniformPrinter";
    }

    private List<(EntityUid Uid, ApcPowerReceiverComponent Receiver)> OccupationCandidates(EntityUid apc, ApcNet domain)
    {
        var devices = new List<(EntityUid, ApcPowerReceiverComponent)>();
        foreach (var device in MajorCandidates(apc, domain, overlap: true))
        {
            if (IsOccupationMachine(device.Uid))
                devices.Add((device.Uid, device.Receiver));
            if (devices.Count >= MalfAiRuleComponent.OccupationMachineLimit)
                break;
        }
        return devices;
    }

    private bool TryOccupationPlacement(EntityUid station, EntityUid apc, out EntityCoordinates coords, out EntityUid grid)
    {
        coords = default;
        grid = default;
        if (Transform(apc).GridUid is not { } targetGrid || !TryComp<MapGridComponent>(targetGrid, out var map))
            return false;

        var origin = _maps.LocalToTile(targetGrid, map, Transform(apc).Coordinates);
        // Keep the node visibly separate from its breaker, and never put it in a doorway.
        var excluded = new HashSet<(EntityUid Grid, Vector2i Tile)> { (targetGrid, origin) };
        while (TryFindSafeSpawnTile(station, apc, targetGrid, excluded, out var candidate, out var tile))
        {
            excluded.Add((targetGrid, tile));
            var busy = false;
            foreach (var anchored in _maps.GetAnchoredEntities(targetGrid, map, tile))
            {
                if (HasComp<DoorComponent>(anchored) || HasComp<ApcComponent>(anchored) ||
                    HasComp<MalfAiOccupationNodeComponent>(anchored))
                {
                    busy = true;
                    break;
                }
            }

            if (busy)
                continue;

            coords = candidate;
            grid = targetGrid;
            return true;
        }

        return false;
    }

    // Existing occupation may coexist with a running finale. It is not a new victory condition.
    private bool IsOccupationLive(MalfAiOccupation occupation)
    {
        var rule = occupation.Rule;
        if (!_config.GetCVar(ArcaneCVars.MalfAiOccupationEnabled) || !ReferenceEquals(rule.Occupation, occupation) ||
            rule.Cured || rule.Outcome != MalfAiOutcome.Pending || rule.Brain is not { } brain ||
            !TryActive(brain, out var current, out var role) || current != rule || role.Completed ||
            Timing.CurTime >= occupation.ActiveUntil ||
            !TryMajorDomain(rule, occupation.Apc, out var domain, out var sources) ||
            !ReferenceEquals(occupation.Domain, domain) || !occupation.SourceApcs.SequenceEqual(sources) ||
            IsRemoving(occupation.Node) || Paused(occupation.Node) || IsRemoving(occupation.Grid) ||
            !TryComp<MalfAiOccupationNodeComponent>(occupation.Node, out var marker) ||
            !ReferenceEquals(marker.Occupation, occupation))
            return false;

        foreach (var source in occupation.SourceApcs)
        {
            if (!TryComp<MalfAiOccupiedApcComponent>(source, out var anchor) ||
                !ReferenceEquals(anchor.Occupation, occupation))
                return false;
        }

        var node = Transform(occupation.Node);
        return node.Anchored && node.ParentUid == occupation.Grid && node.GridUid == occupation.Grid &&
               Vector2.DistanceSquared(node.LocalPosition, occupation.Position) < 0.01f &&
               Transform(occupation.Apc).GridUid == occupation.Grid &&
               _stations.GetOwningStation(occupation.Node) == rule.Station;
    }

    private void TickOccupation(MalfAiRuleComponent rule)
    {
        if (rule.Occupation is not { } occupation)
            return;

        if (!IsOccupationLive(occupation))
        {
            ClearOccupation(rule);
            return;
        }

        if (!occupation.Active && Timing.CurTime >= occupation.WarmupUntil)
        {
            // The preview/commit selected these exact machines. Newly wired equipment is not a
            // replacement for a moved or disconnected target, even on the same captured feeder.
            foreach (var (uid, receiver) in occupation.Plan)
            {
                if (!OccupationReceiverInDomain(occupation, uid, receiver) ||
                    (!receiver.Powered || !_power.IsPoweredCalculate(receiver)) &&
                    !HasComp<MalfAiMachineIsolationComponent>(uid))
                    continue;

                AcquireMajorIsolation(uid, receiver, occupation);
                occupation.Machines.Add(uid, receiver);
            }

            if (occupation.Machines.Count == 0)
            {
                ClearOccupation(rule);
                return;
            }

            occupation.Active = true;
            _pointLight.SetColor(occupation.Node, Color.Red);
            _sparks.DoSparks(occupation.Node);
            _popup.PopupEntity(Loc.GetString("malf-ai-occupation-local-active"), occupation.Node);
            _chat.DispatchStationAnnouncement(rule.Station, Loc.GetString("malf-ai-occupation-active-announcement",
                ("sector", occupation.Sector), ("count", occupation.Machines.Count)), playDefaultSound: false);

            StartOccupationGuards(occupation);
            rule.Window?.MarkDirty();
        }

        if (occupation.Active)
        {
            // Ownership is attached to specific receivers. Reconnecting on another APC or mounting a
            // different machine never carries the old lease along, and no new target replaces it.
            foreach (var (uid, receiver) in occupation.Machines)
            {
                if (OccupationReceiverInDomain(occupation, uid, receiver))
                    continue;

                ReleaseMajorIsolation(uid, receiver, occupation);
                occupation.Machines.Remove(uid);
            }

            if (occupation.Machines.Count == 0)
            {
                ClearOccupation(rule);
                return;
            }

            TickOccupationGuards(occupation);
        }

        var seconds = OccupationSeconds(rule);
        if (seconds != occupation.LastDisplayedSeconds)
        {
            occupation.LastDisplayedSeconds = seconds;
            rule.Window?.MarkDirty();
        }
    }

    private bool OccupationReceiverInDomain(MalfAiOccupation occupation, EntityUid uid, ApcPowerReceiverComponent receiver) =>
        MajorReceiverInSector(occupation.Rule, uid, occupation.Apc, receiver, occupation.SourceApcs, occupation.Domain) &&
        IsOccupationMachine(uid);

    private void ClearOccupation(MalfAiRuleComponent rule, EntityUid? apc = null)
    {
        if (rule.Occupation is not { } occupation || apc is { } source && !occupation.SourceApcs.Contains(source))
            return;

        // Sever the owner reference first: removal of either marker can synchronously re-enter here.
        rule.Occupation = null;
        ClearOccupationGuards(occupation);
        foreach (var (uid, receiver) in occupation.Machines)
            ReleaseMajorIsolation(uid, receiver, occupation);
        occupation.Machines.Clear();

        if (!TerminatingOrDeleted(occupation.Node))
        {
            if (TryComp<MalfAiOccupationNodeComponent>(occupation.Node, out var marker))
            {
                CancelToolAttempts(marker);
                marker.Occupation = null;
            }
            if (!EntityManager.ShuttingDown && !IsRemoving(occupation.Node))
                QueueDel(occupation.Node);
        }

        foreach (var sourceApc in occupation.SourceApcs)
        {
            if (!TerminatingOrDeleted(sourceApc) &&
                TryComp<MalfAiOccupiedApcComponent>(sourceApc, out var anchor) &&
                ReferenceEquals(anchor.Occupation, occupation))
                RemComp<MalfAiOccupiedApcComponent>(sourceApc);
        }

        rule.Window?.MarkDirty();
        if (GameTicker.RunLevel == GameRunLevel.InRound && !EntityManager.ShuttingDown &&
            !IsRemoving(rule.Station))
            _chat.DispatchCompactStationAnnouncement(rule.Station,
                Loc.GetString("malf-ai-occupation-cleared", ("sector", occupation.Sector)), playDefaultSound: false);
    }

    private void OnOccupationExamine(Entity<MalfAiOccupationNodeComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Occupation is not { } occupation || !IsOccupationLive(occupation))
            return;
        args.PushMarkup(Loc.GetString(occupation.Active ? "malf-ai-occupation-examine-active" : "malf-ai-occupation-examine-warmup",
            ("seconds", OccupationSeconds(occupation.Rule)), ("sector", occupation.Sector)));
        if (args.IsInDetailsRange)
            args.PushText(Loc.GetString("malf-ai-occupation-examine-details"));
    }

    private void OnOccupiedApcExamine(Entity<MalfAiOccupiedApcComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Occupation is { } occupation && IsOccupationLive(occupation))
            args.PushText(Loc.GetString("malf-ai-occupation-apc-examine"));
    }

    private bool CanResetOccupation(Entity<MalfAiOccupationNodeComponent> ent, EntityUid user, EntityUid tool) =>
        ent.Comp.Occupation is { } occupation && IsOccupationLive(occupation) &&
        CanUseMultitool(ent.Owner, user, tool) && _interaction.InRangeUnobstructed(user, ent.Owner);

    private void OnOccupationResetVerb(Entity<MalfAiOccupationNodeComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } tool || !CanResetOccupation(ent, user, tool))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("malf-ai-occupation-reset"),
            Act = () =>
            {
                if (CanResetOccupation(ent, user, tool) && ent.Comp.Occupation is { } occupation)
                    StartToolAttempt(user, new ToolAttempt(ent, tool, ent.Comp, occupation.Rule, new MalfAiRepairEvent()),
                        OccupationResetDelay);
            },
        });
    }

    private void OnOccupationReset(Entity<MalfAiOccupationNodeComponent> ent, ref MalfAiRepairEvent args)
    {
        if (!TryFinishToolAttempt(ent, args, out var attempt) || !CanResetOccupation(ent, args.User, attempt.Tool) ||
            ent.Comp.Occupation is not { } occupation || attempt.Rule != occupation.Rule)
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("malf-ai-occupation-reset-complete"), ent.Owner, args.User);
        ClearOccupation(occupation.Rule);
    }

    private void OnOccupationNodeShutdown(Entity<MalfAiOccupationNodeComponent> ent, ref ComponentShutdown args)
    {
        CancelToolAttempts(ent.Comp);
        if (ent.Comp.Occupation is { } occupation)
            ClearOccupation(occupation.Rule);
    }

    private void OnOccupationNodeTerminating(Entity<MalfAiOccupationNodeComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ent.Comp.Occupation is { } occupation)
            ClearOccupation(occupation.Rule);
    }

    private void OnOccupationAnchorChanged(Entity<MalfAiOccupationNodeComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (!Transform(ent).Anchored && ent.Comp.Occupation is { } occupation)
            ClearOccupation(occupation.Rule);
    }

    private void OnOccupationEmp(Entity<MalfAiOccupationNodeComponent> ent, ref EmpPulseEvent args)
    {
        if (ent.Comp.Occupation is { } occupation)
            ClearOccupation(occupation.Rule);
    }

    private void OnOccupiedApcShutdown(Entity<MalfAiOccupiedApcComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Occupation is { } occupation)
            ClearOccupation(occupation.Rule);
    }
}
