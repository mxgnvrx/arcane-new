// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Cuffs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Popups;
using Content.Trauma.Shared.Teleportation;
using Content.Trauma.Shared.Wizard.Teleport;
using System.Linq;

namespace Content.Trauma.Shared.BloodCult.Runes.Summon;

public sealed partial class CultRuneSummonSystem : EntitySystem
{
    [Dependency] private BloodCultSystem _cult = default!;
    [Dependency] private CultRuneSystem _rune = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    /* // Arcane-Edit-Start: Rune selection uses the owner system.
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    */ // Arcane-Edit-End
    [Dependency] private TeleportSystem _teleport = default!;

    [SubscribeLocalEvent]
    private void OnSummonRuneInvoked(Entity<CultRuneSummonComponent> rune, ref RuneInvokeEvent args)
    {
        var runeUid = rune.Owner;
        if (_rune.HasActiveRuneSelection(runeUid)) // Arcane-Edit: _ui.IsUiOpen > _rune.HasActiveRuneSelection
            return;

        if (_net.IsClient)
            return; // client can't predict cultists outside of pvs range sorry

        var cultistsQuery = EntityQueryEnumerator<BloodCultistComponent>();
        var warps = new List<WizardWarp>();
        while (cultistsQuery.MoveNext(out var cultistUid, out _))
        {
            if (args.Invokers.Any(ent => ent.Owner == cultistUid))
                continue;

            var metaData = MetaData(cultistUid);
            var netEnt = GetNetEntity(cultistUid, metaData);
            warps.Add(new(netEnt, metaData.EntityName));
        }

        var user = args.User;
        if (warps.Count == 0)
        {
            args.Popup = Loc.GetString("cult-rune-no-targets");
            return;
        }

        args.Handled = _rune.TryOpenRuneSelection(runeUid, user, warps); // Arcane-Edit: Direct UI setup and toggle > TryOpenRuneSelection
    }

    [SubscribeLocalEvent]
    private void OnCultistSelected(Entity<CultRuneSummonComponent> ent, ref WizardTeleportLocationSelectedMessage args)
    {
        // Arcane-Edit-Start
        if (!_rune.TryConsumeRuneSelection(ent.Owner, args, out var target) ||
            !_cult.IsCultist(target) || !HasComp<BloodCultistComponent>(target))
            return;

        var user = args.Actor;
        // Arcane-Edit-End

        // Recheck restraints at selection time. // Arcane-Edit: Client prediction > server selection
        if (TryComp(target, out CuffableComponent? cuffable) && cuffable.CuffedHandCount > 0)
        {
            _popup.PopupEntity(Loc.GetString("blood-cult-summon-cuffed"), ent, user);
            return;
        }

        var pos = Transform(ent).Coordinates;
        _teleport.Teleport(target, pos, ent.Comp.TeleportSound, user: user);
    }
}
