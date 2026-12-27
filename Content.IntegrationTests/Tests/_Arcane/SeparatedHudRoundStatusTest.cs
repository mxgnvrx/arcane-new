using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Trauma.Client.UserActions;
using Content.Trauma.Client.UserActions.Tabs;
using Content.Trauma.Common.GameTicking;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class SeparatedHudRoundStatusTest : InteractionTest
{
    [Test]
    public async Task StatusFollowsRoundCleanupAndLayoutChanges()
    {
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var controller = ui.GetUIController<UserActionUIController>();
            var oldLayout = Client.CfgMan.GetCVar(CCVars.UILayout);
            var originalInfo = CEntMan.System<StatusControlSystem>().Info;
            try
            {
                Client.CfgMan.SetCVar(CCVars.UILayout, "Separated");
                var status = controller.GetTabs().OfType<StatusTabControl>().Single();
                var label = status.ServerInfo.Children.OfType<RichTextLabel>().Single();
                var now = CTiming.CurTime;
                var text = new LocId("game-ticker-no-map-selected");

                CEntMan.EventBus.RaiseEvent(EventSource.Network,
                    new TickerInGameInfoEvent(1, 20, "Previous test station", text, text, now - TimeSpan.FromMinutes(65)));
                Assert.That(label.Text, Does.Contain("Previous test station"));
                Assert.That(status.StationTime.Text,
                    Is.EqualTo(Loc.GetString("lobby-state-player-status-round-time", ("hours", 1), ("minutes", 5))));

                CEntMan.EventBus.RaiseEvent(EventSource.Network, new RoundRestartCleanupEvent());
                Assert.That(CEntMan.System<StatusControlSystem>().Info, Is.Null);
                Assert.That(label.Text, Is.Null.Or.Empty);
                Assert.That(status.StationTime.Text,
                    Is.EqualTo(Loc.GetString("lobby-state-player-status-round-not-started")));

                CEntMan.EventBus.RaiseEvent(EventSource.Network,
                    new TickerInGameInfoEvent(2, 20, "Current test station", text, text, now - TimeSpan.FromMinutes(5)));
                Assert.That(label.Text, Does.Contain("Current test station").And.Not.Contain("Previous test station"));
                Assert.That(status.StationTime.Text,
                    Is.EqualTo(Loc.GetString("lobby-state-player-status-round-time", ("hours", 0), ("minutes", 5))));

                Client.CfgMan.SetCVar(CCVars.UILayout, "Default");
                CEntMan.EventBus.RaiseEvent(EventSource.Network,
                    new TickerInGameInfoEvent(3, 20, "Later test station", text, text, now - TimeSpan.FromMinutes(125)));
                Client.CfgMan.SetCVar(CCVars.UILayout, "Separated");

                var reopened = controller.GetTabs().OfType<StatusTabControl>().Single();
                Assert.That(reopened.ServerInfo.Children.OfType<RichTextLabel>().Single().Text,
                    Does.Contain("Later test station").And.Not.Contain("Current test station"));
                Assert.That(reopened.StationTime.Text,
                    Is.EqualTo(Loc.GetString("lobby-state-player-status-round-time", ("hours", 2), ("minutes", 5))));
            }
            finally
            {
                if (originalInfo is { } info)
                    CEntMan.EventBus.RaiseEvent(EventSource.Network, info);
                else
                    CEntMan.EventBus.RaiseEvent(EventSource.Network, new RoundRestartCleanupEvent());

                Client.CfgMan.SetCVar(CCVars.UILayout, oldLayout);
            }
        });
    }
}
