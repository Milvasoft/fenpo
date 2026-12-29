using Fenpo.Core.Search;

namespace Fenpo.Core.Tests.Search;

public sealed class SearchMatchTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("istanbul", "İSTANBUL Kart")]
    [InlineData("ISPARTA", "ısparta")]
    [InlineData("ogretmen", "Ayşe Öğretmen")]
    [InlineData("ayse  ogr", "Ayşe Öğretmen")]
    [InlineData("öğretmen ayşe", "Ayşe Öğretmen")]
    [InlineData("fenpoda", "Fenpo’da ara")]
    [InlineData("v3", "Sözleşme_v3.pdf")]
    public void FindsWithoutCaseAndAccents(string query, string title) => Assert.Single(SearchMatch.Find(query, [new(SearchGroup.File, title)]));

    [Theory]
    [InlineData("")]
    [InlineData("  .")]
    [InlineData("ayşe veli")]
    public void FindsNothingWhenAWordIsMissing(string query) => Assert.Empty(SearchMatch.Find(query, [new(SearchGroup.Person, "Ayşe Öğretmen", "Yarın görüşürüz")]));

    [Fact]
    public void TheStartOfANameComesBeforeTheMiddleOfAMessage()
    {
        SearchItem[] items =
        [
            new(SearchGroup.Message, "Mehmet", "Pazar günü ali geliyor", At: _now),
            new(SearchGroup.Person, "Vali Konağı"),
            new(SearchGroup.Person, "Kemal Ali"),
            new(SearchGroup.Person, "Ali Veli"),
        ];

        Assert.Equal(["Ali Veli", "Kemal Ali", "Vali Konağı", "Mehmet"], SearchMatch.Find("ali", items).Select(i => i.Title));
    }

    [Fact]
    public void ManyMessagesLeaveRoomAndNewerOnesComeFirst()
    {
        var messages = Enumerable.Range(0, 50).Select(i => new SearchItem(SearchGroup.Message, "Pano", $"Mesaj {i}", At: _now.AddMinutes(i)));
        var found = SearchMatch.Find("pano", [.. messages, new(SearchGroup.Page, "Pano")]);

        Assert.Equal(5, found.Count);
        Assert.Equal(SearchGroup.Page, found[0].Group);
        Assert.Equal("Mesaj 49", found[1].Detail);
    }

    [Fact]
    public void HalfAnEmojiIsNoProblem() => Assert.Single(SearchMatch.Find("selam", [new(SearchGroup.Message, "Ayşe", "Selam \ud83d")]));

    [Theory]
    [InlineData("0532111", true)]
    [InlineData("532111", true)]
    [InlineData("0533", false)]
    public void ContactsAreFoundByNumber(string query, bool found) => Assert.Equal(found, SearchMatch.Find(query, [new(SearchGroup.Person, "Ayşe", Target: "5321112233")]).Count == 1);

    [Fact]
    public void TheSameThingIsListedOnce() => Assert.Single(SearchMatch.Find("fatura", [new(SearchGroup.File, "Fatura.pdf", At: _now), new(SearchGroup.File, "Fatura.pdf", At: _now.AddDays(-1))]));
}
