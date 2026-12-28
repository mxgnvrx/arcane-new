#nullable enable
using System.Linq;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Arcane.Shared.Silicons.MalfAi;
using Content.Client.Stylesheets;
using Content.Shared.Silicons.StationAi;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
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

    [Test]
    public async Task CpuCapNoticeShowsOnlyAtLimitAndFitsSmallWindow()
    {
        MalfAiWindow window = null!;
        string culture = string.Empty;
        ProgressBar progress = null!;
        RichTextLabel capNotice = null!;
        RichTextLabel balance = null!;
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 75,
            Capacity = 120,
            Links = 3,
            LiveLinks = 3,
            Required = 2,
            IncomeInterval = 15,
            IncomeLimit = 5,
            Sectors = [new(new NetEntity(50), "Engineering", Selected: true)],
        };

        await Client.WaitPost(() =>
        {
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            window = new MalfAiWindow();
            window.OpenCentered();
            window.UpdateState(state);
            progress = window.FindControl<ProgressBar>("CpuProgress");
            capNotice = window.FindControl<RichTextLabel>("CpuCapNotice");
            balance = window.FindControl<RichTextLabel>("Balance");
        });

        try
        {
            await Client.WaitAssertion(() =>
            {
                Assert.That(progress.VisibleInTree, Is.True);
                Assert.That(progress.MaxValue, Is.EqualTo(120f));
                Assert.That(progress.Value, Is.EqualTo(75f));
                Assert.That(capNotice.Visible, Is.False);
                CheckShopLayout(window, progress);

                var loc = Client.ResolveDependency<ILocalizationManager>();
                state.Cpu = 120;
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    window.UpdateState(state);
                    CheckShopLayout(window, capNotice);
                    Assert.That(progress.Value, Is.EqualTo(120f));
                    Assert.That(capNotice.Text, Is.EqualTo(loc.GetString("malf-ai-ui-cpu-cap-banner",
                        ("cpu", 120), ("capacity", 120))));
                    Assert.That(balance.Text, Does.Contain("120 / 120"));
                }

                state.Cpu = 100;
                window.UpdateState(state);
                Assert.That(capNotice.Visible, Is.False);
                Assert.That(progress.Value, Is.EqualTo(100f));

                state.Cpu = 120;
                state.Completed = true;
                window.UpdateState(state);
                Assert.That(capNotice.Visible, Is.False, "Completed directive must not raise a CPU cap warning.");
                Assert.That(progress.Visible, Is.False);
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task PreClickImpactAndSpendTooltipsStayClearAcrossOperations()
    {
        MalfAiWindow window = null!;
        string culture = string.Empty;
        OptionButton operations = null!;
        RichTextLabel impact = null!;
        Button fire = null!;
        Button lights = null!;
        Button decoy = null!;
        Button spoof = null!;
        Button monitor = null!;
        ScrollContainer actionsTab = null!;
        var apc = new NetEntity(61);
        const string beacon = "[bold]Main Engineering Power Distribution[/bold]";
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 80,
            Capacity = 120,
            Links = 3,
            LiveLinks = 3,
            Required = 2,
            LightsCost = 10,
            LightsDuration = 12,
            LightsCooldown = 28,
            DecoyCost = 15,
            DecoyDuration = 45,
            DecoyCooldown = 75,
            SpoofCost = 15,
            SpoofDuration = 45,
            SpoofCooldown = 75,
            MonitorCost = 15,
            IncomeInterval = 15,
            IncomeLimit = 5,
            OccupationWarmup = 12,
            OccupationCanStart = true,
            Sectors = [new(apc, beacon, Selected: true)],
            Operations =
            [
                new(MalfAiModule.DeviceIsolation, 12, 1, 45, 75, 0),
                new(MalfAiModule.SectorIsolation, 25, 2, 45, 75, 0),
                new(MalfAiModule.SectorSilence, 20, 1, 45, 75, 0),
                new(MalfAiModule.Bastion, 35, 2, 60, 120, 0),
                new(MalfAiModule.BorgHack, 20, 2, 45, 300, 0),
                new(MalfAiModule.Occupation, 50, 3, 180, 240, 0),
            ],
        };

        await Client.WaitPost(() =>
        {
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            window = new MalfAiWindow();
            window.OpenCentered();
            window.UpdateState(state);
            operations = window.FindControl<OptionButton>("MajorOperation");
            impact = window.FindControl<RichTextLabel>("MajorImpact");
            fire = window.FindControl<Button>("MajorExecute");
            lights = window.FindControl<Button>("Lights");
            decoy = window.FindControl<Button>("Decoy");
            spoof = window.FindControl<Button>("Spoof");
            monitor = window.FindControl<Button>("Monitor");
            actionsTab = window.FindControl<ScrollContainer>("ActionsTab");
        });

        try
        {
            Button borgOption = null!;
            Button occupationOption = null!;
            Button bastionOption = null!;
            await Client.WaitAssertion(() =>
            {
                SelectShopTab(window, ShopTab.Actions);
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(lights.ToolTip, Does.Contain("80").And.Contain("70")
                        .And.Contain(language == "ru-RU" ? "Цель:" : "Target:"));
                    Assert.That(decoy.ToolTip, Does.Contain("80").And.Contain("65")
                        .And.Contain(language == "ru-RU" ? "Источник:" : "Source:")
                        .And.Not.Contain(language == "ru-RU" ? "Цель:" : "Target:"));
                    Assert.That(spoof.ToolTip, Does.Contain("80").And.Contain("65")
                        .And.Contain(language == "ru-RU" ? "Источник:" : "Source:")
                        .And.Not.Contain(language == "ru-RU" ? "Цель:" : "Target:"));
                    Assert.That(monitor.ToolTip, Does.Contain("80").And.Contain("65"));
                }
                Client.CfgMan.SetCVar(CVars.LocCultureName, "en-US");
                // Changing culture rebuilds the operation buttons.
                var items = ControlDescendants(operations.OptionsScroll).OfType<Button>().ToList();
                bastionOption = items[3];
                borgOption = items[4];
                occupationOption = items[5];
            });

            await ClickButton(operations);
            await ClickButton(borgOption);
            await Client.WaitAssertion(() =>
            {
                CheckShopLayout(window, impact);
                Assert.That(impact.VisibleInTree, Is.True);
                Assert.That(impact.Nodes.All(node => node.IsPlainText), Is.True);
                var displayedImpact = impact.GetFormattedMessage()?.ToString();
                Assert.That(displayedImpact, Does.Contain("[bold]Main Engineering").And.Not.Contain("\\["));
                Assert.That(displayedImpact, Does.Contain("20").And.Contain("60").And.Contain("300"));
                Assert.That(fire.StyleClasses.Contains(StyleClass.Negative), Is.True);
                Assert.That(fire.ToolTip, Is.EqualTo(displayedImpact));
            });

            await ClickButton(operations);
            await ClickButton(bastionOption);
            await Client.WaitAssertion(() =>
            {
                Assert.That(fire.StyleClasses.Contains(StyleClass.Negative), Is.False);
                Assert.That(impact.Text, Does.Contain("35").And.Contain("45"));
            });

            await ClickButton(operations);
            await ClickButton(occupationOption);
            await Client.WaitAssertion(() =>
            {
                state.OccupationPreviewApc = apc;
                state.OccupationPreviewId = Guid.NewGuid();
                state.OccupationSources = [apc];
                state.OccupationDevices = [new(new NetEntity(62), "Autolathe"), new(new NetEntity(63), "Protolathe")];
                window.UpdateState(state);
                var loc = Client.ResolveDependency<ILocalizationManager>();
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    CheckShopLayout(window, impact);
                    Assert.That(fire.StyleClasses.Contains(StyleClass.Negative), Is.True);
                    Assert.That(impact.Text, Does.Contain("50").And.Contain("30"));
                    Assert.That(impact.Text, Does.Contain(loc.GetString("malf-ai-major-ui-impact-occupation-ready",
                        ("devices", 2), ("sources", 1))));
                }

                // Periodic countdown ticks must not reset scroll position.
                actionsTab.VScroll = 140;
                var savedScroll = actionsTab.VScroll;
                Assert.That(savedScroll, Is.Positive);
                state.LightsRemaining = 12;
                window.UpdateState(state);
                Assert.That(actionsTab.VScroll, Is.EqualTo(savedScroll));
                Assert.That(lights.ToolTip, Is.EqualTo(loc.GetString("malf-ai-ui-cooldown-cost",
                    ("cost", state.LightsCost))));
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task SectorFiltersSearchNextPriorityAndLostAlertPreserveSelectionById()
    {
        MalfAiWindow window = null!;
        string culture = string.Empty;
        BoxContainer tools = null!;
        Button filterAll = null!, filterKey = null!, filterAlert = null!, nextPriority = null!;
        Button navCore = null!, navMap = null!, clearAlert = null!;
        LineEdit search = null!;
        OptionButton sectors = null!;
        RichTextLabel flags = null!, alert = null!;
        BoxContainer alertRow = null!;
        Button lights = null!;
        var coreClicks = 0;
        var mapClicks = 0;
        var calm = new MalfAiSector(new NetEntity(70), "Cargo Bay");
        var key = new MalfAiSector(new NetEntity(71), "Engineering Sublevel", Selected: true);
        var unkeyedFragment = new MalfAiSector(new NetEntity(72), "Medical Research Wing", Fragment: true);
        var anchor = new MalfAiSector(new NetEntity(73), "Command Bridge Deck", Selected: true);
        var noBeacon = new MalfAiSector(new NetEntity(74), string.Empty);

        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 60,
            Capacity = 120,
            Links = 1,
            LiveLinks = 1,
            Required = 2,
            FinaleCount = 0,
            FinaleLimit = 4,
            LightsCost = 10,
            Monitor = true,
            IncomeInterval = 15,
            IncomeLimit = 5,
            Sectors = [calm],
        };

        await Client.WaitPost(() =>
        {
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            window = new MalfAiWindow();
            window.JumpToCore += () => coreClicks++;
            window.OpenCrewMap += () => mapClicks++;
            window.OpenCentered();
            window.UpdateState(state);
            tools = window.FindControl<BoxContainer>("SectorTools");
            filterAll = window.FindControl<Button>("SectorFilterAll");
            filterKey = window.FindControl<Button>("SectorFilterKey");
            filterAlert = window.FindControl<Button>("SectorFilterAlert");
            nextPriority = window.FindControl<Button>("SectorNextAlert");
            search = window.FindControl<LineEdit>("SectorSearch");
            sectors = window.FindControl<OptionButton>("SectorSelection");
            flags = window.FindControl<RichTextLabel>("SectorFlags");
            alertRow = window.FindControl<BoxContainer>("SectorAlertRow");
            alert = window.FindControl<RichTextLabel>("SectorAlert");
            clearAlert = window.FindControl<Button>("ClearSectorAlert");
            navCore = window.FindControl<Button>("NavJumpCore");
            navMap = window.FindControl<Button>("NavCrewMap");
            lights = window.FindControl<Button>("Lights");
        });

        try
        {
            await Client.WaitAssertion(() =>
            {
                Assert.That(tools.Visible, Is.False, "Single sector needs no filter bar.");
                Assert.That(alertRow.Visible, Is.False, "Initial load must not raise a lost-sector false alarm.");
                Assert.That(navCore.Visible, Is.False);
                Assert.That(navMap.Visible, Is.False);

                window.SetNavigationAvailability(true, true, true, false);
                Assert.That(navCore.VisibleInTree, Is.True);
                Assert.That(navCore.Disabled, Is.False);
                Assert.That(navMap.VisibleInTree, Is.True);
                Assert.That(navMap.Disabled, Is.True);
                window.SetNavigationAvailability(true, true, true, true);
            });

            await ClickButton(navCore);
            await ClickButton(navMap);
            await Client.WaitAssertion(() =>
            {
                Assert.That(coreClicks, Is.EqualTo(1));
                Assert.That(mapClicks, Is.EqualTo(1));

                state.Links = 5;
                state.LiveLinks = 5;
                state.FinaleCount = 2;
                state.Finalizing = true;
                state.OccupationStage = 2;
                state.OccupationSeconds = 90;
                state.OccupationAnchor = anchor.Apc;
                state.Sectors = [calm, key, unkeyedFragment, anchor, noBeacon];
                window.UpdateState(state);

                Assert.That(tools.VisibleInTree, Is.True);
                Assert.That(alertRow.Visible, Is.False, "Adding sectors must not trigger lost-sector alert.");
                Assert.That(filterKey.Text, Does.Contain("2"));
                Assert.That(filterAlert.Text, Does.Contain("4"));
                Assert.That(filterAlert.StyleClasses.Contains(StyleClass.Negative), Is.True);
                CheckShopLayout(window, tools);
            });

            // Next priority jumps straight to occupation anchor (rank 0), then finale key (rank 1), then unkeyed fragment (rank 2).
            await ClickButton(nextPriority);
            await Client.WaitAssertion(() =>
            {
                Assert.That(sectors.SelectedId, Is.EqualTo(3));
                Assert.That(flags.VisibleInTree, Is.True);
                Assert.That(flags.Text, Does.Contain("90"));
            });

            await ClickButton(nextPriority);
            await Client.WaitAssertion(() => Assert.That(sectors.SelectedId, Is.EqualTo(1)));

            await ClickButton(nextPriority);
            await Client.WaitAssertion(() => Assert.That(sectors.SelectedId, Is.EqualTo(2)));

            // Filtering to Key preserves selection when the selected APC matches, or switches cleanly, and keeps exact IDs on reorder.
            await ClickButton(filterKey);
            await Client.WaitAssertion(() =>
            {
                Assert.That(sectors.ItemCount, Is.EqualTo(2));
                Assert.That(sectors.SelectedId, Is.EqualTo(1));

                // Reorder sectors on server: selected APC #71 moves from index 1 to index 0, must remain selected by ID.
                state.Sectors = [key, calm, unkeyedFragment, anchor, noBeacon];
                window.UpdateState(state);
                Assert.That(sectors.SelectedId, Is.EqualTo(0));
            });

            // Search with zero matches disables actions without losing remembered selection by ID once cleared.
            await Client.WaitAssertion(() =>
            {
                var loc = Client.ResolveDependency<ILocalizationManager>();
                search.SetText("zzz-missing", invokeEvent: true);
                Assert.That(sectors.Disabled, Is.True);
                Assert.That(lights.Disabled, Is.True);
                Assert.That(lights.ToolTip, Is.EqualTo(loc.GetString("malf-ai-ui-filter-no-match")));

                search.SetText(string.Empty, invokeEvent: true);
                Assert.That(sectors.Disabled, Is.False);
                Assert.That(sectors.SelectedId, Is.EqualTo(0), "Clearing empty search must restore the previously selected APC by ID.");

                // Typing # -> #7 -> #73 character-by-character matches direct #73 paste under Key filter.
                search.SetText("#", invokeEvent: true);
                search.SetText("#7", invokeEvent: true);
                Assert.That(sectors.Disabled, Is.True);
                Assert.That(lights.Disabled, Is.True);

                search.SetText("#73", invokeEvent: true);
                Assert.That(sectors.ItemCount, Is.EqualTo(1));
                Assert.That(sectors.SelectedId, Is.EqualTo(3));
                Assert.That(lights.Disabled, Is.False);
                search.SetText(string.Empty, invokeEvent: true);
            });

            // Losing a linked APC surfaces the lost-link alert without false alarms on culture switch, and dismisses or clears on recapture.
            await Client.WaitAssertion(() =>
            {
                state.Sectors = [calm, unkeyedFragment, anchor, noBeacon];
                window.UpdateState(state);
                Assert.That(alertRow.VisibleInTree, Is.True);
                Assert.That(alert.Text, Does.Contain("71"));
                Assert.That(clearAlert.VisibleInTree, Is.True);

                foreach (var language in new[] { "ru-RU", "en-US" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    CheckShopLayout(window, tools);
                    CheckShopLayout(window, alertRow);
                    Assert.That(filterAlert.Text, Does.Contain(language == "ru-RU" ? "Вним." : "Attention"));
                    Assert.That(alert.Text, Does.Contain("71"));
                }

                // Recapturing APC #71 clears the lost alert automatically.
                state.Sectors = [key, calm, unkeyedFragment, anchor, noBeacon];
                window.UpdateState(state);
                Assert.That(alertRow.Visible, Is.False);

                // Losing APC #74 and dismissing via button hides alert; PatchDetected stays visible without dismiss button.
                state.Sectors = [key, calm, unkeyedFragment, anchor];
                window.UpdateState(state);
                Assert.That(alertRow.VisibleInTree, Is.True);
            });

            await ClickButton(clearAlert);
            await Client.WaitAssertion(() =>
            {
                Assert.That(alertRow.Visible, Is.False);
                state.PatchDetected = true;
                window.UpdateState(state);
                Assert.That(alertRow.VisibleInTree, Is.True);
                Assert.That(clearAlert.Visible, Is.False);
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task EuiCpuCapTrackerDoesNotSpamAndNavigationTriggersBuiltInActions()
    {
        await StartNetwork();
        var capacity = 0;
        await Server.WaitAssertion(() =>
        {
            Specialize(MalfAiSpecialization.Control);
            capacity = _rule.CpuCapacity;
            _role.Cpu = capacity;
            OpenShop();
        });
        await RunTicksSync(5);

        MalfAiWindow GetWindow() =>
            Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();

        Button navCore = null!;
        await Client.WaitAssertion(() =>
        {
            var tracker = CEntMan.System<MalfAiSelectionSystem>();
            var state = new MalfAiState
            {
                Specialization = MalfAiSpecialization.Control,
                Cpu = capacity,
                Capacity = capacity,
            };
            // Opening already at cap must not spam.
            Assert.That(tracker.TrackCpuCap(state), Is.False);
            // Spending CPU arms the edge detector.
            state.Cpu = capacity - 10;
            Assert.That(tracker.TrackCpuCap(state), Is.False);
            // Reaching cap triggers once and latches against repeated ticks.
            state.Cpu = capacity;
            Assert.That(tracker.TrackCpuCap(state), Is.True);
            Assert.That(tracker.TrackCpuCap(state), Is.False);
            // Spending again re-arms.
            state.Cpu = capacity - 5;
            Assert.That(tracker.TrackCpuCap(state), Is.False);
            state.Cpu = capacity;
            Assert.That(tracker.TrackCpuCap(state), Is.True);
            Assert.That(tracker.TrackCpuCap(state), Is.False);

            var window = GetWindow();
            navCore = window.FindControl<Button>("NavJumpCore");
            var navMap = window.FindControl<Button>("NavCrewMap");
            Assert.That(navCore.VisibleInTree, Is.True);
            Assert.That(navCore.Disabled, Is.False);
            Assert.That(navMap.VisibleInTree, Is.True);
            Assert.That(navMap.Disabled, Is.False);
        });

        // Closing below cap and reopening at cap triggers once, and reopening again at unchanged cap does not spam.
        await Server.WaitAssertion(() =>
        {
            _role.Cpu = capacity - 10;
            _rule.Window!.MarkDirty();
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            _role.Cpu = capacity;
            OpenShop();
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var tracker = CEntMan.System<MalfAiSelectionSystem>();
            var capState = new MalfAiState
            {
                Specialization = MalfAiSpecialization.Control,
                Cpu = capacity,
                Capacity = capacity,
            };
            Assert.That(tracker.TrackCpuCap(capState), Is.False, "Latch must be set after reopening at cap.");
        });
        await Server.WaitAssertion(() =>
        {
            _rule.Window!.Close();
            OpenShop();
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var tracker = CEntMan.System<MalfAiSelectionSystem>();
            var capState = new MalfAiState
            {
                Specialization = MalfAiSpecialization.Control,
                Cpu = capacity,
                Capacity = capacity,
            };
            Assert.That(tracker.TrackCpuCap(capState), Is.False, "Reopening at unchanged cap must not spam.");
            navCore = GetWindow().FindControl<Button>("NavJumpCore");
        });

        EntityUid remote = default;
        await Server.WaitAssertion(() =>
        {
            remote = SComp<StationAiCoreComponent>(_core).RemoteEntity!.Value;
            SEntMan.System<SharedTransformSystem>().SetCoordinates(remote, _center.Offset(new Vector2(3, 0)));
            Assert.That(SComp<TransformComponent>(remote).Coordinates.Position.X,
                Is.GreaterThan(SComp<TransformComponent>(_core).Coordinates.Position.X + 2f));
        });

        await ClickButton(navCore);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var corePos = SComp<TransformComponent>(_core).Coordinates.Position;
            var remotePos = SComp<TransformComponent>(remote).Coordinates.Position;
            Assert.That(Vector2.Distance(corePos, remotePos), Is.LessThan(1.5f),
                "Clicking Core navigation must invoke the built-in JumpToCore action.");
        });
    }

    [Test]
    public async Task NumberSearchMatchesExactIdAndDispatchesSelectedApc()
    {
        MalfAiWindow window = null!;
        OptionButton sectors = null!;
        LineEdit search = null!;
        Button lights = null!;
        var apc73 = new NetEntity(73);
        var apc173 = new NetEntity(173);
        var used = new List<(MalfAiModule Module, NetEntity Apc)>();
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 60,
            Capacity = 120,
            Links = 2,
            LiveLinks = 2,
            Required = 1,
            LightsCost = 10,
            Sectors = [new(apc73, "Engineering"), new(apc173, "Science")],
        };

        await Client.WaitPost(() =>
        {
            window = new MalfAiWindow();
            window.UseAbility += (module, target) => used.Add((module, target));
            window.OpenCentered();
            window.UpdateState(state);
            sectors = window.FindControl<OptionButton>("SectorSelection");
            search = window.FindControl<LineEdit>("SectorSearch");
            lights = window.FindControl<Button>("Lights");
        });

        try
        {
            await PickSectorOption(sectors, 1);
            await Client.WaitAssertion(() =>
            {
                SelectShopTab(window, ShopTab.Actions);
                search.SetText("#73", invokeEvent: true);
                Assert.That(sectors.ItemCount, Is.EqualTo(1), "#73 must not match APC #173.");
                Assert.That(sectors.SelectedId, Is.EqualTo(0));
            });

            await ClickButton(lights);
            await Client.WaitAssertion(() =>
            {
                Assert.That(used, Is.EqualTo(new[] { (MalfAiModule.Lights, apc73) }));
                search.SetText(string.Empty, invokeEvent: true);
            });

            await PickSectorOption(sectors, 1);
            await Client.WaitAssertion(() =>
            {
                search.SetText("№73", invokeEvent: true);
                Assert.That(sectors.ItemCount, Is.EqualTo(1), "№73 must match exact APC ID only.");
                Assert.That(sectors.SelectedId, Is.EqualTo(0));
            });

            await ClickButton(lights);
            await Client.WaitAssertion(() =>
            {
                Assert.That(used, Has.Count.EqualTo(2));
                Assert.That(used[1], Is.EqualTo((MalfAiModule.Lights, apc73)));
                search.SetText("#173", invokeEvent: true);
                Assert.That(sectors.ItemCount, Is.EqualTo(1));
                Assert.That(sectors.SelectedId, Is.EqualTo(1));
            });

            await ClickButton(lights);
            await Client.WaitAssertion(() =>
            {
                Assert.That(used, Has.Count.EqualTo(3));
                Assert.That(used[2], Is.EqualTo((MalfAiModule.Lights, apc173)));

                // Typing #73 character-by-character from #173 through empty #7 must match direct #73 paste.
                var loc = Client.ResolveDependency<ILocalizationManager>();
                search.SetText("#", invokeEvent: true);
                Assert.That(sectors.SelectedId, Is.EqualTo(1));
                search.SetText("#7", invokeEvent: true);
                Assert.That(sectors.Disabled, Is.True);
                Assert.That(lights.Disabled, Is.True);
                Assert.That(lights.ToolTip, Is.EqualTo(loc.GetString("malf-ai-ui-filter-no-match")));

                // An unrelated server state tick while paused at #7 must not arm explicit reselection.
                state.Cpu = 59;
                state.Sectors = [new(apc73, "Engineering", Selected: true), new(apc173, "Science")];
                window.UpdateState(state);

                search.SetText("#73", invokeEvent: true);
                Assert.That(sectors.Disabled, Is.False);
                Assert.That(sectors.ItemCount, Is.EqualTo(1));
                Assert.That(sectors.SelectedId, Is.EqualTo(0));
                Assert.That(lights.Disabled, Is.False);
            });

            await ClickButton(lights);
            await Client.WaitAssertion(() =>
            {
                Assert.That(used, Has.Count.EqualTo(4));
                Assert.That(used[3], Is.EqualTo((MalfAiModule.Lights, apc73)));
                search.SetText(string.Empty, invokeEvent: true);
            });

            await PickSectorOption(sectors, 1);
            await Client.WaitAssertion(() =>
            {
                // Real server loss of #173 must still force explicit reselection even after typing # -> #7 -> #73.
                var loc = Client.ResolveDependency<ILocalizationManager>();
                state.Links = 2;
                state.LiveLinks = 2;
                state.Sectors = [new(apc73, "Engineering", Selected: true), new(new NetEntity(273), "Medical")];
                window.UpdateState(state);

                search.SetText("#", invokeEvent: true);
                search.SetText("#7", invokeEvent: true);
                Assert.That(sectors.Disabled, Is.True);
                search.SetText("#73", invokeEvent: true);
                Assert.That(sectors.Disabled, Is.False);
                Assert.That(sectors.ItemCount, Is.EqualTo(2));
                Assert.That(sectors.SelectedId, Is.EqualTo(-1));
                Assert.That(sectors.IsItemDisabled(0), Is.True);
                Assert.That(lights.Disabled, Is.True);
                Assert.That(lights.ToolTip, Is.EqualTo(loc.GetString("malf-ai-ui-select-sector-reason")));
            });
        }
        finally
        {
            await Client.WaitPost(() => { window.Close(); window.Dispose(); });
        }
    }

    [Test]
    public async Task LostOrFilteredOutTargetRequiresExplicitReselectionAndGatesMonitorAlert()
    {
        MalfAiWindow window = null!;
        string culture = string.Empty;
        OptionButton sectors = null!;
        Button filterAll = null!, filterKey = null!, clearAlert = null!;
        Button lights = null!, monitor = null!, siege = null!, toggleLink = null!;
        RichTextLabel unavailable = null!, alert = null!;
        BoxContainer alertRow = null!;
        var apc70 = new MalfAiSector(new NetEntity(70), "Cargo Bay", Selected: true);
        var apc71 = new MalfAiSector(new NetEntity(71), "Engineering", Selected: true);
        var used = new List<(MalfAiModule Module, NetEntity Apc)>();
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 60,
            Capacity = 120,
            Links = 2,
            LiveLinks = 2,
            Required = 1,
            FinaleCount = 2,
            FinaleLimit = 4,
            Finalizing = true,
            SiegeUnlocked = true,
            LightsCost = 10,
            MonitorCost = 15,
            Monitor = false,
            Sectors = [apc70, apc71],
        };

        await Client.WaitPost(() =>
        {
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            window = new MalfAiWindow();
            window.UseAbility += (module, target) => used.Add((module, target));
            window.OpenCentered();
            window.UpdateState(state);
            sectors = window.FindControl<OptionButton>("SectorSelection");
            filterAll = window.FindControl<Button>("SectorFilterAll");
            filterKey = window.FindControl<Button>("SectorFilterKey");
            clearAlert = window.FindControl<Button>("ClearSectorAlert");
            lights = window.FindControl<Button>("Lights");
            monitor = window.FindControl<Button>("Monitor");
            siege = window.FindControl<Button>("Siege");
            toggleLink = window.FindControl<Button>("ToggleLink");
            unavailable = window.FindControl<RichTextLabel>("ActionsUnavailable");
            alertRow = window.FindControl<BoxContainer>("SectorAlertRow");
            alert = window.FindControl<RichTextLabel>("SectorAlert");
        });

        try
        {
            await PickSectorOption(sectors, 1);
            await Client.WaitAssertion(() =>
            {
                // Server drops the currently selected APC while Monitor is NOT installed.
                state.Links = 1;
                state.LiveLinks = 1;
                state.FinaleCount = 1;
                state.Sectors = [apc70];
                window.UpdateState(state);

                var loc = Client.ResolveDependency<ILocalizationManager>();
                Assert.That(alertRow.Visible, Is.False, "Without Wire Monitor, lost-sector alert banner must not appear.");
                Assert.That(sectors.SelectedId, Is.EqualTo(-1), "Dropping selected APC must not silently retarget.");
                Assert.That(sectors.Disabled, Is.False, "Player must still be able to pick the sole remaining APC.");
                Assert.That(sectors.ItemCount, Is.EqualTo(2));
                Assert.That(sectors.IsItemDisabled(0), Is.True);
                Assert.That(lights.Disabled, Is.True);
                Assert.That(toggleLink.Disabled, Is.True);
                Assert.That(unavailable.Text, Is.EqualTo(loc.GetString("malf-ai-ui-select-sector-reason")));
                Assert.That(monitor.Disabled, Is.False, "Upgrades do not need a selected APC.");
                Assert.That(siege.Disabled, Is.False, "Network lockdown acts on key APCs and remains usable.");

                // Next server tick must NOT silently reselect index 0.
                state.Cpu = 61;
                window.UpdateState(state);
                Assert.That(sectors.SelectedId, Is.EqualTo(-1));
                Assert.That(lights.Disabled, Is.True);

                // Reopening the same window must NOT silently reselect index 0.
                window.Close();
                window.OpenCentered();
                Assert.That(sectors.SelectedId, Is.EqualTo(-1));
                Assert.That(lights.Disabled, Is.True);
                SelectShopTab(window, ShopTab.Finale);
            });

            await ClickButton(siege);
            await Client.WaitAssertion(() =>
            {
                Assert.That(used, Is.EqualTo(new[] { (MalfAiModule.Siege, apc70.Apc) }));
                SelectShopTab(window, ShopTab.Actions);
            });

            // Explicitly pick the only remaining APC from the dropdown (index 1 after disabled placeholder).
            await PickSectorOption(sectors, 1, expectedId: 0);
            await Client.WaitAssertion(() =>
            {
                Assert.That(sectors.SelectedId, Is.EqualTo(0));
                Assert.That(sectors.ItemCount, Is.EqualTo(1));
                Assert.That(lights.Disabled, Is.False);
            });

            await ClickButton(lights);
            await Client.WaitAssertion(() =>
            {
                Assert.That(used, Has.Count.EqualTo(2));
                Assert.That(used[1], Is.EqualTo((MalfAiModule.Lights, apc70.Apc)));

                // Restore 2 Key APCs, select #71 under Key filter, then server removes Key flag from #71.
                state.Finalizing = false;
                state.Sectors = [apc70, apc71];
                window.UpdateState(state);
            });

            await PickSectorOption(sectors, 1);
            await ClickButton(filterKey);
            await Client.WaitAssertion(() =>
            {
                Assert.That(sectors.SelectedId, Is.EqualTo(1));
                state.Sectors = [apc70, apc71 with { Selected = false }];
                window.UpdateState(state);
                Assert.That(sectors.SelectedId, Is.EqualTo(-1), "Filtering out selected APC on server update must not retarget.");
                Assert.That(lights.Disabled, Is.True);
            });

            await ClickButton(filterAll);
            await Client.WaitAssertion(() =>
            {
                Assert.That(sectors.SelectedId, Is.EqualTo(1), "Returning to All restores the still-linked selected APC.");
                Assert.That(lights.Disabled, Is.False);

                // With Wire Monitor installed, losing 4 APCs at once displays bounded 3+ overflow count.
                state.Monitor = true;
                var extra = Enumerable.Range(80, 5)
                    .Select(id => new MalfAiSector(new NetEntity(id), $"Sector {id}")).ToList();
                state.Sectors = extra;
                window.UpdateState(state);
                Assert.That(alertRow.Visible, Is.False, "Enabling Monitor must not report historical losses.");

                state.Sectors = [extra[0]];
                window.UpdateState(state);
                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    Assert.That(alertRow.VisibleInTree, Is.True);
                    Assert.That(alert.Text, Does.Contain("3+").And.Contain("84"));
                }
            });

            await ClickButton(clearAlert);
            await Client.WaitAssertion(() => Assert.That(alertRow.Visible, Is.False));
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task EmptyFilterHidesOccupationPreviewAndBlocksOnlyTargetedActions()
    {
        MalfAiWindow window = null!;
        OptionButton operations = null!;
        LineEdit search = null!;
        RichTextLabel impact = null!, status = null!, hint = null!;
        Button fire = null!, scan = null!, lights = null!, monitor = null!, startFinale = null!, navCore = null!;
        var apc1 = new NetEntity(90);
        var apc2 = new NetEntity(91);
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 80,
            Capacity = 120,
            Links = 3,
            LiveLinks = 3,
            Required = 2,
            FinaleCount = 2,
            FinaleLimit = 4,
            RequiredFragmentCount = 2,
            Fragments = 2,
            CanTransmit = true,
            LightsCost = 10,
            MonitorCost = 15,
            OccupationWarmup = 12,
            OccupationCanStart = true,
            OccupationPreviewApc = apc1,
            OccupationPreviewId = Guid.NewGuid(),
            OccupationSources = [apc1],
            OccupationDevices = [new(new NetEntity(95), "Autolathe")],
            Sectors = [new(apc1, "Engineering", Selected: true), new(apc2, "Medical", Selected: true)],
            Operations =
            [
                new(MalfAiModule.DeviceIsolation, 12, 1, 45, 75, 0),
                new(MalfAiModule.Occupation, 50, 3, 180, 240, 0),
            ],
        };

        await Client.WaitPost(() =>
        {
            window = new MalfAiWindow();
            window.SetNavigationAvailability(true, true, true, true);
            window.OpenCentered();
            window.UpdateState(state);
            operations = window.FindControl<OptionButton>("MajorOperation");
            search = window.FindControl<LineEdit>("SectorSearch");
            impact = window.FindControl<RichTextLabel>("MajorImpact");
            status = window.FindControl<RichTextLabel>("MajorStatus");
            hint = window.FindControl<RichTextLabel>("MajorHint");
            fire = window.FindControl<Button>("MajorExecute");
            scan = window.FindControl<Button>("MajorScan");
            lights = window.FindControl<Button>("Lights");
            monitor = window.FindControl<Button>("Monitor");
            startFinale = window.FindControl<Button>("StartTransmissionButton");
            navCore = window.FindControl<Button>("NavJumpCore");
        });

        try
        {
            Button occupationOption = null!;
            await Client.WaitAssertion(() =>
            {
                SelectShopTab(window, ShopTab.Actions);
                occupationOption = ControlDescendants(operations.OptionsScroll).OfType<Button>().ElementAt(5);
            });
            await ClickButton(operations);
            await ClickButton(occupationOption);
            await Client.WaitAssertion(() =>
            {
                var loc = Client.ResolveDependency<ILocalizationManager>();
                var readyText = loc.GetString("malf-ai-major-ui-impact-occupation-ready", ("devices", 1), ("sources", 1));
                Assert.That(fire.Disabled, Is.False);
                Assert.That(impact.Text, Does.Contain(readyText));
                Assert.That(hint.Text, Does.Contain("Autolathe"));

                // Empty filter search must hide confirmed occupation plan/devices and show no-match reason.
                search.SetText("zzz-none", invokeEvent: true);
                Assert.That(fire.Disabled, Is.True);
                Assert.That(scan.Disabled, Is.True);
                Assert.That(lights.Disabled, Is.True);
                Assert.That(status.Text, Is.EqualTo(loc.GetString("malf-ai-ui-filter-no-match")));
                Assert.That(impact.Text, Does.Not.Contain(readyText));
                Assert.That(hint.Text, Does.Not.Contain("Autolathe"));

                // Non-target operations must remain usable while search has no matches.
                Assert.That(monitor.Disabled, Is.False);
                Assert.That(startFinale.Disabled, Is.False);
                Assert.That(navCore.Disabled, Is.False);

                // Clearing search restores APC #90 and its confirmed plan.
                search.SetText(string.Empty, invokeEvent: true);
                Assert.That(fire.Disabled, Is.False);
                Assert.That(impact.Text, Does.Contain(readyText));
                Assert.That(hint.Text, Does.Contain("Autolathe"));
            });
        }
        finally
        {
            await Client.WaitPost(() => { window.Close(); window.Dispose(); });
        }
    }

    [Test]
    public async Task SimultaneousBannersLeaveUsableTabViewportAtMinimumSize()
    {
        MalfAiWindow window = null!;
        string culture = string.Empty;
        TabContainer tabs = null!;
        ScrollContainer actionsTab = null!;
        RichTextLabel capNotice = null!, details = null!, flags = null!, alert = null!;
        BoxContainer tools = null!, alertRow = null!;
        var longBeacon = string.Join(" ", Enumerable.Repeat("Технологическое хранилище Engineering", 10));
        var anchor = new MalfAiSector(new NetEntity(100), longBeacon, Selected: true, Masked: true);
        var dropped = Enumerable.Range(101, 4)
            .Select(id => new MalfAiSector(new NetEntity(id), longBeacon, Selected: true)).ToList();
        var second = new MalfAiSector(new NetEntity(105), "Bridge", Selected: true);
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 120,
            Capacity = 120,
            Links = 6,
            LiveLinks = 6,
            Required = 2,
            FinaleCount = 6,
            FinaleLimit = 6,
            Finalizing = true,
            HoldRemaining = 120,
            OccupationStage = 2,
            OccupationSeconds = 95,
            OccupationAnchor = anchor.Apc,
            Monitor = true,
            PatchDetected = true,
            IncomeInterval = 15,
            IncomeLimit = 5,
            Sectors = [anchor, second, ..dropped],
        };

        await Client.WaitPost(() =>
        {
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            window = new MalfAiWindow();
            window.SetNavigationAvailability(true, true, true, true);
            window.OpenCentered();
            window.UpdateState(state);
            tabs = window.FindControl<TabContainer>("SectionTabs");
            actionsTab = window.FindControl<ScrollContainer>("ActionsTab");
            capNotice = window.FindControl<RichTextLabel>("CpuCapNotice");
            details = window.FindControl<RichTextLabel>("SectorDetails");
            flags = window.FindControl<RichTextLabel>("SectorFlags");
            tools = window.FindControl<BoxContainer>("SectorTools");
            alertRow = window.FindControl<BoxContainer>("SectorAlertRow");
            alert = window.FindControl<RichTextLabel>("SectorAlert");
        });

        try
        {
            await Client.WaitAssertion(() =>
            {
                // Drop 4 APCs so CPU cap, long details, flags, 3+ lost links, and PatchDetected are all active together.
                state.Links = 2;
                state.LiveLinks = 2;
                state.FinaleCount = 2;
                state.Sectors = [anchor, second];
                window.UpdateState(state);
                SelectShopTab(window, ShopTab.Actions);

                foreach (var language in new[] { "en-US", "ru-RU" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    CheckShopLayout(window, capNotice);
                    CheckShopLayout(window, tools);
                    CheckShopLayout(window, details);
                    CheckShopLayout(window, flags);
                    CheckShopLayout(window, alertRow);
                    Assert.That(alert.Text, Does.Contain("3+"));
                    Assert.That(tabs.Size.Y, Is.GreaterThanOrEqualTo(110f), $"Tabs cramped in {language}");
                    Assert.That(actionsTab.Size.Y, Is.GreaterThanOrEqualTo(80f), $"Actions viewport cramped in {language}");
                }
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task EmptySectorsResetFilterPatchWarningDoesNotDuplicateAndNetworkFitsMinWidth()
    {
        MalfAiWindow window = null!;
        string culture = string.Empty;
        BoxContainer tools = null!, alertRow = null!;
        Button filterKey = null!, lights = null!;
        LineEdit search = null!;
        OptionButton sectors = null!;
        Label network = null!;
        RichTextLabel alert = null!, patchWarning = null!;
        var apc1 = new MalfAiSector(new NetEntity(120), "Engineering", Selected: true);
        var apc2 = new MalfAiSector(new NetEntity(121), "Medical");
        var state = new MalfAiState
        {
            Specialization = MalfAiSpecialization.Control,
            Cpu = 80,
            Capacity = 120,
            Links = 2,
            LiveLinks = 2,
            Required = 14,
            FinaleCount = 14,
            FinaleLimit = 16,
            Route = MalfAiRoute.Extraction,
            Fragments = 3,
            RequiredFragmentCount = 3,
            TransmissionDuration = 150,
            HoldRemaining = 150,
            LightsCost = 10,
            Monitor = true,
            PatchDetected = true,
            IncomeInterval = 15,
            IncomeLimit = 8,
            Sectors = [apc1, apc2],
        };

        await Client.WaitPost(() =>
        {
            culture = Client.CfgMan.GetCVar(CVars.LocCultureName);
            window = new MalfAiWindow();
            window.SetNavigationAvailability(true, true, true, true);
            window.OpenCentered();
            window.UpdateState(state);
            tools = window.FindControl<BoxContainer>("SectorTools");
            alertRow = window.FindControl<BoxContainer>("SectorAlertRow");
            alert = window.FindControl<RichTextLabel>("SectorAlert");
            patchWarning = window.FindControl<RichTextLabel>("PatchWarning");
            filterKey = window.FindControl<Button>("SectorFilterKey");
            search = window.FindControl<LineEdit>("SectorSearch");
            sectors = window.FindControl<OptionButton>("SectorSelection");
            lights = window.FindControl<Button>("Lights");
            network = window.FindControl<Label>("Network");
        });

        try
        {
            await ClickButton(filterKey);
            await Client.WaitAssertion(() =>
            {
                var loc = Client.ResolveDependency<ILocalizationManager>();
                var patchText = loc.GetString("malf-ai-investigation-detected");

                // PatchDetected stays visible in the shared banner across all tabs without duplicating inside ModulesTab.
                foreach (var tab in new[] { ShopTab.Actions, ShopTab.Modules, ShopTab.Finale })
                {
                    SelectShopTab(window, tab);
                    Assert.That(alertRow.VisibleInTree, Is.True);
                    Assert.That(alert.Text, Does.Contain(patchText));
                    Assert.That(patchWarning.Visible, Is.False);
                }

                // Long Russian and English network status strings must clip cleanly at 540x560 and expose full tooltip.
                foreach (var language in new[] { "ru-RU", "en-US" })
                {
                    Client.CfgMan.SetCVar(CVars.LocCultureName, language);
                    CheckShopLayout(window, network);
                    Assert.That(network.ClipText, Is.True);
                    Assert.That(network.ToolTip, Is.EqualTo(network.Text));
                }

                // Dropping to zero linked APCs must clear stale filter/search so the toolbar hides and future APCs are not hidden.
                search.SetText("Eng", invokeEvent: true);
                state.Links = 0;
                state.LiveLinks = 0;
                state.FinaleCount = 0;
                state.Sectors = [];
                window.UpdateState(state);

                Assert.That(tools.Visible, Is.False);
                Assert.That(search.Text, Is.Empty);
                Assert.That(sectors.Disabled, Is.True);
                Assert.That(lights.Disabled, Is.True);
                Assert.That(lights.ToolTip, Is.EqualTo(loc.GetString("malf-ai-ui-actions-no-sector")));

                // Capturing a non-key Medical APC later must not be trapped behind the old Key + "Eng" filter.
                state.Links = 1;
                state.LiveLinks = 1;
                state.Sectors = [apc2];
                window.UpdateState(state);

                Assert.That(tools.Visible, Is.False);
                Assert.That(sectors.Disabled, Is.False);
                Assert.That(sectors.SelectedId, Is.EqualTo(-1), "Recovering after losing the prior target still requires explicit selection.");
                Assert.That(sectors.ItemCount, Is.EqualTo(2));
                Assert.That(lights.ToolTip, Is.EqualTo(loc.GetString("malf-ai-ui-select-sector-reason")));
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Client.CfgMan.SetCVar(CVars.LocCultureName, culture);
                window.Close();
                window.Dispose();
            });
        }
    }

    [Test]
    public async Task RealEuiTracksLiveNavigationActionsAndIgnoresPostCloseState()
    {
        await StartNetwork();
        var capacity = 0;
        EntityUid second = default;
        NetEntity netSecond = default;
        await Server.WaitAssertion(() =>
        {
            _rule.IncomeInterval = 300;
            capacity = _rule.CpuCapacity;
            _role.Cpu = 0;
            Specialize(MalfAiSpecialization.Control);
            second = SEntMan.SpawnAttachedTo("APCBasic", _center.Offset(new Vector2(2, 0)));
            netSecond = SEntMan.GetNetEntity(second);
            Capture();
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() => Capture(second));
        await RunSeconds(0.5f);
        await Server.WaitAssertion(OpenShop);
        await RunTicksSync(5);

        MalfAiWindow GetWindow() =>
            Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<MalfAiWindow>().Single();

        OptionButton sectors = null!;
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow();
            sectors = window.FindControl<OptionButton>("SectorSelection");
            Assert.That(window.FindControl<Button>("NavJumpCore").Disabled, Is.False);
        });

        await PickSectorOption(sectors, 1);

        // Toggle JumpToCore enabled state without sending a MalfAiState tick; real EUI must live-update NavJumpCore.
        await Server.WaitAssertion(() =>
        {
            var jump = Actions.GetActions(_brain).Single(a => Actions.GetEvent(a.Owner) is JumpToCoreEvent);
            Actions.SetEnabled(jump.AsNullable(), false);
            Assert.That(_rule.Window!.PendingStateUpdate, Is.False);
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
            Assert.That(GetWindow().FindControl<Button>("NavJumpCore").Disabled, Is.True));

        await Server.WaitAssertion(() =>
        {
            var jump = Actions.GetActions(_brain).Single(a => Actions.GetEvent(a.Owner) is JumpToCoreEvent);
            Actions.SetEnabled(jump.AsNullable(), true);
            Assert.That(_rule.Window!.PendingStateUpdate, Is.False);
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
            Assert.That(GetWindow().FindControl<Button>("NavJumpCore").Disabled, Is.False));

        // Send the final balance before the server processes the close request.
        await Client.WaitPost(() => GetWindow().Close());
        await Server.WaitAssertion(() =>
        {
            var window = _rule.Window!;
            _role.Cpu = capacity;
            window.MarkDirty();
            window.Manager.SendUpdates();
            Assert.That(window.PendingStateUpdate, Is.False);
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var tracker = CEntMan.System<MalfAiSelectionSystem>();
            Assert.That(tracker.GetRemembered(), Is.EqualTo(netSecond));
            Assert.That(tracker.TrackCpuCap(new MalfAiState
            {
                Specialization = MalfAiSpecialization.Control,
                Capacity = capacity,
                Cpu = capacity,
            }), Is.True, "A late state must not consume the CPU notification after local close.");
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(_rule.Window, Is.Null);
            OpenShop();
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var reopened = GetWindow();
            Assert.That(reopened.FindControl<OptionButton>("SectorSelection").SelectedId, Is.EqualTo(1));
            Assert.That(CEntMan.System<MalfAiSelectionSystem>().GetRemembered(), Is.EqualTo(netSecond));
            Assert.That(reopened.FindControl<Button>("NavJumpCore").Disabled, Is.False);
        });
    }
}
