using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server.Power.Components;
using Content.Server.Power.NodeGroups;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    // One electrical district can contain multiple APC supplies. Never authorize a merged LV
    // network based on its first APC alone, nor follow it across grids or into an unknown supply.
    private const float MajorDomainSourceRadius = 24f;

    internal bool TryMajorDomain(MalfAiRuleComponent rule, EntityUid source,
        [NotNullWhen(true)] out ApcNet? net, out EntityUid[] sourceApcs)
    {
        sourceApcs = [];
        if (!TryResolveMajorDomain(rule, source, out net))
            return false;

        sourceApcs = SnapshotSources(net);
        return true;
    }

    private bool TryResolveMajorDomain(MalfAiRuleComponent rule, EntityUid source,
        [NotNullWhen(true)] out ApcNet? net, IReadOnlyList<EntityUid>? expectedApcs = null, ApcNet? expectedNet = null)
    {
        if (!TryPhysicalMajorDomain(rule.Station, source, out net, expectedApcs, expectedNet))
            return false;

        foreach (var member in net.Apcs)
        {
            if (!IsLiveLink(rule, member.Owner))
            {
                net = null;
                return false;
            }
        }

        return true;
    }

    // Only the already committed supply set can authorize a victory incident after the AI
    // itself leaves. No controller checks here; the incident owner checks repair protection.
    internal bool TryCommittedMajorDomain(EntityUid station, EntityUid source, IReadOnlySet<EntityUid> authorizedSources,
        [NotNullWhen(true)] out ApcNet? net, out EntityUid[] sourceApcs)
    {
        sourceApcs = [];
        if (!TryPhysicalMajorDomain(station, source, out net))
            return false;

        foreach (var member in net.Apcs)
        {
            if (!authorizedSources.Contains(member.Owner))
            {
                net = null;
                return false;
            }
        }

        sourceApcs = SnapshotSources(net);
        return true;
    }

    private static EntityUid[] SnapshotSources(ApcNet net)
    {
        var sources = new EntityUid[net.Apcs.Count];
        for (var i = 0; i < sources.Length; i++)
            sources[i] = net.Apcs[i].Owner;
        Array.Sort(sources);
        return sources;
    }

    // This check is bounded by the supply count, not the number of LV cable providers.
    // In particular, never enumerate the cable network for an already active lease on every tick.
    private bool TryPhysicalMajorDomain(EntityUid station, EntityUid source,
        [NotNullWhen(true)] out ApcNet? net, IReadOnlyList<EntityUid>? expectedApcs = null, ApcNet? expectedNet = null)
    {
        net = null;
        if (IsRemoving(source) || Paused(source) || !TryComp<ApcComponent>(source, out var apc) ||
            apc.Net is not ApcNet current || current.Removed ||
            current.Apcs.Count is < 1 or > MalfAiRuleComponent.SectorIsolationApcs ||
            expectedNet != null && !ReferenceEquals(current, expectedNet) ||
            expectedApcs != null && expectedApcs.Count != current.Apcs.Count)
            return false;

        var origin = Transform(source);
        if (!origin.Anchored || origin.GridUid is not { } grid)
            return false;

        var containsSource = false;
        foreach (var member in current.Apcs)
        {
            var uid = member.Owner;
            if (IsRemoving(uid) || Paused(uid) || member.Deleted || !member.MainBreakerEnabled ||
                member.Net != current || !TryComp<ApcPowerProviderComponent>(uid, out var provider) ||
                provider.Net != current || _stations.GetOwningStation(uid) != station ||
                expectedApcs != null && !expectedApcs.Contains(uid))
                return false;

            var transform = Transform(uid);
            if (!transform.Anchored || transform.GridUid != grid ||
                Vector2.DistanceSquared(origin.LocalPosition, transform.LocalPosition) >
                MajorDomainSourceRadius * MajorDomainSourceRadius)
                return false;

            containsSource |= uid == source;
        }

        if (!containsSource)
            return false;
        net = current;
        return true;
    }

    internal bool MajorReceiverInSector(MalfAiRuleComponent rule, EntityUid uid, EntityUid source,
        ApcPowerReceiverComponent receiver, IReadOnlyList<EntityUid>? expectedApcs = null, ApcNet? expectedNet = null) =>
        TryResolveMajorDomain(rule, source, out var net, expectedApcs, expectedNet) &&
        MajorReceiverOnDomain(uid, source, receiver, net);

    internal bool CommittedMajorReceiverInSector(EntityUid station, EntityUid uid, EntityUid source,
        ApcPowerReceiverComponent receiver, IReadOnlyList<EntityUid> expectedApcs, ApcNet? expectedNet = null) =>
        TryPhysicalMajorDomain(station, source, out var net, expectedApcs, expectedNet) &&
        MajorReceiverOnDomain(uid, source, receiver, net);

    private bool MajorReceiverOnDomain(EntityUid uid, EntityUid source, ApcPowerReceiverComponent receiver, ApcNet net)
    {
        if (IsRemoving(uid) || Paused(uid) || receiver.Deleted ||
            !TryComp<ApcPowerReceiverComponent>(uid, out var current) || !ReferenceEquals(receiver, current) ||
            receiver.Provider is not { } provider || provider.Deleted || IsRemoving(provider.Owner) ||
            provider.Net != net)
            return false;

        var grid = Transform(source).GridUid;
        var target = Transform(uid);
        var supply = Transform(provider.Owner);
        return grid != null && target.Anchored && target.ParentUid == grid &&
               supply.Anchored && supply.ParentUid == grid;
    }

    // A standard machine's provider is usually the nearest LV cable, not the APC entity.
    // Only traverse providers of the authorized ApcNet, and only while building a new plan.
    internal IEnumerable<ApcPowerReceiverComponent> MajorDomainReceivers(EntityUid source, ApcNet net)
    {
        foreach (var provider in net.Providers)
        {
            if (provider.Deleted || provider.Net != net || IsRemoving(provider.Owner))
                continue;
            foreach (var receiver in provider.LinkedReceivers)
            {
                if (ReferenceEquals(receiver.Provider, provider) && MajorReceiverOnDomain(receiver.Owner, source, receiver, net))
                    yield return receiver;
            }
        }
    }

    internal List<(EntityUid Uid, ApcPowerReceiverComponent Receiver, int Priority)> MajorCandidates(
        MalfAiRuleComponent rule, EntityUid source, bool overlap = false) =>
        TryMajorDomain(rule, source, out var net, out _) ? MajorCandidates(source, net, overlap) : [];

    internal List<(EntityUid Uid, ApcPowerReceiverComponent Receiver, int Priority)> MajorCandidates(
        EntityUid source, ApcNet net, bool overlap = false)
    {
        var devices = new List<(EntityUid Uid, ApcPowerReceiverComponent Receiver, int Priority)>();
        var seen = new HashSet<EntityUid>();
        foreach (var receiver in MajorDomainReceivers(source, net))
        {
            var uid = receiver.Owner;
            var priority = MajorMachinePriority(uid);
            if (priority >= 0 && seen.Add(uid) && (receiver.Powered && _power.IsPoweredCalculate(receiver) ||
                    overlap && HasComp<MalfAiMachineIsolationComponent>(uid)))
                devices.Add((uid, receiver, priority));
        }

        devices.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : a.Uid.CompareTo(b.Uid));
        return devices;
    }
}
