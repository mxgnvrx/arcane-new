using Content.Server.Antag;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.Preferences.Managers;
using Content.Shared.Antag;
using Content.Shared.Body;
using Content.Shared.GameTicking.Rules;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Preferences;
using Robust.Shared.Prototypes;

namespace Content.Server.GameTicking.Rules;

public sealed partial class AntagLoadProfileRuleSystem : GameRuleSystem<AntagLoadProfileRuleComponent>
{
    [Dependency] private HumanoidProfileSystem _humanoidProfile = default!;
    [Dependency] private IServerPreferencesManager _prefs = default!;
    [Dependency] private SharedVisualBodySystem _visualBody = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AntagLoadProfileRuleComponent, AntagSelectEntityEvent>(OnSelectEntity);
    }

    private void OnSelectEntity(Entity<AntagLoadProfileRuleComponent> ent, ref AntagSelectEntityEvent args)
    {
        if (args.Handled)
            return;

        var profile = args.Session != null
            ? _prefs.GetValidatedSelectedCharacter(args.Session) // Arcane-Edit: Revalidate permissions at spawn
            : HumanoidCharacterProfile.RandomWithSpecies();


        if (profile?.Species is not { } speciesId || !ProtoMan.Resolve(speciesId, out var species))
        {
            species = ProtoMan.Index(HumanoidCharacterProfile.DefaultSpecies);
        }

        if (ent.Comp.SpeciesOverride != null
            && (ent.Comp.AlwaysUseSpeciesOverride || ( ent.Comp.SpeciesOverrideBlacklist?.Contains(new ProtoId<SpeciesPrototype>(species.ID)) ?? false))) // Goob edit
        {
            species = ProtoMan.Index(ent.Comp.SpeciesOverride.Value);
        }

        // <Trauma>
        if (ent.Comp.SpeciesHardOverride is {} hardOverride)
            species = ProtoMan.Index(hardOverride);
        // </Trauma>

        args.Entity = Spawn(species.Prototype, args.Coords);
        if (profile is { } sourceProfile) // Arcane-Edit: Keep the original profile for the hard species override.
        {
            // Arcane-Start: Do not apply a different species' appearance to a forced antagonist body.
            var humanoidProfile = sourceProfile.WithSpecies(species.ID);
            if (ent.Comp.SpeciesHardOverride is not null && sourceProfile.Species != humanoidProfile.Species)
                humanoidProfile = humanoidProfile.WithCharacterAppearance(
                    HumanoidCharacterAppearance.DefaultWithSpecies(humanoidProfile.Species, humanoidProfile.Sex));
            // Arcane-End
            _visualBody.ApplyProfileTo(args.Entity.Value, humanoidProfile);
            _humanoidProfile.ApplyProfileTo(args.Entity.Value, humanoidProfile);
        }
    }
}
