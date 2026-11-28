using Content.Arcane.Shared.Surgery;
using Content.Server.Research.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Mind;
using Content.Shared.NPC.Systems;
using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Content.Shared.Station.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Arcane.Server.Surgery;

public sealed partial class SurgeryBiowareResearchSystem : EntitySystem
{
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private ResearchSystem _research = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private ServerStationJobsSystem _jobs = default!;
    [Dependency] private SurgeryBiowareSystem _bioware = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly ProtoId<TechnologyPrototype> ExperimentalSurgery = "ExperimentalSurgery";
    private static readonly TimeSpan AccessRefreshInterval = TimeSpan.FromSeconds(1);
    private TimeSpan _nextAccessRefresh;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextAccessRefresh)
            return;

        _nextAccessRefresh = _timing.CurTime + AccessRefreshInterval;
        var query = EntityQueryEnumerator<ArcaneBiowareAccessComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            _bioware.UpdateAccess(uid, HasAccess(uid));
        }
    }

    [SubscribeLocalEvent]
    private void OnResearchAccess(ref BiowareResearchAccessEvent args)
    {
        args.Unlocked = HasAccess(args.Surgeon);
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        if (HasComp<HandsComponent>(args.Entity))
            _bioware.UpdateAccess(args.Entity, HasAccess(args.Entity));
    }

    [SubscribeLocalEvent]
    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        RemComp<ArcaneBiowareAccessComponent>(args.Entity);
    }

    private bool HasAccess(EntityUid surgeon)
    {
        if (_mind.TryGetMind(surgeon, out _, out var mind))
            return HasAccess(surgeon, mind.UserId);

        return HasAccess(surgeon, null);
    }

    private bool HasAccess(EntityUid surgeon, NetUserId? userId)
    {
        Entity<ResearchServerComponent, TechnologyDatabaseComponent>? crewServer = null;
        Entity<ResearchServerComponent, TechnologyDatabaseComponent>? factionServer = null;
        var servers = EntityQueryEnumerator<ArcaneBiowareResearchServerComponent, ResearchServerComponent, TechnologyDatabaseComponent>();
        while (servers.MoveNext(out var uid, out var access, out var server, out var database))
        {
            if (!_faction.IsMember(surgeon, access.Faction))
                continue;

            if (!access.StationCrew)
                SelectOldest(ref factionServer, (uid, server, database));
            else if (userId is { } user &&
                     _station.GetOwningStation(uid) is { } station &&
                     _jobs.TryGetPlayerJobs(station, user, out _))
                SelectOldest(ref crewServer, (uid, server, database));
        }

        // An existing station crew assignment wins over a secondary faction membership.
        return (crewServer ?? factionServer) is { } selected
            && _research.IsNetworkTechnologyUnlocked((selected.Owner, selected.Comp1), ExperimentalSurgery);
    }

    private static void SelectOldest(ref Entity<ResearchServerComponent, TechnologyDatabaseComponent>? selected,
        Entity<ResearchServerComponent, TechnologyDatabaseComponent> candidate)
    {
        if (selected == null || candidate.Comp1.Id < selected.Value.Comp1.Id)
            selected = candidate;
    }
}
