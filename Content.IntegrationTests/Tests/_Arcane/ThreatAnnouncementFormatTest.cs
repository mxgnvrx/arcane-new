using System.Globalization;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class ThreatAnnouncementFormatTest : GameTest
{
    [TestCase("en-US", "ALERT LEVEL:")]
    [TestCase("ru-RU", "УРОВЕНЬ УГРОЗЫ:")]
    public async Task HeaderDoesNotExposeChatTags(string culture, string expectedHeader)
    {
        await Server.WaitAssertion(() =>
        {
            var loc = Server.ResolveDependency<ILocalizationManager>();
            var originalCulture = loc.DefaultCulture!;
            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo(culture));
                var level = loc.GetString("alert-level-amber");
                var announcement = loc.GetString("alert-level-announcement-full",
                    ("name", level), ("announcement", "Body text"), ("instructions", "Instructions"));
                Assert.That(announcement, Does.Contain(expectedHeader).And.Contain(level).And.Contain("Body text").And.Contain("Instructions"));
                Assert.That(announcement, Does.Not.Contain("[bold]").And.Not.Contain("[/bold]"));
            }
            finally
            {
                loc.SetCulture(originalCulture);
            }
        });
    }
}
