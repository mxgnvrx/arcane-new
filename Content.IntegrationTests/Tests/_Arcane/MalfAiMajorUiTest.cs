#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task MajorUiRestoresBorgActionsAfterConflictsClear()
    {
        MalfAiWindow window = null!;
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 80, Capacity = 120, Links = 3, LiveLinks = 3, Required = 1,
            Sectors = [new(new NetEntity(40), "Engineering")],
            Operations = [new(MalfAiModule.BorgHack, 20, 2, 45, 75, 0)],
        };
        OptionButton operations = null!;
        await Client.WaitPost(() =>
        {
            window = new MalfAiWindow();
            window.OpenCentered();
            window.UpdateState(state);
            operations = window.FindControl<OptionButton>("MajorOperation");
        });
        try
        {
            Button borgOption = null!;
            await Client.WaitAssertion(() =>
            {
                SelectShopTab(window, ShopTab.Actions);
                Assert.That(operations.GetItemId(4), Is.EqualTo((int) MalfAiModule.BorgHack));
                borgOption = ControlDescendants(operations.OptionsScroll).OfType<Button>().ElementAt(4);
            });
            await ClickButton(operations);
            await ClickButton(borgOption);
            await Client.WaitAssertion(() =>
            {
                Assert.That(operations.SelectedId, Is.EqualTo((int) MalfAiModule.BorgHack));
                var loc = Client.ResolveDependency<ILocalizationManager>();
                var conflict = loc.GetString("malf-ai-major-borg-conflict");
                var fire = window.FindControl<Button>("MajorExecute");
                var invite = window.FindControl<Button>("BorgInvite");
                var status = window.FindControl<RichTextLabel>("MajorStatus");
                var borg = window.FindControl<RichTextLabel>("BorgStatus");
                Assert.That(operations.ToolTip, Is.EqualTo(loc.GetString("malf-ai-major-ui-borg")));
                Assert.That(fire.Disabled, Is.False);
                foreach (var linked in new[] { false, true })
                {
                    state.BorgPending = !linked;
                    state.BorgLinked = linked;
                    window.UpdateState(state);
                    Assert.That(fire.Disabled, Is.True);
                    Assert.That(status.VisibleInTree, Is.True);
                    Assert.That(status.Text, Is.EqualTo(conflict));
                }

                state.BorgLinked = false;
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.False);
                Assert.That(status.Visible, Is.False);
                Assert.That(invite.Disabled, Is.False);
                foreach (var stage in new[] { 1, 2 })
                {
                    state.BorgHackStage = stage;
                    window.UpdateState(state);
                    Assert.That(invite.Disabled, Is.True);
                    Assert.That(borg.Text, Is.EqualTo(conflict));
                    Assert.That(fire.Disabled, Is.True);
                }

                state.BorgHackStage = 0;
                window.UpdateState(state);
                Assert.That(invite.Disabled, Is.False);
                Assert.That(borg.Text, Is.EqualTo(loc.GetString("malf-ai-borg-status-idle")));
                Assert.That(fire.Disabled, Is.False);
            });
        }
        finally
        {
            await Client.WaitPost(() => { window.Close(); window.Dispose(); });
        }
    }

    [Test]
    public async Task MajorUiSelectsAnExplicitDeviceAndDoesNotRetargetAnOldOrder()
    {
        MalfAiWindow window = null!;
        Button fire = null!, scan = null!;
        OptionButton devices = null!;
        var apc = new NetEntity(40);
        var original = new NetEntity(41);
        var replacement = new NetEntity(42);
        const string name = "[Test] Промышленный автоматический сборщик Industrial Fabricator Assembly Line";
        var scanned = 0;
        var fired = 0;
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 20, Capacity = 120, Links = 1, LiveLinks = 1, Required = 1,
            Sectors = [new MalfAiSector(apc, "Engineering")],
            Operations = [new(MalfAiModule.DeviceIsolation, 12, 1, 45, 75, 0)],
        };

        await Client.WaitPost(() =>
        {
            window = new MalfAiWindow();
            window.ScanDevices += target => { Assert.That(target, Is.EqualTo(apc)); scanned++; };
            window.UseDevice += (target, source, previewId) =>
            {
                Assert.That(source, Is.EqualTo(apc), "The action includes the selected source APC.");
                Assert.That(target, Is.EqualTo(original));
                Assert.That(previewId, Is.EqualTo(state.DevicePreviewId));
                fired++;
            };
            window.OpenCentered();
            window.UpdateState(state);
            fire = window.FindControl<Button>("MajorExecute");
            scan = window.FindControl<Button>("MajorScan");
            devices = window.FindControl<OptionButton>("MajorDevice");
        });

        try
        {
            await Client.WaitAssertion(() =>
            {
                SelectShopTab(window, ShopTab.Actions);
                Assert.That(fire.Disabled, Is.True);
                Assert.That(scan.Disabled, Is.False);
            });
            await ClickButton(scan);
            await Client.WaitAssertion(() =>
            {
                Assert.That(scanned, Is.EqualTo(1));
                state.DeviceSector = apc;
                state.DevicePreviewId = Guid.NewGuid();
                state.DeviceSources = [apc];
                state.Devices = [new(original, name), new(replacement, name)];
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.True, "Scanning must not implicitly choose the first result.");
                var status = window.FindControl<RichTextLabel>("MajorStatus");
                var hint = window.FindControl<RichTextLabel>("MajorHint");
                CheckShopLayout(window, status);
                Assert.That(scan.GlobalRect.Bottom, Is.LessThanOrEqualTo(devices.GlobalPosition.Y));
                Assert.That(devices.GlobalRect.Bottom, Is.LessThanOrEqualTo(fire.GlobalPosition.Y));
                Assert.That(fire.GlobalRect.Bottom, Is.LessThanOrEqualTo(status.GlobalPosition.Y));
                Assert.That(status.GlobalRect.Bottom, Is.LessThanOrEqualTo(hint.GlobalPosition.Y));
            });

            await PickSectorOption(devices, 1);
            await Client.WaitAssertion(() =>
            {
                var details = window.FindControl<RichTextLabel>("MajorDeviceDetails");
                CheckShopLayout(window, details);
                Assert.That(fire.GlobalRect.Bottom, Is.LessThanOrEqualTo(details.GlobalPosition.Y));
                var operations = window.FindControl<OptionButton>("MajorOperation");
                foreach (var selection in new[] { operations, devices })
                {
                    var label = ControlDescendants(selection).OfType<Label>().First();
                    Assert.That(label.ClipText, Is.True);
                    Assert.That(selection.ToolTip, Is.EqualTo(label.Text));
                    var options = ControlDescendants(selection.OptionsScroll).OfType<Button>().ToList();
                    Assert.That(options, Is.Not.Empty);
                    foreach (var option in options)
                    {
                        Assert.That(option.ClipText, Is.True);
                        Assert.That(option.ToolTip, Is.EqualTo(option.Text));
                    }
                }
                var loc = Client.ResolveDependency<ILocalizationManager>();
                var items = ControlDescendants(devices.OptionsScroll).OfType<Button>().ToList();
                Assert.That(items, Has.Count.EqualTo(3));
                for (var i = 0; i < state.Devices.Count; i++)
                {
                    var id = state.Devices[i].Id.ToString();
                    var text = items[i + 1].Text!;
                    Assert.That(text, Is.EqualTo(loc.GetString("malf-ai-major-ui-device-id", ("name", name), ("id", id))));
                    Assert.That(text, Does.Contain(name));
                    Assert.That(text.IndexOf(id, StringComparison.Ordinal),
                        Is.InRange(0, text.IndexOf(name, StringComparison.Ordinal) - 1),
                        "A clipped option must distinguish identical machine names by ID.");
                }
                Assert.That(devices.ToolTip, Is.EqualTo(loc.GetString("malf-ai-major-ui-device-id",
                    ("name", name), ("id", original.ToString()))));
                Assert.That(details.GetFormattedMessage()?.ToString(), Is.EqualTo(devices.ToolTip));
                state.Cpu = 0;
                window.UpdateState(state);
                var status = window.FindControl<RichTextLabel>("MajorStatus");
                CheckShopLayout(window, status);
                Assert.That(status.GlobalRect.Bottom, Is.LessThanOrEqualTo(details.GlobalPosition.Y));
                state.Cpu = 20;
                window.UpdateState(state);
            });
            await ClickButton(fire);
            await Client.WaitAssertion(() =>
            {
                Assert.That(fired, Is.EqualTo(1));
                state.DevicePreviewId = Guid.NewGuid();
                state.Devices = [new(replacement, name)];
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.True, "Same name / same list index is a different machine.");
                Assert.That(devices.SelectedId, Is.Zero);
                Assert.That(devices.ToolTip, Is.Null);
                Assert.That(window.FindControl<RichTextLabel>("MajorDeviceDetails").Visible, Is.False);
                state.Sectors = [new(new NetEntity(43), "Medical")];
                window.UpdateState(state);
                Assert.That(devices.VisibleInTree, Is.False, "The old sector's scan cannot be reused.");
                Assert.That(fired, Is.EqualTo(1));
                state.Completed = true;
                window.UpdateState(state);
                Assert.That(window.FindControl<PanelContainer>("MajorPanel").Visible, Is.False);
                Assert.That(window.FindControl<OptionButton>("MajorOperation").ToolTip, Is.Null);
            });
        }
        finally
        {
            await Client.WaitPost(() => { window.Close(); window.Dispose(); });
        }
    }
}
