#nullable enable
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task MajorUiSelectsAnExplicitDeviceAndDoesNotRetargetAnOldOrder()
    {
        MalfAiWindow window = null!;
        Button fire = null!, scan = null!;
        OptionButton devices = null!;
        var apc = new NetEntity(40);
        var original = new NetEntity(41);
        var replacement = new NetEntity(42);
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
            window.UseDevice += (target, source) =>
            {
                Assert.That(source, Is.EqualTo(apc), "The action includes the selected source APC.");
                Assert.That(target, Is.EqualTo(original));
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
                state.DeviceSources = [apc];
                state.Devices = [new(original, "Fabricator")];
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.True, "Scanning must not implicitly choose the first result.");
            });

            await PickSectorOption(devices, 1);
            await ClickButton(fire);
            await Client.WaitAssertion(() =>
            {
                Assert.That(fired, Is.EqualTo(1));
                state.Devices = [new(replacement, "Fabricator")];
                window.UpdateState(state);
                Assert.That(fire.Disabled, Is.True, "Same name / same list index is a different machine.");
                Assert.That(devices.SelectedId, Is.Zero);
                state.Sectors = [new(new NetEntity(43), "Medical")];
                window.UpdateState(state);
                Assert.That(devices.VisibleInTree, Is.False, "The old sector's scan cannot be reused.");
                Assert.That(fired, Is.EqualTo(1));
                state.Completed = true;
                window.UpdateState(state);
                Assert.That(window.FindControl<PanelContainer>("MajorPanel").Visible, Is.False);
            });
        }
        finally
        {
            await Client.WaitPost(() => { window.Close(); window.Dispose(); });
        }
    }
}
