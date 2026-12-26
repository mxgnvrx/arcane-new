using System.Diagnostics.CodeAnalysis;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.GameTicking;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private void TickFinaleHints(MalfAiRuleComponent rule)
    {
        if (!rule.Finalizing || rule.HoldDuration <= 0f || rule.Held >= rule.HoldDuration)
            return;

        var stage = rule.Held >= rule.HoldDuration * 2f / 3f
            ? 2
            : rule.Held >= rule.HoldDuration / 3f
                ? 1
                : 0;
        if (stage <= rule.FinaleStage)
            return;

        rule.FinaleStage = stage;
        if (GameTicker.RunLevel != GameRunLevel.InRound || EntityManager.ShuttingDown || IsRemoving(rule.Station))
            return;

        var activeKeys = 0;
        foreach (var uid in rule.FinaleLinks)
        {
            if (rule.Links.ContainsKey(uid) && !IsRemoving(uid) && HasComp<MalfAiLinkedComponent>(uid) && Online(rule, uid))
                activeKeys++;
        }

        var needed = activeKeys - rule.Required + 1;
        if (needed <= 0)
            return;

        var seconds = Math.Max(1, (int) MathF.Ceiling(rule.HoldDuration - rule.Held));
        var message = Loc.GetString("malf-ai-finale-update", ("needed", needed), ("seconds", seconds));
        if (stage >= 2 && TryPickFinaleArea(rule, out var area))
            message += " " + Loc.GetString("malf-ai-finale-area", ("area", area));

        _chat.DispatchCompactStationAnnouncement(rule.Station, message, playDefaultSound: false);
    }

    private bool TryPickFinaleArea(MalfAiRuleComponent rule, [NotNullWhen(true)] out string? area)
    {
        area = null;
        var seen = new HashSet<string>();
        var count = 0;
        foreach (var uid in rule.FinaleLinks)
        {
            if (!rule.Links.ContainsKey(uid) || IsRemoving(uid) || !HasComp<MalfAiLinkedComponent>(uid) || !Online(rule, uid))
                continue;

            if (StockArea(uid) is not { } candidate || !seen.Add(candidate))
                continue;

            if (++count == 1 || RobustRandom.Next(count) == 0)
                area = candidate;
        }

        return area != null;
    }

    protected override void AppendRoundEndText(Entity<MalfAiRuleComponent> rule, ref RoundEndTextAppendEvent args)
    {
        if (rule.Comp.Mind == null || !rule.Comp.Role.IsValid() || TerminatingOrDeleted(rule.Comp.Role))
            return;

        args.AddLine(Loc.GetString("malf-ai-round-stats",
            ("captures", rule.Comp.Captures),
            ("repairs", rule.Comp.Repairs),
            ("aborts", rule.Comp.Aborts),
            ("cpu", rule.Comp.CpuSpent)));
    }
}
