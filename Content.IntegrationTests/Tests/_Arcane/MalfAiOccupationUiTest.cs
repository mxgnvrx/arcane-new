#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Common.CCVar;
using Content.Arcane.Server.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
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

    [Test]
    public async Task OccupationRejectsChangedMachinePlanBeforeSpendingCpu()
    {
        var (apc, machine, _) = await StartOccupationNetwork();
        NetEntity target = default;
        EntityUid additional = default;

        await Server.WaitAssertion(() =>
        {
            target = SEntMan.GetNetEntity(apc);
            _rule.Window!.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            var state = DeceptionState();
            Assert.That(state.OccupationTargetReady, Is.True);
            Assert.That(SEntMan.System<MalfAiRuleSystem>().TryMajorDomain(_rule, apc, out _, out var sources), Is.True);
            Assert.That(state.OccupationSources, Is.EqualTo(sources.Select(source => SEntMan.GetNetEntity(source)).ToArray()));
            Assert.That(state.OccupationDevices.Select(option => option.Id), Is.EqualTo(new[] { SEntMan.GetNetEntity(machine) }));

            // Install another eligible, working device on the same captured circuit after the
            // confirmed preview. The UI must not silently expand the purchased operation to it.
            additional = SEntMan.SpawnAttachedTo("Autolathe", SComp<TransformComponent>(machine).Coordinates);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(additional, false);
        });
        await RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            var balance = (_role.Cpu, _rule.CpuSpent);
            _rule.Window!.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, target));
            Assert.That((_role.Cpu, _rule.CpuSpent), Is.EqualTo(balance));
            Assert.That(_rule.Occupation, Is.Null, "A stale, smaller plan must not authorize a larger operation.");
            Assert.That(DeceptionState().OccupationPreviewApc, Is.Null);

            _rule.Window.HandleMessage(new MalfAiOccupationPreviewMessage(target));
            Assert.That(DeceptionState().OccupationDevices.Select(option => option.Id),
                Is.EquivalentTo(new[] { SEntMan.GetNetEntity(machine), SEntMan.GetNetEntity(additional) }));
            _rule.Window.HandleMessage(new MalfAiAbilityMessage(MalfAiModule.Occupation, target));
            Assert.That(_rule.Occupation, Is.Not.Null);
            Assert.That((_role.Cpu, _rule.CpuSpent),
                Is.EqualTo((balance.Cpu - 50, balance.CpuSpent + 50)), "The newly confirmed plan spends CPU once.");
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
            window.UseAbility += (action, target) =>
            {
                Assert.That(action, Is.EqualTo(MalfAiModule.Occupation));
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
                state.OccupationTargetReady = true;
                state.OccupationSources = [apc];
                state.OccupationDevices = [new(new NetEntity(41), "Test Industrial Fabricator")];
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.False);
                Assert.That(window.FindControl<RichTextLabel>("MajorHint").Text,
                    Does.Contain("Test Industrial Fabricator"), "Exact planned machine is shown before charging CPU.");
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
                window.UpdateState(state);
                Assert.That(status.Text, Is.EqualTo(loc.GetString("malf-ai-major-ui-occupation-active",
                    ("seconds", 180), ("sector", state.Sectors[0].DisplayName()))),
                    "A pre-existing occupation is still visible during the finale.");

                state.Operations.Remove(occupation);
                window.UpdateState(state);
                Assert.That(operations.ItemCount, Is.EqualTo(5));
                Assert.That(operations.SelectedId, Is.EqualTo((int) MalfAiModule.DeviceIsolation));
                Assert.That(fire.Disabled, Is.True);
            });
        }
        finally
        {
            await Client.WaitPost(() => { window.Close(); window.Dispose(); });
        }
    }
}
