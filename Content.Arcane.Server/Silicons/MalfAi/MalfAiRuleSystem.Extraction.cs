using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.StationRecords;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private const float VisionCheckInterval = 0.25f;

    private static bool CanPrepareExtraction(MalfAiRuleComponent rule) =>
        rule.Outcome == MalfAiOutcome.Pending && !rule.Finalizing && rule.Route != MalfAiRoute.Takeover &&
        rule.Required >= MalfAiRuleComponent.RequiredFragments && rule.Links.Count >= MalfAiRuleComponent.RequiredFragments;

    private (ICollection<ProtoId<AccessLevelPrototype>> Tags, ICollection<StationRecordKey> Keys) CollectionAccess(EntityUid brain)
    {
        // Preview and progress checks must not write logs on every reader.
        var items = _access.FindPotentialAccessItems(brain);
        var access = _access.FindAccessTags(brain, items);
        _access.FindStationRecordKeys(brain, out var keys, items);
        return (access, keys);
    }

    private enum SourceQuery
    {
        Collect,
        CheckWindow,
        BuildWindow,
    }

    private Dictionary<EntityUid, (string Id, string Name)>? CollectionSources(MalfAiRuleComponent rule, SourceQuery query)
    {
        var canCollect = CanPrepareExtraction(rule) && rule.Brain != null &&
            rule.Fragments.Count < MalfAiRuleComponent.RequiredFragments;
        if (!canCollect && query == SourceQuery.Collect)
            return null;

        if (query != SourceQuery.Collect && rule.Window is { } window)
        {
            // Only throttle labels. Collection eligibility always needs a fresh snapshot.
            if (!canCollect && Timing.CurTime < window.NextBeaconCheck)
                return null;

            window.NextBeaconCheck = canCollect ? null : Timing.CurTime + TimeSpan.FromSeconds(1);
        }

        // Nearest-beacon lookup scans the map. Share it between labels and collection eligibility.
        var sources = canCollect ? new Dictionary<EntityUid, (string Id, string Name)>(rule.Links.Count) : null;
        foreach (var uid in rule.Links.Keys)
        {
            var area = GetStockArea(uid);
            if (area is { } stock && sources != null && IsLiveLink(rule, uid))
                sources.Add(uid, stock);

            if (query == SourceQuery.Collect || !rule.Sectors.TryGetValue(uid, out var sector))
                continue;

            var name = area?.Name ?? string.Empty;
            if (sector.Beacon == name)
                continue;

            if (query == SourceQuery.CheckWindow)
            {
                if (rule.Window is { PendingStateUpdate: false } open)
                    open.MarkDirty();
                if (canCollect)
                    return null;
            }

            rule.Sectors[uid] = sector with { Beacon = name };
        }

        if (sources == null || sources.Count < MalfAiRuleComponent.RequiredFragments || rule.Brain is not { } brain)
            return null;

        var (access, keys) = CollectionAccess(brain);
        var districts = new HashSet<string>();
        foreach (var (uid, area) in sources)
        {
            // A finished read needs only its original district and a live APC until launch.
            if (rule.Fragments.GetValueOrDefault(uid) != area.Id &&
                TryComp<AccessReaderComponent>(uid, out var reader) && !_access.IsAllowed(access, keys, uid, reader))
            {
                sources.Remove(uid);
                continue;
            }

            districts.Add(area.Id);
        }

        // Skip expensive visibility checks if even unobstructed cameras cannot supply enough districts.
        if (districts.Count < MalfAiRuleComponent.RequiredFragments)
            return null;

        districts.Clear();
        foreach (var (uid, area) in sources)
        {
            if (rule.Fragments.GetValueOrDefault(uid) == area.Id || CameraSees(uid))
                districts.Add(area.Id);
            else
                sources.Remove(uid);
        }

        return districts.Count >= MalfAiRuleComponent.RequiredFragments ? sources : null;
    }

    private static bool CanCollect(MalfAiRuleComponent rule, EntityUid uid, string area) =>
        rule.Target == null && rule.Collecting == null && rule.Fragments.Count < MalfAiRuleComponent.RequiredFragments &&
        !rule.Fragments.ContainsKey(uid) && !rule.Fragments.ContainsValue(area);

    internal void TryCollect(MalfAiRuleComponent rule, EntityUid brain, NetEntity apc)
    {
        if (!TryGetEntity(apc, out var resolved) || resolved is not { } uid || !rule.Links.ContainsKey(uid))
            return;

        if (rule.Collecting == uid)
        {
            StopCollection(rule);
            return;
        }

        if (rule.Target != null || rule.Collecting != null || rule.Fragments.ContainsKey(uid) ||
            rule.Fragments.Count >= MalfAiRuleComponent.RequiredFragments ||
            CollectionSources(rule, SourceQuery.Collect) is not { } sources || !sources.TryGetValue(uid, out var area) ||
            !CanCollect(rule, uid, area.Id) || !_access.IsAllowed(brain, uid))
            return;

        rule.Collecting = uid;
        rule.CollectingArea = area.Id;
        rule.FragmentRemaining = rule.FragmentDuration;
        rule.VisionDelay = 0;
        rule.Window?.MarkDirty();
    }

    private static void StopCollection(MalfAiRuleComponent rule)
    {
        if (rule.Collecting == null)
            return;

        rule.Collecting = null;
        rule.CollectingArea = null;
        rule.FragmentRemaining = 0;
        rule.Window?.MarkDirty();
    }

    private void RefreshSources(MalfAiRuleComponent rule)
    {
        // A beacon may be renamed or removed independently of the link. During transmission
        // only key losses matter. Check the original districts again before a retry.
        foreach (var (uid, area) in rule.Fragments)
        {
            if (GetStockArea(uid)?.Id == area)
                continue;

            rule.Fragments.Remove(uid);
            rule.Window?.MarkDirty();
        }

        if (rule.Window is not { } window || window.PendingStateUpdate)
            return;

        var previous = window.LastSources;
        var current = CollectionSources(rule, SourceQuery.CheckWindow);
        if (window.PendingStateUpdate)
            return;

        if (current?.Count != previous?.Count)
        {
            window.MarkDirty();
            return;
        }

        if (current == null || previous == null)
            return;

        foreach (var (uid, area) in current)
        {
            if (previous.GetValueOrDefault(uid) == area)
                continue;

            window.MarkDirty();
            return;
        }
    }

    private void TickExtraction(MalfAiRuleComponent rule, EntityUid brain, float dt)
    {
        rule.SourceCheckDelay -= dt;
        if (rule.SourceCheckDelay <= 0)
        {
            rule.SourceCheckDelay = 1f;
            RefreshSources(rule);
        }

        if (rule.Collecting is not { } target || rule.CollectingArea is not { } district)
            return;

        rule.VisionDelay -= dt;
        var finishing = rule.FragmentRemaining <= dt;
        if (rule.VisionDelay <= 0 || finishing)
        {
            if (!CameraSees(target) || GetStockArea(target)?.Id != district ||
                !CollectionAccessAllowed(brain, target, finishing))
            {
                StopCollection(rule);
                _popup.PopupCursor(Loc.GetString("malf-ai-fragment-interrupted"), brain);
                return;
            }

            rule.VisionDelay = VisionCheckInterval;
        }

        var previous = MathF.Ceiling(rule.FragmentRemaining);
        rule.FragmentRemaining -= dt;
        if (finishing)
        {
            rule.Fragments.Add(target, district);
            StopCollection(rule);
            _popup.PopupCursor(Loc.GetString("malf-ai-fragment-collected", ("count", rule.Fragments.Count)), brain);
        }
        else if (previous != MathF.Ceiling(rule.FragmentRemaining))
            rule.Window?.MarkDirty();
    }

    private bool CollectionAccessAllowed(EntityUid brain, EntityUid target, bool finishing)
    {
        if (finishing)
            return _access.IsAllowed(brain, target);
        if (!TryComp<AccessReaderComponent>(target, out var reader) || !reader.Enabled)
            return true;

        var (access, keys) = CollectionAccess(brain);
        return _access.IsAllowed(access, keys, target, reader);
    }

    private bool HasTransmissionSources(MalfAiRuleComponent rule, List<string>? areas = null)
    {
        if (rule.Required < MalfAiRuleComponent.RequiredFragments || rule.Fragments.Count != MalfAiRuleComponent.RequiredFragments)
            return false;

        foreach (var (uid, id) in rule.Fragments)
        {
            if (!rule.FinaleLinks.Contains(uid) || GetStockArea(uid) is not { } area || area.Id != id)
                return false;

            areas?.Add(area.Name);
        }

        return true;
    }

    private void FillExtractionState(MalfAiRuleComponent rule, MalfAiState state)
    {
        state.Fragments = rule.Fragments.Count;
        if (rule.Collecting is { } collecting && !IsRemoving(collecting))
        {
            state.Collecting = GetNetEntity(collecting);
            state.FragmentRemaining = (int) MathF.Ceiling(rule.FragmentRemaining);
        }

        var sources = CollectionSources(rule, SourceQuery.BuildWindow);
        if (rule.Window is { } window)
            window.LastSources = sources;

        state.CanExtract = sources != null;
        state.CanTransmit = rule.Fragments.Count == MalfAiRuleComponent.RequiredFragments &&
            CanStartFinale(rule, MalfAiRoute.Extraction) && HasTransmissionSources(rule);
        state.Sectors.EnsureCapacity(rule.Sectors.Count);
        foreach (var (uid, sector) in rule.Sectors)
        {
            if (IsRemoving(uid))
                continue;

            state.Sectors.Add(sector with
            {
                Selected = rule.FinaleLinks.Contains(uid),
                Masked = rule.Mask?.Apc == uid,
                Fragment = rule.Fragments.ContainsKey(uid),
                CanCollect = sources != null && sources.TryGetValue(uid, out var area) && CanCollect(rule, uid, area.Id),
            });
        }
    }
}
