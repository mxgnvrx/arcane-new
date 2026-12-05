using Content.Client.PDA;
using Robust.Client.UserInterface.Controls;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class PdaNavigationIconTest : GameTest
{
    [Test]
    public async Task PowerIconFitsNavigationButton()
    {
        await Client.WaitAssertion(() =>
        {
            using var menu = new PdaMenu();
            var icon = menu.PowerOffButton.FindControl<AnimatedTextureRect>("Icon");
            Assert.That(icon.DisplayRect.TextureSizeTarget.X, Is.GreaterThan(0).And.LessThanOrEqualTo(32));
            Assert.That(icon.DisplayRect.TextureSizeTarget.Y, Is.GreaterThan(0).And.LessThanOrEqualTo(32));
        });
    }
}
