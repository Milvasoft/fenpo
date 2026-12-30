using System.Text.RegularExpressions;
using System.Xml.Linq;
using Fenpo.Core.Settings;

namespace Fenpo.Core.Tests.Settings;

public sealed partial class AppLanguagesTests
{
    [Theory]
    [InlineData("de-AT", "de-DE")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("tr", "tr-TR")]
    [InlineData("ja-JP", "en-US")]
    public void TheUsersLanguageIsFound(string preferred, string tag) => Assert.Equal(tag, AppLanguages.For([preferred]).Tag);

    [Fact]
    public void ALaterLanguageOfTheUserComesBeforeEnglish() => Assert.Equal("fr-FR", AppLanguages.For(["ja-JP", "fr-CA", "en-US"]).Tag);

    /// <summary>
    /// Every language has every text, with the same places to fill in.
    /// </summary>
    [Fact]
    public void EveryLanguageIsWhole()
    {
        var english = Read("en-US");

        foreach (var language in AppLanguages.All)
        {
            var texts = Read(language.Tag);
            Assert.Equal(english.Keys.Order(StringComparer.Ordinal), texts.Keys.Order(StringComparer.Ordinal));
            var wrong = english.Where(e => texts[e.Key].Length == 0 || !Places(e.Value).SequenceEqual(Places(texts[e.Key]))).Select(e => $"{language.Tag} {e.Key}").ToList();
            Assert.Empty(wrong);
        }
    }

    private static Dictionary<string, string> Read(string tag)
    {
        var folder = AppContext.BaseDirectory;

        while (!Directory.Exists(Path.Combine(folder, "src", "Fenpo.App", "Strings")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("Fenpo.App/Strings");
        }

        return XDocument.Load(Path.Combine(folder, "src", "Fenpo.App", "Strings", tag, "Resources.resw")).Root!.Elements("data").ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value, StringComparer.Ordinal);
    }

    private static IEnumerable<string> Places(string text) => Place().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal);

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Place();
}
