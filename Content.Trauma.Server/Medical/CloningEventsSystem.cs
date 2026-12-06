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

    private void ConnectScanner(Entity<MedicalScannerComponent> ent, EntityUid console)
    {
        // Arcane-End
        // cloning console does this too but there's no harm
        var ev = new ScannerConnectedEvent(ent.Owner);
        // Arcane-Edit-Start
        RaiseLocalEvent(console, ref ev);
        ent.Comp.ConnectedConsole = console;
        // Arcane-Edit-End
    }

    private void OnSubjectInserted(Entity<MedicalScannerComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container != ent.Comp.BodyContainer) // Arcane-Edit: require cached console and patient container > validate container before restoring saved link
            return;

        // Arcane-Start
        if (ent.Comp.ConnectedConsole == null && TryComp<DeviceLinkSinkComponent>(ent, out var sink))
        {
            // Loading a map restores the device link without raising NewLinkEvent.
            foreach (var source in sink.LinkedSources)
            {
                if (!_deviceLinks.GetLinks(source, ent).Contains((CloningConsoleComponent.ScannerPort, MedicalScannerComponent.ScannerPort)))
                    continue;

                ConnectScanner(ent, source);
                break;
            }
        }

        if (ent.Comp.ConnectedConsole is not { } console)
            return;
        // Arcane-End

        var ev = new ScannerInsertedEvent(ent, args.Entity);
        RaiseLocalEvent(console, ref ev);
    }

    private void OnSubjectRemoved(Entity<MedicalScannerComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (ent.Comp.ConnectedConsole is not {} console || args.Container != ent.Comp.BodyContainer)
            return;

        var ev = new ScannerEjectedEvent(ent, args.Entity);
        RaiseLocalEvent(console, ref ev);
    }

    private void OnScannerConnected(Entity<CloningConsoleComponent> ent, ref ScannerConnectedEvent args)
    {
        _cloningConsole.RecheckConnections(ent, ent.Comp.CloningPod, args.Scanner, ent);
    }

    private void OnScannerDisconnected(Entity<CloningConsoleComponent> ent, ref ScannerDisconnectedEvent args)
    {
        _cloningConsole.UpdateUserInterface(ent, ent);
    }
}
