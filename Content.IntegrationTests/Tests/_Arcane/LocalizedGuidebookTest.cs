using System.Globalization;
using Content.Client.Guidebook;
using Content.Client.Guidebook.Richtext;
using Content.Arcane.Client.Silicons.MalfAi;
using Content.Shared.Guidebook;
using Content.Shared.Roles;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Arcane;

public sealed class LocalizedGuidebookTest : GameTest
{
    [TestCase("en-US", "Link APC")]
    [TestCase("ru-RU", "Захватить ЛКП")]
    public async Task MalfGuideIsReachableAndParsesInBothLanguages(string culture, string action)
    {
        await Client.WaitAssertion(() =>
        {
            var loc = Client.ResolveDependency<ILocalizationManager>();
            var parser = Client.ResolveDependency<DocumentParsingManager>();
            var prototypes = Client.ResolveDependency<IPrototypeManager>();
            var resources = Client.ResolveDependency<IResourceManager>();
            var previous = loc.DefaultCulture!;
            ProtoId<GuideEntryPrototype> guide = "ArcaneMalfAi";
            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo(culture));
                using var window = new MalfAiWindow();
                Assert.That(window.HelpGuidebookIds, Is.EqualTo(new[] { guide }));
                Assert.That(prototypes.Index<AntagPrototype>("MalfAi").Guides, Is.EqualTo(new[] { guide }));
                Assert.That(prototypes.Index<GuideEntryPrototype>("Antagonists").Children, Does.Contain(guide));
                var path = parser.ResolveDocumentPath(prototypes.Index(guide).Text);
                Assert.That(resources.ContentFileReadAllText(path), Does.Contain(action));
                using var document = new Document();
                Assert.That(parser.TryAddMarkup(document, guide), Is.True);
            }
            finally
            {
                loc.SetCulture(previous);
            }
        });
    }

    [TestCase("en-US", "Fireball", false)]
    [TestCase("ru-RU", "Огненный шар", true)]
    public async Task ResolvesDocumentsInTheActiveLocale(string culture, string fireball, bool translated)
    {
        await Client.WaitAssertion(() =>
        {
            var loc = Client.ResolveDependency<ILocalizationManager>();
            var parser = Client.ResolveDependency<DocumentParsingManager>();
            var resources = Client.ResolveDependency<IResourceManager>();
            var previousCulture = loc.DefaultCulture!;
            var wizard = new ResPath("/ServerInfo/_Goobstation/Guidebook/Antagonist/WizardSpells.xml");
            var translation = new ResPath("/ServerInfo/_Arcane/Guidebook/ru-RU/_Goobstation/Guidebook/Antagonist/WizardSpells.xml");
            var traumaRules = new ResPath("/ServerInfo/_Trauma/Guidebook/ServerRules/Rules.xml");

            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo(culture));
                var path = parser.ResolveDocumentPath(wizard);
                var text = resources.ContentFileReadAllText(path);

                Assert.Multiple(() =>
                {
                    Assert.That(path, Is.EqualTo(translated ? translation : wizard));
                    Assert.That(text, Does.Contain(fireball));
                    Assert.That(text, Does.Contain("6/4/2"));
                    Assert.That(parser.ResolveDocumentPath(traumaRules), Is.EqualTo(traumaRules));
                });
            }
            finally
            {
                loc.SetCulture(previousCulture);
            }
        });
    }
}
