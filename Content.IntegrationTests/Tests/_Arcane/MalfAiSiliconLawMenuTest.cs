#nullable enable
using System.Linq;
using Content.Client.Silicons.Laws.Ui;
using Content.Shared.Chat;
using Content.Shared.Radio;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.Laws.Components;
using Robust.Client.Console;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed partial class MalfAiTest
{
    [Test]
    public async Task OpenLawBuiDisplaysChannelAndVersionChangesWithoutLawEdits()
    {
        await StartStation();
        await Server.WaitAssertion(() =>
        {
            var action = new ToggleLawsScreenEvent();
            SEntMan.EventBus.RaiseLocalEvent(_brain, action);
            Assert.That(action.Handled, Is.True);
        });
        await RunUntilSynced();

        try
        {
            // Exercise the real networked BUI, not just the window's Update method.
            await Refresh(["Common"], 11);
            await Refresh(["Common", "Engineering"], 11);
            await Refresh(["Common", "Engineering"], 12);
            await Refresh(null, 12);
        }
        finally
        {
            await Server.WaitPost(() => SEntMan.System<SharedUserInterfaceSystem>().CloseUi(_brain, SiliconLawsUiKey.Key));
        }

        async Task Refresh(HashSet<ProtoId<RadioChannelPrototype>>? radios, int version)
        {
            await Server.WaitPost(() =>
                SEntMan.System<SharedUserInterfaceSystem>().SetUiState(_brain, SiliconLawsUiKey.Key,
                    new SiliconLawBuiState([new SiliconLaw { Order = 1, LawString = "law-crewsimov-1" }], radios, version)));
            await RunTicksSync(3);
            await RunUntilSynced();
            await Client.WaitAssertion(() =>
            {
                var menu = Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<SiliconLawMenu>().Single();
                Assert.That(menu.FindControl<OptionButton>("LawChatChannelOption").ItemCount, Is.EqualTo(2 + (radios?.Count ?? 0)));
                var loc = Client.ResolveDependency<ILocalizationManager>();
                Assert.That(menu.FindControl<Label>("Version").Text, Is.EqualTo(loc.GetString("laws-window-footer-right", ("version", version))));
            });
        }
    }

    [Test]
    public async Task OpenLawMenuKeepsAnnouncementDestinationAcrossChannelUpdates()
    {
        await StartStation();
        NetEntity brain = default;
        await Server.WaitPost(() => brain = SEntMan.GetNetEntity(_brain));
        var law = new SiliconLaw { Order = 1, LawString = "law-crewsimov-1" };
        var spoken = new List<string>();
        void RecordSpeech(IConsoleShell shell, string command, string raw, string[] args)
        {
            if (command is "say" or "whisper")
                spoken.Add($"{command} {args.Single()}");
        }

        SiliconLawMenu menu = null!;
        OptionButton channels = null!;
        Button selectAll = null!, announce = null!;
        EntityUid owner = default;
        var version = 0;
        string engineering = null!;
        await Client.WaitPost(() =>
        {
            owner = CEntMan.GetEntity(brain);
            var prototype = CProtoMan.Index<RadioChannelPrototype>("Engineering");
            engineering = $"say {SharedChatSystem.RadioChannelPrefix}{prototype.KeyCode} ";
            menu = new SiliconLawMenu();
            menu.OpenCentered();
            channels = menu.FindControl<OptionButton>("LawChatChannelOption");
            selectAll = menu.FindControl<Button>("LawSelectAllButton");
            announce = menu.FindControl<Button>("LawAnnounceButton");
            Client.ResolveDependency<IClientConsoleHost>().AnyCommandExecuted += RecordSpeech;
        });
        try
        {
            await Refresh(["Common"], 0);
            await ClickButton(selectAll);
            await Refresh(["Common", "Engineering"], 0);
            await Pick(3);
            await ClickButton(announce);
            await CheckSpeech(engineering);

            await ClickButton(announce);
            await Refresh(["Engineering", "Common"], 2);
            await CheckSpeech(engineering);

            await Refresh(["Common", "Engineering"], 3);
            await ClickButton(announce);
            await Refresh(["Common"], 0);
            await CheckSpeech(null);

            await Pick(2);
            await ClickButton(announce);
            await CheckSpeech($"say {SharedChatSystem.RadioCommonPrefix} ");
            await ClickButton(announce);
            await Refresh(null, 0);
            await CheckSpeech(null);

            await Pick(1);
            await ClickButton(announce);
            await Refresh(["Engineering"], 1);
            await CheckSpeech("whisper ");
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.ResolveDependency<IClientConsoleHost>().AnyCommandExecuted -= RecordSpeech;
                menu.Close();
                menu.Dispose();
            });
        }

        async Task Refresh(HashSet<ProtoId<RadioChannelPrototype>>? radios, int selected)
        {
            await Client.WaitAssertion(() =>
            {
                menu.Update(owner, new SiliconLawBuiState([law.ShallowClone()], radios, ++version));
                Assert.That(channels.ItemCount, Is.EqualTo(2 + (radios?.Count ?? 0)));
                Assert.That(channels.SelectedId, Is.EqualTo(selected));
            });
        }

        async Task Pick(int index)
        {
            Button item = null!;
            await Client.WaitAssertion(() =>
                item = ControlDescendants(channels.OptionsScroll).OfType<Button>().ElementAt(index));
            await ClickButton(channels);
            await ClickButton(item);
            await Client.WaitAssertion(() => Assert.That(channels.SelectedId, Is.EqualTo(index)));
        }

        async Task CheckSpeech(string? prefix)
        {
            await RunSeconds(4);
            await Client.WaitAssertion(() =>
            {
                if (prefix == null)
                    Assert.That(spoken, Is.Empty);
                else
                {
                    Assert.That(spoken, Has.Count.EqualTo(1));
                    Assert.That(spoken.Single(), Does.StartWith(prefix));
                }
                spoken.Clear();
            });
        }
    }

    [Test]
    public async Task OpenLawMenuDropsRemovedAndReplacedAnnouncements()
    {
        await StartStation();
        NetEntity brain = default;
        await Server.WaitPost(() => brain = SEntMan.GetNetEntity(_brain));
        var removed = new SiliconLaw { Order = 0, LawIdentifierOverride = "Ω", LawString = "law-crewsimov-1" };
        var replaced = new SiliconLaw { Order = 1, LawString = "law-crewsimov-2" };
        var ordinary = new SiliconLaw { Order = 2, LawString = "law-crewsimov-3" };
        var replacement = new SiliconLaw { Order = 1, LawString = "law-corporate-1" };
        var spoken = new List<string>();
        void RecordSpeech(IConsoleShell shell, string command, string raw, string[] args)
        {
            if (command == "say")
                spoken.AddRange(args);
        }

        SiliconLawMenu menu = null!;
        EntityUid owner = default;
        Button selectAll = null!, selectNone = null!, announce = null!;
        await Client.WaitPost(() =>
        {
            owner = CEntMan.GetEntity(brain);
            menu = new SiliconLawMenu();
            menu.OpenCentered();
            menu.Update(owner, new SiliconLawBuiState([removed, replaced, ordinary], null, 1));
            selectAll = menu.FindControl<Button>("LawSelectAllButton");
            selectNone = menu.FindControl<Button>("LawSelectNoneButton");
            announce = menu.FindControl<Button>("LawAnnounceButton");
            Client.ResolveDependency<IClientConsoleHost>().AnyCommandExecuted += RecordSpeech;
        });
        try
        {
            await ClickButton(selectAll);
            await ClickButton(announce);
            await Client.WaitAssertion(() =>
            {
                menu.Update(owner, new SiliconLawBuiState([replacement, ordinary.ShallowClone()], null, 2));
                var rows = ControlDescendants(menu).OfType<LawDisplay>().ToArray();
                Assert.That(rows.Select(row => row.Law), Is.EqualTo(new[] { replacement, ordinary }));
                Assert.That(rows[0].HasStyleClass("positive"), Is.False);
                Assert.That(rows[1].HasStyleClass("positive"), Is.True);
            });

            // Three queued laws take at most six seconds plus the button cooldown.
            await RunSeconds(8);
            await Client.WaitAssertion(() =>
            {
                var loc = Client.ResolveDependency<ILocalizationManager>();
                Assert.That(spoken, Has.Count.EqualTo(1));
                Assert.That(spoken.Single(), Does.EndWith(loc.GetString(ordinary.LawString)));
            });
            await ClickButton(selectNone);
            await ClickButton(announce);
            await RunSeconds(5);
            await Client.WaitAssertion(() => Assert.That(spoken, Has.Count.EqualTo(1)));
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.ResolveDependency<IClientConsoleHost>().AnyCommandExecuted -= RecordSpeech;
                menu.Close();
                menu.Dispose();
            });
        }
    }

    [Test]
    public async Task OpenLawMenuUnlocksControlsAfterChannelLossAndDropsQueueOnClose()
    {
        await StartStation();
        NetEntity brain = default;
        await Server.WaitPost(() => brain = SEntMan.GetNetEntity(_brain));
        var lawOne = new SiliconLaw { Order = 1, LawString = "law-crewsimov-1" };
        var lawTwo = new SiliconLaw { Order = 2, LawString = "law-crewsimov-2" };
        var spoken = new List<string>();
        void RecordSpeech(IConsoleShell shell, string command, string raw, string[] args)
        {
            if (command is "say" or "whisper")
                spoken.Add($"{command} {args.Single()}");
        }

        SiliconLawMenu menu = null!;
        OptionButton channels = null!;
        Button selectAll = null!, announce = null!;
        EntityUid owner = default;
        await Client.WaitPost(() =>
        {
            owner = CEntMan.GetEntity(brain);
            menu = new SiliconLawMenu();
            menu.OpenCentered();
            channels = menu.FindControl<OptionButton>("LawChatChannelOption");
            selectAll = menu.FindControl<Button>("LawSelectAllButton");
            announce = menu.FindControl<Button>("LawAnnounceButton");
            menu.Update(owner, new SiliconLawBuiState([lawOne.ShallowClone(), lawTwo.ShallowClone()], ["Common", "Engineering"], 1));
            Client.ResolveDependency<IClientConsoleHost>().AnyCommandExecuted += RecordSpeech;
        });

        try
        {
            await ClickButton(selectAll);
            Button engineeringItem = null!;
            await Client.WaitAssertion(() =>
                engineeringItem = ControlDescendants(channels.OptionsScroll).OfType<Button>().ElementAt(3));
            await ClickButton(channels);
            await ClickButton(engineeringItem);
            await ClickButton(announce);

            // Losing the selected radio channel must clear queued laws and unlock controls immediately without waiting out cooldown.
            await Client.WaitAssertion(() =>
            {
                Assert.That(announce.Disabled, Is.True);
                Assert.That(channels.Disabled, Is.True);
                menu.Update(owner, new SiliconLawBuiState([lawOne.ShallowClone(), lawTwo.ShallowClone()], ["Common"], 2));
                Assert.That(channels.SelectedId, Is.Zero);
                Assert.That(channels.Disabled, Is.False);
                Assert.That(announce.Disabled, Is.False);
            });

            // Immediately pick Common and announce, then close the window before remaining queued laws fire.
            Button commonItem = null!;
            await Client.WaitAssertion(() =>
                commonItem = ControlDescendants(channels.OptionsScroll).OfType<Button>().ElementAt(2));
            await ClickButton(channels);
            await ClickButton(commonItem);
            await ClickButton(announce);
            // The first law is immediate. The second cannot be sent for at least one second.
            await RunSeconds(0.5f);
            await Client.WaitAssertion(() =>
            {
                Assert.That(spoken, Has.Count.EqualTo(1));
                Assert.That(spoken.Single(), Does.StartWith($"say {SharedChatSystem.RadioCommonPrefix} "));
                menu.Close();
            });
            await RunSeconds(4);

            await Client.WaitAssertion(() =>
            {
                Assert.That(spoken, Has.Count.EqualTo(1),
                    "Closing the law menu must cancel pending queued announcements.");
                menu.OpenCentered();
            });
            await RunSeconds(4);
            await Client.WaitAssertion(() =>
                Assert.That(spoken, Has.Count.EqualTo(1),
                    "Reopening the law menu must not replay cancelled queued announcements."));
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.ResolveDependency<IClientConsoleHost>().AnyCommandExecuted -= RecordSpeech;
                menu.Close();
                menu.Dispose();
            });
        }
    }
}
