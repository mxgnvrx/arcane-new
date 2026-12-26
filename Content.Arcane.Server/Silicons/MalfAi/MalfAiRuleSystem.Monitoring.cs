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
        if (!HasComp<MalfAiLinkedComponent>(args.Device))
            return;

        var rules = EntityQueryEnumerator<MalfAiRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var rule, out _))
        {
            var specialization = MalfAiSpecialization.None;
            if (rule.Role.IsValid() && !TerminatingOrDeleted(rule.Role) &&
                TryComp<MalfAiRoleComponent>(rule.Role, out var role))
                specialization = role.Specialization;

            if (rule.Links.Count >= ThresholdFor(specialization) && rule.Links.ContainsKey(args.Device) &&
                RuleMatchesGrid(rule, args.Grid))
            {
                args.ExtraLoad += ParasiticLoadWatts;
                return;
            }
        }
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
