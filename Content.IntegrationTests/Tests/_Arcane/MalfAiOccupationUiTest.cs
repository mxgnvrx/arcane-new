#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Server.Power.NodeGroups;
using Content.Shared.Power.EntitySystems;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task OccupationFlagHidesOnlyV6AndRejectsAnUnverifiedTarget()
    {
        var unlinked = await StartDeception();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Config.GetCVar(ArcaneCVars.MalfAiOccupationEnabled), Is.False);
            var baseline = DeceptionState().Operations.ToArray();
            Assert.That(baseline.Select(x => x.Module), Is.EquivalentTo(new[]
            {
                MalfAiModule.DeviceIsolation, MalfAiModule.SectorIsolation, MalfAiModule.SectorSilence,
                MalfAiModule.Bastion, MalfAiModule.BorgHack,
            }));

            var balance = (_role.Cpu, _rule.CpuSpent);
            var window = _rule.Window!;
            window.HandleMessage(new MalfAiOccupationPreviewMessage(_netApc));
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, _netApc));
            Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo(balance));
            Assert.That(DeceptionState().OccupationStage, Is.Zero);

            Config.SetCVar(ArcaneCVars.MalfAiOccupationEnabled, true);
            Assert.That(DeceptionState().Operations.Select(x => x.Module), Does.Contain(MalfAiModule.Occupation));
            var target = SEntMan.GetNetEntity(unlinked);
            window.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            Assert.That(DeceptionState().OccupationPreviewApc, Is.Null, "Unlinked APC cannot be previewed.");
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, target));
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, _netApc));
            Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo(balance));
            Assert.That(DeceptionState().OccupationStage, Is.Zero);

            Config.SetCVar(ArcaneCVars.MalfAiOccupationEnabled, false);
            Assert.That(_rule.Window, Is.SameAs(window));
            Assert.That(DeceptionState().Operations, Is.EqualTo(baseline), "Only the experimental operation is disabled.");
        });
    }

    [TestCase(false, false, TestName = nameof(OccupationRejectsChangedMachinePlanBeforeSpendingCpu))]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task OccupationRejectsChangedMachinePlanBeforeSpendingCpu(bool rescan, bool replace)
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        NetEntity target = default;
        EntityUid additional = default;
        Guid shown = default;

        await Server.WaitAssertion(() =>
        {
            target = SEntMan.GetNetEntity(apc);
            _rule.Window!.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            var state = DeceptionState();
            Assert.That(state.OccupationTargetReady, Is.True);
            shown = state.OccupationPreviewId;
            Assert.That(shown, Is.Not.EqualTo(Guid.Empty));
            Assert.That(SEntMan.System<MalfAiRuleSystem>().TryMajorDomain(_rule, apc, out _, out var sources), Is.True);
            Assert.That(state.OccupationSources, Is.EqualTo(sources.Select(source => SEntMan.GetNetEntity(source)).ToArray()));
            Assert.That(state.OccupationDevices.Select(option => option.Id), Is.EqualTo(new[] { SEntMan.GetNetEntity(machine) }));

            // Replace the original to exercise a change of identity at the same machine count.
            additional = SEntMan.SpawnAttachedTo("Autolathe", SComp<TransformComponent>(machine).Coordinates);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(additional, false);
            if (replace)
                SEntMan.DeleteEntity(machine);
        });
        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            var balance = (_role.Cpu, _rule.CpuSpent, _rule.OccupationReady);
            var window = _rule.Window!;
            if (rescan)
                window.HandleMessage(new MalfAiOccupationPreviewMessage(target));

            // The second response has not reached the client yet.
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, target, occupationPreviewId: shown));
            Assert.That((_role.Cpu, _rule.CpuSpent, _rule.OccupationReady), Is.EqualTo(balance));
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(SEntMan.HasComponent<MalfAiOccupiedApcComponent>(apc), Is.False);
            if (!rescan)
            {
                Assert.That(DeceptionState().OccupationPreviewApc, Is.Null);
                window.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            }

            var current = DeceptionState();
            Assert.That(current.OccupationPreviewId, Is.Not.EqualTo(shown));
            var expected = replace ? new[] { additional } : new[] { machine, additional };
            Assert.That(current.OccupationDevices.Select(option => option.Id),
                Is.EquivalentTo(expected.Select(uid => SEntMan.GetNetEntity(uid))));
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, target,
                occupationPreviewId: current.OccupationPreviewId));
            Assert.That(_rule.Occupation, Is.Not.Null);
            Assert.That(_rule.Occupation!.Plan.Select(x => x.Uid), Is.EquivalentTo(expected));
            Assert.That(DeceptionState().OccupationPreviewId, Is.EqualTo(Guid.Empty));
            Assert.That((_role.Cpu, _rule.CpuSpent),
                Is.EqualTo((balance.Cpu - 50, balance.CpuSpent + 50)), "The newly confirmed plan spends CPU once.");
        });
    }

    [Test]
    public async Task ReopenedShopRejectsPreviousOccupationPreview()
    {
        var (apc, _, _) = await StartOccupationNetwork();
        await Server.WaitAssertion(() =>
        {
            var target = SEntMan.GetNetEntity(apc);
            var previous = _rule.Window!;
            previous.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            var shown = DeceptionState().OccupationPreviewId;
            Assert.That(shown, Is.Not.EqualTo(Guid.Empty));
            previous.Close();
            OpenShop();
            var window = _rule.Window!;
            Assert.That(window, Is.Not.SameAs(previous));
            Assert.That(DeceptionState().OccupationPreviewId, Is.EqualTo(Guid.Empty));
            window.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            var current = DeceptionState().OccupationPreviewId;
            Assert.That(current, Is.Not.EqualTo(Guid.Empty));
            var balance = (_role.Cpu, _rule.CpuSpent, _rule.OccupationReady);
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, target, occupationPreviewId: shown));
            Assert.That((_role.Cpu, _rule.CpuSpent, _rule.OccupationReady), Is.EqualTo(balance));
            Assert.That(_rule.Occupation, Is.Null);
            Assert.That(DeceptionState().OccupationPreviewId, Is.EqualTo(current));
        });
    }

    [Test]
    public async Task EmptyOccupationIdPreservesFailedTargetPreview()
    {
        var (apcs, _) = await StartExtractionNetwork();
        await Server.WaitAssertion(() =>
        {
            Config.SetCVar(ArcaneCVars.MalfAiOccupationEnabled, true);
            _role.Cpu = _rule.CpuCapacity;
            var target = SEntMan.GetNetEntity(apcs[0]);
            var window = _rule.Window!;
            window.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            var failed = DeceptionState();
            Assert.That(failed.OccupationCanStart, Is.True);
            Assert.That(failed.OccupationPreviewApc, Is.EqualTo(target));
            Assert.That(failed.OccupationPreviewId, Is.EqualTo(Guid.Empty));

            var balance = (_role.Cpu, _rule.CpuSpent, _rule.OccupationReady);
            window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, target));
            Assert.That((_role.Cpu, _rule.CpuSpent, _rule.OccupationReady), Is.EqualTo(balance));
            Assert.That(_rule.Occupation, Is.Null);
            var state = DeceptionState();
            Assert.That(state.OccupationPreviewApc, Is.EqualTo(target));
            Assert.That(state.OccupationTargetReady, Is.False);
        });
    }

    [Test]
    public async Task LvSplitInvalidatesBothMajorPreviewsBeforeExecution()
    {
        var (apcs, _, _, _, cut) = await StartLvOccupationNetwork();
        ApcNet? original = null;
        await Server.WaitAssertion(() =>
        {
            var target = SEntMan.GetNetEntity(apcs[0]);
            var window = _rule.Window!;
            window.HandleMessage(new MalfAiDeviceListMessage(target));
            window.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            Assert.That(window.PendingStateUpdate, Is.True);
        });
        // Let the server send both previews before the cut so a queued scan cannot mask a missing update.
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var window = _rule.Window!;
            Assert.That(window.PendingStateUpdate, Is.False);
            var state = DeceptionState();
            Assert.That(state.Devices, Is.Not.Empty);
            Assert.That(state.DevicePreviewId, Is.Not.EqualTo(Guid.Empty));
            Assert.That(state.OccupationTargetReady, Is.True);
            original = window.DeviceNetwork;
            Assert.That(original, Is.Not.Null);
            Assert.That(window.OccupationNetwork, Is.SameAs(original));
            Assert.That(_role.Cpu, Is.EqualTo(_rule.CpuCapacity));
            Assert.That(_rule.LastCooldown, Is.Zero);
            SEntMan.DeleteEntity(cut);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(original!.Removed, Is.True);
            Assert.That(SEntMan.System<MalfAiRuleSystem>().TryMajorDomain(_rule, apcs[0], out var current, out var sources), Is.True);
            Assert.That(current, Is.Not.SameAs(original));
            Assert.That(sources, Is.EquivalentTo(apcs));
            Assert.That(_rule.LastCooldown, Is.Zero);
            var window = _rule.Window!;
            Assert.That(window.PendingStateUpdate, Is.False);
            Assert.That(window.DeviceSector, Is.Null, "The EUI must clear the scan before a direct state read.");
            Assert.That(window.OccupationPreviewApc, Is.Null, "The EUI must clear the plan before a direct state read.");
            var state = DeceptionState();
            Assert.That(state.DeviceSector, Is.Null);
            Assert.That(state.DevicePreviewId, Is.EqualTo(Guid.Empty));
            Assert.That(state.Devices, Is.Empty);
            Assert.That(state.OccupationPreviewApc, Is.Null);
            Assert.That(state.OccupationPreviewId, Is.EqualTo(Guid.Empty));
            Assert.That(state.OccupationDevices, Is.Empty);
        });
    }

    [Test]
    public async Task OccupationUiAppearsOnlyWhenOfferedAndShowsCurrentPhase()
    {
        MalfAiWindow window = null!;
        Button fire = null!, scan = null!;
        OptionButton operations = null!;
        RichTextLabel status = null!;
        var apc = new NetEntity(40);
        var checkedApc = 0;
        var fired = 0;
        var occupation = new MalfAiOperation(MalfAiModule.Occupation, 50, 3, 180, 240, 0);
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 80, Capacity = 120, Links = 3, LiveLinks = 3, Required = 1,
            Sectors = [new MalfAiSector(apc, "Engineering")],
            Operations = [new(MalfAiModule.DeviceIsolation, 12, 1, 45, 75, 0)],
        };

        await Client.WaitPost(() =>
        {
            window = new MalfAiWindow();
            window.PreviewOccupation += target => { Assert.That(target, Is.EqualTo(apc)); checkedApc++; };
            window.StartOccupation += (target, previewId) =>
            {
                Assert.That(previewId, Is.EqualTo(state.OccupationPreviewId));
                Assert.That(target, Is.EqualTo(apc));
                fired++;
            };
            window.OpenCentered();
            window.UpdateState(state);
            fire = window.FindControl<Button>("MajorExecute");
            scan = window.FindControl<Button>("MajorScan");
            operations = window.FindControl<OptionButton>("MajorOperation");
            status = window.FindControl<RichTextLabel>("MajorStatus");
        });

        try
        {
            Button option = null!;
            await Client.WaitAssertion(() =>
            {
                SelectShopTab(window, ShopTab.Actions);
                Assert.That(operations.ItemCount, Is.EqualTo(5), "Disabled flag leaves only V5 choices.");
                state.Operations.Add(occupation);
                state.OccupationWarmup = 12;
                state.OccupationCanStart = true;
                window.UpdateState(state);
                Assert.That(operations.ItemCount, Is.EqualTo(6));
                Assert.That(operations.GetItemId(5), Is.EqualTo((int) MalfAiModule.Occupation));
                option = ControlDescendants(operations.OptionsScroll).OfType<Button>().ElementAt(5);
            });
            await ClickButton(operations);
            await ClickButton(option);
            await Client.WaitAssertion(() =>
            {
                Assert.That(fire.Disabled, Is.True, "Require a verified target before sending.");
                Assert.That(scan.Disabled, Is.False);
            });
            await ClickButton(scan);
            await Client.WaitAssertion(() =>
            {
                Assert.That(checkedApc, Is.EqualTo(1));
                state.OccupationPreviewApc = apc;
                state.OccupationPreviewId = Guid.NewGuid();
                state.OccupationSources = [apc];
                const string name = "[Test] [bold]Industrial Fabricator[/bold] Промышленный автоматический сборщик";
                state.OccupationDevices = Enumerable.Range(41, 6)
                    .Select(id => new MalfAiDeviceOption(new NetEntity(id), name)).ToList();
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.False);
                var hint = window.FindControl<RichTextLabel>("MajorHint");
                Assert.That(hint.Nodes.All(node => node.IsPlainText), Is.True);
                var plan = hint.GetFormattedMessage()?.ToString();
                Assert.That(plan, Does.Contain(name).And.Not.Contain("\\"));
                var loc = Client.ResolveDependency<ILocalizationManager>();
                var warning = window.FindControl<RichTextLabel>("MajorWarning");
                CheckShopLayout(window, warning);
                Assert.That(warning.Text, Is.EqualTo(loc.GetString("malf-ai-major-ui-occupation-alert")));
                Assert.That(warning.GlobalRect.Bottom, Is.LessThanOrEqualTo(fire.GlobalPosition.Y));
                Assert.That(fire.GlobalRect.Bottom, Is.LessThanOrEqualTo(hint.GlobalPosition.Y));
                foreach (var device in state.OccupationDevices)
                    Assert.That(plan, Does.Contain(loc.GetString("malf-ai-major-ui-device-id",
                        ("name", name), ("id", device.Id.ToString()))));

                state.Cpu = 49;
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.True);
                CheckShopLayout(window, status);
                Assert.That(status.GlobalRect.Bottom, Is.LessThanOrEqualTo(hint.GlobalPosition.Y));
                Assert.That(status.Text, Is.EqualTo(loc.GetString("malf-ai-ui-reason-cpu",
                    ("missing", 1), ("cpu", 49), ("cost", 50))));
                var actions = window.FindControl<ScrollContainer>("ActionsTab");
                actions.VScroll += status.GlobalPosition.Y - actions.GlobalPosition.Y;
                CheckShopLayout(window, status);
                Assert.That(actions.VScroll, Is.Positive);
                Assert.That(status.GlobalPosition.Y, Is.GreaterThanOrEqualTo(actions.GlobalPosition.Y - 1));
                Assert.That(status.GlobalRect.Bottom, Is.LessThanOrEqualTo(actions.GlobalRect.Bottom + 1));

                state.Cpu = 80;
                window.UpdateState(state);
                CheckShopLayout(window, fire);
                actions.VScroll += warning.GlobalPosition.Y - actions.GlobalPosition.Y;
                CheckShopLayout(window, fire);
                Assert.That(warning.GlobalPosition.Y, Is.GreaterThanOrEqualTo(actions.GlobalPosition.Y - 1));
                Assert.That(fire.GlobalPosition.Y, Is.GreaterThanOrEqualTo(actions.GlobalPosition.Y - 1));
                Assert.That(fire.GlobalRect.Bottom, Is.LessThanOrEqualTo(actions.GlobalRect.Bottom + 1));
                Assert.That(fire.Disabled, Is.False);
                Assert.That(status.Visible, Is.False);
            });
            await ClickButton(fire);
            await Client.WaitAssertion(() =>
            {
                Assert.That(fired, Is.EqualTo(1));
                var loc = Client.ResolveDependency<ILocalizationManager>();
                state.OccupationCanStart = false;
                state.OccupationAnchor = apc;
                state.OccupationStage = 1;
                state.OccupationSeconds = 12;
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.True);
                Assert.That(status.Text, Is.EqualTo(loc.GetString("malf-ai-major-ui-occupation-preparing",
                    ("seconds", 12), ("sector", state.Sectors[0].DisplayName()))));

                state.Finalizing = true;
                state.OccupationStage = 2;
                state.OccupationSeconds = 180;
                state.OccupationCanStart = true;
                window.UpdateState(state);
                Assert.That(scan.Disabled, Is.True, "Active occupation or finale must disable occupation checks even if canStart stayed true.");
                Assert.That(status.Text, Is.EqualTo(loc.GetString("malf-ai-major-ui-occupation-active",
                    ("seconds", 180), ("sector", state.Sectors[0].DisplayName()))),
                    "A pre-existing occupation is still visible during the finale.");

                state.Operations.Remove(occupation);
                window.UpdateState(state);
                Assert.That(operations.ItemCount, Is.EqualTo(5));
                Assert.That(operations.SelectedId, Is.EqualTo((int) MalfAiModule.DeviceIsolation));
                Assert.That(window.FindControl<RichTextLabel>("MajorWarning").Visible, Is.False);
                Assert.That(operations.ToolTip, Is.EqualTo(loc.GetString("malf-ai-major-ui-device")));
                Assert.That(fire.Disabled, Is.True);

                // Completing the only objective does not take away the AI's remaining crisis defense.
                state.Finalizing = false;
                state.Completed = true;
                state.CrisisActive = true;
                state.SignalSources = 2;
                state.SignalSeconds = 23;
                state.Route = MalfAiRoute.Extraction;
                state.Operations = [new(MalfAiModule.Bastion, 24, 2, 45, 120, 0)];
                state.OccupationStage = 0;
                window.UpdateState(state);
                Assert.That(window.FindControl<PanelContainer>("MajorPanel").VisibleInTree, Is.True);
                Assert.That(operations.ItemCount, Is.EqualTo(1));
                Assert.That(operations.SelectedId, Is.EqualTo((int) MalfAiModule.Bastion));
                Assert.That(scan.VisibleInTree, Is.False, "A completed directive cannot start another occupation.");
                Assert.That(fire.Disabled, Is.False);
                Assert.That(window.FindControl<ProgressBar>("CpuProgress").Visible, Is.True);
                Assert.That(window.FindControl<Button>("StartTransmissionButton").Disabled, Is.True);
                SelectShopTab(window, ShopTab.Finale);
                Assert.That(window.FindControl<RichTextLabel>("RouteStatus").Text,
                    Is.EqualTo(loc.GetString("malf-ai-route-ui-crisis-active", ("count", 2), ("seconds", 23))));
                SelectShopTab(window, ShopTab.Actions);
                state.BastionRemaining = 17;
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.True);
                Assert.That(status.Text, Is.EqualTo(loc.GetString("malf-ai-major-ui-shield", ("seconds", 17))));

                state.CrisisActive = false;
                state.SignalSources = 0;
                window.UpdateState(state);
                Assert.That(window.FindControl<PanelContainer>("MajorPanel").Visible, Is.False);
                Assert.That(scan.Disabled, Is.True);
                Assert.That(fire.Disabled, Is.True);
                Assert.That(status.Visible, Is.False);
            });
        }
        finally
        {
            await Client.WaitPost(() => { window.Close(); window.Dispose(); });
        }
    }
}
