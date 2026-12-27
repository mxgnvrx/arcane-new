using Content.Server.Power.Components;
using Content.Server.Power.NodeGroups;

namespace Content.Arcane.Server.Silicons.MalfAi;

/// <summary>A physical, independently recoverable challenge in a captured power district.</summary>
[RegisterComponent]
public sealed partial class MalfAiOccupationNodeComponent : Component
{
    internal MalfAiOccupation? Occupation;
}

/// <summary>Visible local clue on the APC that supplies the occupied district.</summary>
[RegisterComponent]
public sealed partial class MalfAiOccupiedApcComponent : Component
{
    internal MalfAiOccupation? Occupation;
}

internal sealed class MalfAiOccupation(MalfAiRuleComponent rule, EntityUid node, EntityUid apc, EntityUid grid,
    string sector, TimeSpan warmupUntil, TimeSpan activeUntil, ApcNet domain,
    EntityUid[] sourceApcs, IReadOnlyList<(EntityUid Uid, ApcPowerReceiverComponent Receiver)> plan)
{
    public readonly MalfAiRuleComponent Rule = rule;
    public readonly EntityUid Node = node;
    public readonly EntityUid Apc = apc;
    public readonly EntityUid Grid = grid;
    public readonly ApcNet Domain = domain;
    public readonly EntityUid[] SourceApcs = sourceApcs;
    public readonly IReadOnlyList<(EntityUid Uid, ApcPowerReceiverComponent Receiver)> Plan = plan;
    public Vector2 Position;
    public readonly string Sector = sector;
    public readonly TimeSpan WarmupUntil = warmupUntil;
    public readonly TimeSpan ActiveUntil = activeUntil;
    public readonly Dictionary<EntityUid, ApcPowerReceiverComponent> Machines = new();
    public bool Active;
    public int LastDisplayedSeconds = -1;
}

public sealed partial class MalfAiRuleComponent
{
    public const int OccupationCost = 50;
    public const int OccupationLinks = 3;
    public const int OccupationWarmup = 12;
    public const int OccupationDuration = 180;
    public const int OccupationCooldown = 240;
    public const int OccupationMachineLimit = 6;
    internal TimeSpan OccupationReady;
    internal MalfAiOccupation? Occupation;
}
