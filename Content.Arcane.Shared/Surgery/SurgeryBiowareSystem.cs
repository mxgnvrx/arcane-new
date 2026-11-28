using Content.Medical.Common.Body;
using Content.Medical.Shared.Body;
using Content.Medical.Shared.Surgery.Conditions;
using Content.Shared.Body;
using Content.Shared.Body.Events;
using Content.Shared.Damage.Events;
using Content.Shared.Electrocution;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Stunnable;
using Robust.Shared.Network;

namespace Content.Arcane.Shared.Surgery;

public sealed partial class SurgeryBiowareSystem : EntitySystem
{
    [Dependency] private BodySystem _body = default!;
    [Dependency] private INetManager _net = default!;

    private static readonly ProtoId<SpeciesPrototype> Ipc = "IPC";

    [SubscribeLocalEvent]
    private void OnSurgeryValid(Entity<ArcaneBiowareSurgeryComponent> ent, ref SurgeryValidEvent args)
    {
        if (args.Cancelled)
            return;

        if (!TryComp<BodyPartComponent>(args.Part, out var part)
            || part.PartType != BodyPartType.Torso
            || _body.GetBody(args.Part) != args.Body)
        {
            args.Cancelled = true;
            return;
        }

        var isIpc = TryComp<HumanoidProfileComponent>(args.Body, out var profile) && profile.Species == Ipc;
        if (isIpc != ent.Comp.IpcOnly)
        {
            args.Cancelled = true;
            return;
        }

        if (HasAccess(args.User))
            return;

        args.Cancelled = true;
        args.Reason = Loc.GetString("surgery-bioware-research-locked");
    }

    private bool HasAccess(EntityUid surgeon)
    {
        if (_net.IsClient)
            return TryComp<ArcaneBiowareAccessComponent>(surgeon, out var access) && access.Unlocked;

        var query = new BiowareResearchAccessEvent(surgeon);
        RaiseLocalEvent(ref query);
        return query.Unlocked;
    }

    public void UpdateAccess(EntityUid surgeon, bool unlocked)
    {
        var access = EnsureComp<ArcaneBiowareAccessComponent>(surgeon);
        if (access.Unlocked == unlocked)
            return;

        access.Unlocked = unlocked;
        Dirty(surgeon, access);
    }

    [SubscribeLocalEvent]
    private void OnBleed(Entity<ArcaneReinforcedVesselsComponent> ent, ref BleedModifierEvent args)
    {
        args.BleedAmount *= 0.25f;
    }

    [SubscribeLocalEvent]
    private void OnStun(Entity<ArcaneSplicedNervesComponent> ent, ref StunDurationModifierEvent args)
    {
        args.Modifier *= 0.5f;
    }

    [SubscribeLocalEvent]
    private void OnStaminaDamage(Entity<ArcaneSplicedNervesComponent> ent, ref BeforeStaminaDamageEvent args)
    {
        if (args.Value > 0)
            args.Value *= 0.8f;
    }

    [SubscribeLocalEvent]
    private void OnElectrocutionAttempt(EntityUid uid, ArcaneGroundedNervesComponent component, ElectrocutionAttemptEvent args)
    {
        args.SiemensCoefficient *= 0.25f;
        args.Grounded = true;
    }
}

/// <summary>
/// Queries the server's live research at both surgery start and completion.
/// The surgeon's replicated UI state is not used to authorize the operation.
/// </summary>
[ByRefEvent]
public record struct BiowareResearchAccessEvent(EntityUid Surgeon, bool Unlocked = false);
