// Arcane-Start
using Content.Client.TextScreen;
using NUnit.Framework;

namespace Content.Tests.Client._Arcane;

[TestFixture]
public sealed class TextScreenGlyphTest
{
    [TestCase('\u0411')]
    [TestCase('\u0431')]
    [TestCase('\u00E9')]
    [TestCase('\u0666')]
    public void UnsupportedLettersAndDigitsHaveNoSpriteState(char character)
    {
        Assert.That(TextScreenSystem.GetStateFromChar(character), Is.Null);
    }

    [TestCase('6', "6")]
    [TestCase(':', "colon")]
    [TestCase(' ', "blank")]
    [TestCase('I', "i")]
    [SetCulture("tr-TR")]
    public void SupportedCharactersUseAssetStateNamesInAnyCulture(char character, string expectedState)
    {
        Assert.That(TextScreenSystem.GetStateFromChar(character), Is.EqualTo(expectedState));
    }
}
// Arcane-End
