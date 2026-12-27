// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Trauma.Shared.BloodCult.UI;
using Content.Trauma.Shared.Teleportation;
using Content.Trauma.Shared.Wizard.Teleport;
using Robust.Shared.Audio.Systems;

namespace Content.Trauma.Shared.BloodCult.Runes.Teleport;

public sealed partial class CultRuneTeleportSystem : EntitySystem
{
    [Dependency] private BloodCultSystem _cult = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private TeleportSystem _teleport = default!;
    [Dependency] private CultRuneSystem _rune = default!; // Arcane

    [SubscribeLocalEvent]
    private void OnRunePlaced(Entity<CultRuneTeleportComponent> rune, ref RunePlacedEvent args)
    {
        _ui.OpenUi(rune.Owner, NameSelectorUiKey.Key, args.User);
    }

    [SubscribeLocalEvent]
    private void OnNameSelected(Entity<CultRuneTeleportComponent> rune, ref NameSelectedMessage args)
    {
        var name = args.Name.Trim();
        if (string.IsNullOrEmpty(name) || name == rune.Comp.Name)
            return;

        rune.Comp.Name = name;
        Dirty(rune);
    }

    [SubscribeLocalEvent]
    private void OnTeleportRuneInvoked(Entity<CultRuneTeleportComponent> rune, ref RuneInvokeEvent args)
    {
        var uid = rune.Owner;
        if (string.IsNullOrEmpty(rune.Comp.Name))
        {
            _ui.OpenUi(rune.Owner, NameSelectorUiKey.Key, args.User);
            return;
        }

        if (_rune.HasActiveRuneSelection(uid)) // Arcane-Edit: _ui.IsUiOpen > _rune.HasActiveRuneSelection
            return;

        var user = args.User;
        if (!TryGetTeleportRunes(out var runes, uid)) // Arcane-Edit: user > uid
        {
            args.Popup = Loc.GetString("cult-teleport-not-found");
            return;
        }

        args.Handled = _rune.TryOpenRuneSelection(uid, user, runes); // Arcane-Edit: Direct UI setup and toggle > TryOpenRuneSelection
    }

    [SubscribeLocalEvent]
    private void OnTeleportRuneSelected(Entity<CultRuneTeleportComponent> ent, ref WizardTeleportLocationSelectedMessage args)
    {
        var user = args.Actor;
        // Arcane-Edit-Start
        if (!_rune.TryConsumeRuneSelection(ent.Owner, args, out var dest) || dest == ent.Owner ||
            !TryComp<CultRuneTeleportComponent>(dest, out var destination) || string.IsNullOrEmpty(destination.Name))
            return;
        // Arcane-Edit-End

        var targets = _cult.GetMobsNearRune(ent, ent.Comp.TeleportGatherRange);
        var coords = Transform(dest).Coordinates;

        foreach (var target in targets)
        {
            // sounds played separately to avoid spam with multiple targets
            _teleport.Teleport(target, coords, user: user);
        }

        _audio.PlayPredicted(ent.Comp.TeleportOutSound, ent, user);
        _audio.PlayPredicted(ent.Comp.TeleportInSound, coords, user);
    }

    public bool TryGetTeleportRunes(out List<WizardWarp> runes, EntityUid? exclude = null)
    {
        runes = new List<WizardWarp>();
        var query = EntityQueryEnumerator<CultRuneTeleportComponent>();
        while (query.MoveNext(out var rune, out var comp))
        {
            if (rune == exclude || string.IsNullOrEmpty(comp.Name))
                continue;

            runes.Add(new(GetNetEntity(rune), comp.Name));
        }

        return runes.Count != 0;
    }
}
