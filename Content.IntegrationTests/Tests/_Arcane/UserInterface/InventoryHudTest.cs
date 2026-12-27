#nullable enable
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Inventory;
using Content.Client.UserInterface.Systems.Inventory.Widgets;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.CCVar;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._Arcane.UserInterface;

public sealed class InventoryHudTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task ExtraInventoryFollowsTheActiveCachedScreen()
    {
        var oldLayout = string.Empty;
        InventoryGui? firstInventory = null;
        InventoryGui? inventory = null;

        await Client.WaitPost(() => oldLayout = Client.CfgMan.GetCVar(CCVars.UILayout));

        try
        {
            await Client.WaitPost(() => Client.CfgMan.SetCVar(CCVars.UILayout, "Separated"));
            foreach (var layout in new[] { "Default", "Separated", "Default" })
            {
                await Client.WaitAssertion(() =>
                {
                    Client.CfgMan.SetCVar(CCVars.UILayout, layout);
                    var ui = Client.ResolveDependency<IUserInterfaceManager>();
                    var controller = ui.GetUIController<InventoryUIController>();
                    Assert.That(ui.ActiveScreen, layout == "Default"
                        ? Is.TypeOf<DefaultGameScreen>()
                        : Is.TypeOf<SeparatedChatGameScreen>());
                    inventory = ui.GetActiveUIWidget<InventoryGui>();

                    if (layout == "Default")
                    {
                        if (firstInventory == null)
                            firstInventory = inventory;
                        else
                            Assert.That(inventory, Is.SameAs(firstInventory));
                    }

                    Assert.That(inventory.InventoryButton.Visible, Is.True);
                    Assert.That(inventory.ExtraHotbar.GetButton("underwear"), Is.Not.Null,
                        "Slots must be populated on the active screen before opening the panel.");

                    if (inventory.InventoryHotbar.Visible)
                        controller.ToggleInventoryBar();

                    controller.ToggleInventoryBar();
                    Assert.That(inventory.InventoryHotbar.Visible, Is.True);
                    Assert.That(inventory.ExtraButton.Visible, Is.True);
                    Assert.That(inventory.ExtraHotbar.Visible, Is.False);
                });

                var activeInventory = inventory!;
                await ClickControl(activeInventory.ExtraButton.ButtonRect);
                await Client.WaitAssertion(() =>
                {
                    Assert.That(activeInventory.ExtraHotbar.Visible, Is.True);
                    Assert.That(activeInventory.ExtraHotbar.GetButton("underwear"), Is.Not.Null);

                    Client.ResolveDependency<IUserInterfaceManager>()
                        .GetUIController<InventoryUIController>()
                        .ToggleInventoryBar();
                    Assert.That(activeInventory.ExtraHotbar.Visible, Is.False);
                    Assert.That(activeInventory.ExtraButton.Visible, Is.False);
                });
            }
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                var ui = Client.ResolveDependency<IUserInterfaceManager>();
                if (ui.GetActiveUIWidgetOrNull<InventoryGui>() is { InventoryHotbar.Visible: true })
                    ui.GetUIController<InventoryUIController>().ToggleInventoryBar();

                Client.CfgMan.SetCVar(CCVars.UILayout, oldLayout);
            });
        }
    }
}
