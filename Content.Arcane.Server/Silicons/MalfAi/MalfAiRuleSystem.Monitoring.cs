using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.EntitySystems;
using Content.Shared.GameTicking.Components;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed class MalfAiMonitoringSystem : EntitySystem
{
    public const double ParasiticLoadWatts = 2500d;
    public const int TelemetryThreshold = 2;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PowerMonitoringGridAnomalyEvent>(OnGridAnomaly);
        SubscribeLocalEvent<PowerMonitoringDeviceLoadEvent>(OnDeviceLoad);
    }

    private void OnGridAnomaly(ref PowerMonitoringGridAnomalyEvent args)
    {
        if (args.RogueConsumer)
            return;

        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var rule, out _))
        {
            if (rule.Finalizing && rule.Links.Count > 0 && RuleMatchesGrid(rule, args.Grid))
            {
                args.RogueConsumer = true;
                return;
            }
        }
    }

    private void OnDeviceLoad(ref PowerMonitoringDeviceLoadEvent args)
    {
        var linked = HasComp<MalfAiLinkedComponent>(args.Device);
        if ((!linked && !HasComp<MalfAiDecoyComponent>(args.Device)) || HasComp<MalfAiMaskedComponent>(args.Device))
            return;

        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var rule, out _))
        {
            var showLoad = linked ? ShowsLinkedLoad(rule, args.Device) : rule.Decoy?.Target == args.Device;
            if (!showLoad || !RuleMatchesGrid(rule, args.Grid))
                continue;

            args.ExtraLoad += ParasiticLoadWatts;
            return;
        }
    }

    private bool ShowsLinkedLoad(MalfAiRuleComponent rule, EntityUid device)
    {
        var specialization = MalfAiSpecialization.None;
        if (rule.Role.IsValid() && !TerminatingOrDeleted(rule.Role) &&
            TryComp<MalfAiRoleComponent>(rule.Role, out var role))
            specialization = role.Specialization;

        var count = rule.Links.Count;
        if (specialization == MalfAiSpecialization.Stealth && rule.Mask is { } mask && rule.Links.ContainsKey(mask.Apc))
            count--;

        return count >= ThresholdFor(specialization) && rule.Links.ContainsKey(device);
    }

    private static int ThresholdFor(MalfAiSpecialization specialization) => specialization switch
    {
        MalfAiSpecialization.Stealth => 4,
        MalfAiSpecialization.Expansion => 1,
        _ => TelemetryThreshold,
    };

    private bool RuleMatchesGrid(MalfAiRuleComponent rule, EntityUid grid)
    {
        if (rule.Core.IsValid() && !TerminatingOrDeleted(rule.Core) && Transform(rule.Core).GridUid == grid)
            return true;

        foreach (var link in rule.Links.Keys)
        {
            if (!TerminatingOrDeleted(link) && Transform(link).GridUid == grid)
                return true;
        }

        return false;
    }
}
