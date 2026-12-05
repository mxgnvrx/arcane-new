// Arcane-Start
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Content.Goobstation.UIKit.UserInterface.Controls;
using Moq;
using NUnit.Framework;
using Robust.Client.Console;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Utility;
using Robust.UnitTesting;

namespace Content.Tests.Client.UserInterface.Controls;

[TestFixture]
public sealed class ChatOutputSelectionTest : RobustIntegrationTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task FollowSquareAndTextSelection(bool reverse)
    {
        var clipboard = new Mock<IClipboardManager>();
        var client = StartClient(new ClientIntegrationOptions
        {
            Pool = false,
            LoadTestAssembly = false,
            ContentStart = true,
            BeforeRegisterComponents = () =>
            {
                var components = IoCManager.Resolve<IComponentFactory>();
                components.DoAutoRegistrations();
                components.GenerateNetIds();
            },
            InitIoC = () => IoCManager.RegisterInstance<IClipboardManager>(clipboard.Object, overwrite: true),
        });
        await client.WaitIdleAsync();

        var panel = default(CustomOutputPanel);
        var followClicks = 0;
        var inside = default(ScreenCoordinates);
        var outside = default(ScreenCoordinates);
        var first = default(ScreenCoordinates);
        var last = default(ScreenCoordinates);

        await client.WaitPost(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            client.ResolveDependency<IClientConsoleHost>().RegisterCommand("test_chat_follow", (_, _, _) => followClicks++);
            var font = new TestFont();
            panel = new CustomOutputPanel { AlwaysRender = true };
            panel.Stylesheet = new Stylesheet(new[]
            {
                new StyleRule(new SelectorElement(null, null, null, null), new[] { new StyleProperty("font", font) }),
            });
            ui.RootControl.AddChild(panel);
            panel.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(220, 120)));
            panel.AddMessage(FormattedMessage.FromMarkupOrThrow(
                "[cmdlink=\"(F)\" command=\"test_chat_follow\" square=1 /] [color=green]A🙂 B[/color]"), null);
            panel.AddText("second");

            var render = new Mock<IRenderHandle>();
            render.SetupGet(r => r.DrawingHandleScreen).Returns(new Mock<DrawingHandleScreen>(Texture.White).Object);
            ui.RenderControl(render.Object, panel, panel.GlobalPixelPosition);

            var button = panel.Children.SelectMany(child => child.Children).OfType<Label>().Single();
            var square = button.GlobalPixelRect;
            Assert.That(square.Width, Is.GreaterThan(0).And.EqualTo(square.Height));

            var window = ui.RootControl.Window.Id;
            inside = new ScreenCoordinates(square.Left + 1, square.Top + 1, window);
            outside = new ScreenCoordinates(square.Right + 1, square.Top + 1, window);
            first = new ScreenCoordinates(square.Right + 6, square.Top + 2, window);
            var secondRow = font.SecondRowBaseline - font.GetAscent(panel.UIScale) + panel.GlobalPixelPosition.Y;
            Assert.That(secondRow, Is.GreaterThanOrEqualTo(square.Bottom));
            last = new ScreenCoordinates(square.Left + 31, secondRow + 2, window);
            Assert.That(ui.MouseGetControl(inside), Is.SameAs(button));
            Assert.That(ui.MouseGetControl(outside), Is.SameAs(panel));
            Assert.That(ui.MouseGetControl(new ScreenCoordinates(square.Left + 1, secondRow + 2, window)), Is.SameAs(panel));
        });

        await Send(EngineKeyFunctions.UIClick, BoundKeyState.Down, inside);
        await Send(EngineKeyFunctions.UIClick, BoundKeyState.Up, inside);
        await Send(EngineKeyFunctions.UIClick, BoundKeyState.Down, outside);
        await Send(EngineKeyFunctions.UIClick, BoundKeyState.Up, outside);
        await Send(EngineKeyFunctions.UIClick, BoundKeyState.Down, reverse ? last : first);
        await Send(EngineKeyFunctions.UIClick, BoundKeyState.Up, reverse ? first : last);
        await Send(EngineKeyFunctions.TextCopy, BoundKeyState.Down, last);

        Assert.That(followClicks, Is.EqualTo(1));
        clipboard.Verify(c => c.SetText("A🙂 B\nsecond"), Times.Once);

        async Task Send(BoundKeyFunction function, BoundKeyState state, ScreenCoordinates screen)
        {
            Control control = null;
            GUIBoundKeyEventArgs args = null;
            await client.WaitPost(() =>
            {
                var ui = client.ResolveDependency<IUserInterfaceManager>();
                control = function == EngineKeyFunctions.UIClick ? ui.MouseGetControl(screen) : ui.KeyboardFocused;
                Assert.That(control, Is.Not.Null);
                var relative = screen.Position - control.GlobalPixelPosition;
                args = new GUIBoundKeyEventArgs(function, state, screen, function == EngineKeyFunctions.UIClick,
                    relative / control.UIScale, relative);
            });
            await client.DoGuiEvent(control, args);
        }
    }

    private sealed class TestFont : Font
    {
        public float SecondRowBaseline { get; private set; }

        public override int GetAscent(float scale) => 8;
        public override int GetHeight(float scale) => 10;
        public override int GetDescent(float scale) => 2;
        public override int GetLineHeight(float scale) => 12;
        public override float DrawChar(DrawingHandleBase handle, Rune rune, Vector2 baseline, float scale, Color color,
            bool fallback = true)
        {
            if (rune.Value == 's')
                SecondRowBaseline = baseline.Y;
            return 5;
        }
        public override float DrawCharOutline(DrawingHandleBase handle, Rune rune, Vector2 baseline, float scale,
            TextOutline outline, bool fallback = true) => 5;
        public override CharMetrics? GetCharMetrics(Rune rune, float scale, bool fallback = true) => new(0, 8, 5, 5, 10);
    }
}
// Arcane-End
