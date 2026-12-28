using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;

namespace Content.Arcane.Server.Silicons.MalfAi;

public sealed partial class MalfAiRuleSystem
{
    private void InitializeMajorDefense()
    {
        SubscribeLocalEvent<MalfAiBastionComponent, DamageModifyEvent>(OnBastionDamage);
        SubscribeLocalEvent<MalfAiBastionComponent, ExaminedEvent>(OnBastionExamine);
    }

    // Invoked only after the common ability handler authenticates the brain and resolves its selected APC.
    // That handler charges the CPU, and only on success.
    private bool TryStartBastion(MalfAiRuleComponent rule, MalfAiRoleComponent role, EntityUid apc)
    {
        var now = Timing.CurTime;
        if (rule.Cured || rule.Outcome != MalfAiOutcome.Pending && !IsActiveReinforcement(rule) ||
            role.Cpu < rule.BastionCost || now < role.BastionReady || rule.Bastion != null ||
            !IsLiveLink(rule, apc) || ActiveLinks(rule) < rule.BastionUnlock ||
            HasComp<MalfAiBastionComponent>(rule.Core) || HasComp<MalfAiBastionComponent>(apc))
            return false;

        rule.Bastion = new(rule.Core, apc, now + rule.BastionDuration);
        role.BastionReady = now + rule.BastionCooldown;
        AddComp<MalfAiBastionComponent>(rule.Core).Rule = rule;
        AddComp<MalfAiBastionComponent>(apc).Rule = rule;
        _sparks.DoSparks(rule.Core);
        _sparks.DoSparks(apc);
        _popup.PopupEntity(Loc.GetString("malf-ai-bastion-core-raised", ("sector", BastionSector(rule, apc))), rule.Core);
        _popup.PopupEntity(Loc.GetString("malf-ai-bastion-node-raised"), apc);
        return true;
    }

    private string BastionSector(MalfAiRuleComponent rule, EntityUid apc) =>
        (rule.Sectors.TryGetValue(apc, out var sector) ? sector : new MalfAiSector(GetNetEntity(apc), string.Empty))
        .DisplayName();

    // Revalidate at the point of damage, not just at the next rule tick. A breaker,
    // power loss, transfer or an ended rule must not provide even one extra protected hit.
    private bool IsBastionLive(MalfAiRuleComponent rule, MalfAiBastion shield) =>
        Timing.CurTime < shield.Until && !rule.Cured &&
        (rule.Outcome == MalfAiOutcome.Pending || IsActiveReinforcement(rule)) &&
        rule.Core == shield.Core && !IsRemoving(shield.Core) && rule.Brain is { } brain &&
        TryComp<MalfAiBastionComponent>(shield.Core, out var core) && core.Rule == rule &&
        TryComp<MalfAiBastionComponent>(shield.Apc, out var anchor) && anchor.Rule == rule &&
        TryActive(brain, out var active, out _) && active == rule &&
        IsLiveLink(rule, shield.Apc);

    private void OnBastionDamage(Entity<MalfAiBastionComponent> ent, ref DamageModifyEvent args)
    {
        if (args.Target != ent.Owner || !args.Damage.AnyPositive() ||
            ent.Comp.Rule is not { Bastion: { } shield } rule ||
            ent.Owner != shield.Core && ent.Owner != shield.Apc || !IsBastionLive(rule, shield))
            return;

        // Never mutate the caller's specifier or diminish repairs/healing in a mixed packet.
        // This is a normal resistance, not godmode: attacks bypassing resistances remain valid.
        var reduced = new DamageSpecifier(args.Damage);
        foreach (var (type, value) in args.Damage.DamageDict)
        {
            if (value <= 0)
                continue;

            reduced.DamageDict[type] = FixedPoint2.Max(value / 4, FixedPoint2.Epsilon);
        }
        args.Damage = reduced;
    }

    private void OnBastionExamine(Entity<MalfAiBastionComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Rule is not { Bastion: { } shield } rule || !IsBastionLive(rule, shield))
            return;

        if (ent.Owner == shield.Core)
            args.PushText(Loc.GetString("malf-ai-bastion-core-examine", ("sector", BastionSector(rule, shield.Apc))));
        else if (ent.Owner == shield.Apc)
            args.PushText(Loc.GetString("malf-ai-bastion-node-examine"));
    }

    private void TickMajorDefense(MalfAiRuleComponent rule)
    {
        if (rule.Bastion is { } shield && !IsBastionLive(rule, shield))
            ClearMajorDefense(rule);
    }

    private void ClearMajorDefense(MalfAiRuleComponent rule, EntityUid? apc = null)
    {
        if (rule.Bastion is not { } shield || apc != null && apc != shield.Apc)
            return;

        rule.Bastion = null;
        Drop(shield.Core);
        Drop(shield.Apc);
        rule.Window?.MarkDirty();

        void Drop(EntityUid target)
        {
            if (IsRemoving(target) || !TryComp<MalfAiBastionComponent>(target, out var marker) || marker.Rule != rule)
                return;

            RemComp<MalfAiBastionComponent>(target);
            _popup.PopupEntity(Loc.GetString("malf-ai-bastion-faded"), target);
        }
    }
}
