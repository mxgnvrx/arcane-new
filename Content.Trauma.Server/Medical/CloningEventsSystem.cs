// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Cloning;
using Content.Server.Cloning.Components;
using Content.Server.Medical.Components;
using Content.Shared.DeviceLinking.Events;
using Content.Trauma.Common.Medical;
using Robust.Shared.Containers;
using Content.Shared.DeviceLinking; // Arcane

namespace Content.Trauma.Server.Medical;

/// <summary>
/// Connect cloning console to events.
/// Also handles scanner port connected event for completion
/// </summary>
public sealed partial class CloningEventsSystem : EntitySystem
{
    [Dependency] private CloningConsoleSystem _cloningConsole = default!;
    [Dependency] private SharedDeviceLinkSystem _deviceLinks = default!; // Arcane

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedicalScannerComponent, MapInitEvent>(OnMapInit); // Arcane
        SubscribeLocalEvent<MedicalScannerComponent, NewLinkEvent>(OnNewLink);
        SubscribeLocalEvent<MedicalScannerComponent, EntInsertedIntoContainerMessage>(OnSubjectInserted);
        SubscribeLocalEvent<MedicalScannerComponent, EntRemovedFromContainerMessage>(OnSubjectRemoved);

        SubscribeLocalEvent<CloningConsoleComponent, ScannerConnectedEvent>(OnScannerConnected);
        SubscribeLocalEvent<CloningConsoleComponent, ScannerDisconnectedEvent>(OnScannerDisconnected);
    }

    private void OnNewLink(Entity<MedicalScannerComponent> ent, ref NewLinkEvent args)
    {
        if (args.Sink != ent.Owner || args.SinkPort != MedicalScannerComponent.ScannerPort || args.SourcePort != CloningConsoleComponent.ScannerPort)
            return;

        // Arcane-Start
        ConnectScanner(ent, args.Source);
    }

    private void OnMapInit(Entity<MedicalScannerComponent> ent, ref MapInitEvent args)
    {
        RestoreConnectedConsole(ent);
    }

    private void RestoreConnectedConsole(Entity<MedicalScannerComponent> ent)
    {
        if (ent.Comp.ConnectedConsole != null || !TryComp<DeviceLinkSinkComponent>(ent, out var sink))
            return;

        foreach (var source in sink.LinkedSources)
        {
            if (!_deviceLinks.GetLinks(source, ent).Contains((CloningConsoleComponent.ScannerPort, MedicalScannerComponent.ScannerPort)))
                continue;

            ConnectScanner(ent, source);
            break;
        }
    }

    private void ConnectScanner(Entity<MedicalScannerComponent> ent, EntityUid console)
    {
        // Arcane-End
        // cloning console does this too but there's no harm
        // Arcane-Edit-Start
        if (ent.Comp.ConnectedConsole is { } oldConsole && oldConsole != console && !TerminatingOrDeleted(oldConsole))
        {
            var disconnect = new ScannerDisconnectedEvent(ent.Owner);
            RaiseLocalEvent(oldConsole, ref disconnect);
        }

        ent.Comp.ConnectedConsole = console;

        if (!Transform(ent).Anchored)
        {
            var disconnect = new ScannerDisconnectedEvent(ent.Owner);
            RaiseLocalEvent(console, ref disconnect);
            return;
        }

        var ev = new ScannerConnectedEvent(ent.Owner);
        RaiseLocalEvent(console, ref ev);

        if (ent.Comp.BodyContainer.ContainedEntity is { } subject)
        {
            var inserted = new ScannerInsertedEvent(ent.Owner, subject);
            RaiseLocalEvent(console, ref inserted);
        }
        // Arcane-Edit-End
    }

    private void OnSubjectInserted(Entity<MedicalScannerComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        // Arcane-Edit-Start: validate container, restore saved links on pre-initialized maps, and ignore unanchored insertions
        if (args.Container != ent.Comp.BodyContainer)
            return;

        RestoreConnectedConsole(ent);

        if (ent.Comp.ConnectedConsole is not {} console || !Transform(ent).Anchored)
            return;
        // Arcane-Edit-End

        var ev = new ScannerInsertedEvent(ent, args.Entity);
        RaiseLocalEvent(console, ref ev);
    }

    private void OnSubjectRemoved(Entity<MedicalScannerComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        // Arcane-Edit-Start: restore saved links on pre-initialized maps before checking ConnectedConsole
        if (args.Container != ent.Comp.BodyContainer)
            return;

        RestoreConnectedConsole(ent);

        if (ent.Comp.ConnectedConsole is not {} console)
            return;
        // Arcane-Edit-End

        var ev = new ScannerEjectedEvent(ent, args.Entity);
        RaiseLocalEvent(console, ref ev);
    }

    private void OnScannerConnected(Entity<CloningConsoleComponent> ent, ref ScannerConnectedEvent args)
    {
        ent.Comp.GeneticScanner = args.Scanner; // Arcane
        _cloningConsole.RecheckConnections(ent, ent.Comp.CloningPod, args.Scanner, ent);
    }

    private void OnScannerDisconnected(Entity<CloningConsoleComponent> ent, ref ScannerDisconnectedEvent args)
    {
        // Arcane-Start
        if (ent.Comp.GeneticScanner != args.Scanner)
            return;

        ent.Comp.GeneticScanner = null;
        // Arcane-End
        _cloningConsole.UpdateUserInterface(ent, ent);
    }
}
