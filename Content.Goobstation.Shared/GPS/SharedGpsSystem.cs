// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.GPS.Components;
using Content.Shared.UserInterface;

// Arcane-Start
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
// Arcane-End

namespace Content.Goobstation.Shared.GPS;

public abstract partial class SharedGpsSystem : EntitySystem
{
    [Dependency] protected SharedUserInterfaceSystem UiSystem = default!;
    [Dependency] private IConfigurationManager _nameConfig = default!; // Arcane

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GPSComponent, BeforeActivatableUIOpenEvent>(OnOpen);

        SubscribeLocalEvent<GPSComponent, GpsSetTrackedEntityMessage>(OnSetTrackedEntity);
        SubscribeLocalEvent<GPSComponent, GpsSetGpsNameMessage>(OnSetGpsName);
        SubscribeLocalEvent<GPSComponent, GpsSetInDistressMessage>(OnSetInDistress);
        SubscribeLocalEvent<GPSComponent, GpsSetEnabledMessage>(OnSetEnabled);

        SubscribeLocalEvent<GPSComponent, AfterAutoHandleStateEvent>(OnHandleState);
    }

    private void OnHandleState(Entity<GPSComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        UpdateUi(ent);
    }

    private void OnOpen(Entity<GPSComponent> ent, ref BeforeActivatableUIOpenEvent args)
    {
        Dirty(ent);
    }

    private void OnSetTrackedEntity(Entity<GPSComponent> ent, ref GpsSetTrackedEntityMessage args)
    {
        ent.Comp.TrackedEntity = args.NetEntity;
        DirtyField(ent.Owner, ent.Comp, nameof(GPSComponent.TrackedEntity));
        UpdateUi(ent);
    }

    private void OnSetGpsName(Entity<GPSComponent> ent, ref GpsSetGpsNameMessage args)
    {
        // Arcane-Start
        if (args.GpsName == null ||
            args.GpsName.Length > _nameConfig.GetCVar(CCVars.MaxNameLength) ||
            ent.Comp.GpsName == args.GpsName)
            return;
        // Arcane-End

        ent.Comp.GpsName = args.GpsName;
        DirtyField(ent.Owner, ent.Comp, nameof(GPSComponent.GpsName));
        UpdateUi(ent);
    }

    private void OnSetInDistress(Entity<GPSComponent> ent, ref GpsSetInDistressMessage args)
    {
        ent.Comp.InDistress = args.InDistress;
        DirtyField(ent.Owner, ent.Comp, nameof(GPSComponent.InDistress));
        UpdateUi(ent);
    }

    private void OnSetEnabled(Entity<GPSComponent> ent, ref GpsSetEnabledMessage args)
    {
        ent.Comp.Enabled = args.Enabled;
        DirtyField(ent.Owner, ent.Comp, nameof(GPSComponent.Enabled));
        UpdateUi(ent);
    }

    protected virtual void UpdateUi(Entity<GPSComponent> ent) { }
}
