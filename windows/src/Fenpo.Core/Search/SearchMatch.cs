using System.Globalization;
using System.Text;

namespace Fenpo.Core.Search;

/// <summary>
/// Something the search box can find.
/// </summary>
/// <param name="Group">What it is; the order of the values is the order of equally good results.</param>
/// <param name="Title">Name, sender or file name.</param>
/// <param name="Detail">Second line: a message, an explanation.</param>
/// <param name="Target">What opening it needs, for example a phone number; meaning depends on the group.</param>
/// <param name="At">When it happened, or null for things without a time.</param>
public sealed record SearchItem(SearchGroup Group, string Title, string Detail = "", string Target = "", DateTimeOffset? At = null);

/// <summary>
/// What a search result is.
/// </summary>
public enum SearchGroup
{
    /// <summary>A page of Fenpo.</summary>
    Page,

    /// <summary>Something Fenpo does at once, such as ringing the phone.</summary>
    Action,

    /// <summary>A person: a conversation or a contact.</summary>
    Person,

    /// <summary>A setting.</summary>
    Setting,

    /// <summary>A message.</summary>
    Message,

    /// <summary>A sent or received file.</summary>
    File,

    /// <summary>A phone notification.</summary>
    Notification,

    /// <summary>A call.</summary>
    Call,

    /// <summary>Copied text.</summary>
    Clipboard,
}

/// <summary>
/// Finds what the user typed: every word must appear, in any order, and neither case nor accents matter ("istanbul"
/// finds "İSTANBUL", "ogretmen" finds "Öğretmen").
/// </summary>
public static class SearchMatch
{
    /// <summary>
    /// Finds the best results.
    /// </summary>
    /// <param name="query">What the user typed.</param>
    /// <param name="items">Everything that can be found.</param>
    /// <param name="perGroup">The most results of one group, so that many messages do not hide a person or a page.</param>
    /// <param name="total">The most results.</param>
    /// <returns>Results, best first; empty for an empty query.</returns>
    public static IReadOnlyList<SearchItem> Find(string query, IEnumerable<SearchItem> items, int perGroup = 4, int total = 12)
    {
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 0)
        {
            return [];
        }

        return [.. items
            .Select(item => (Item: item, Score: Score(words, item)))
            .Where(r => r.Score > 0)
            .GroupBy(r => r.Item.Group)
            .SelectMany(g => g.OrderByDescending(r => r.Score).ThenByDescending(r => r.Item.At).DistinctBy(r => (r.Item.Title, r.Item.Detail, r.Item.Target)).Take(perGroup))
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Item.Group)
            .ThenByDescending(r => r.Item.At)
            .Take(total)
            .Select(r => r.Item)];
    }

    /// <summary>
    /// Makes text comparable: lower case, without accents, every run of other characters one space.
    /// </summary>
    /// <param name="text">Text.</param>
    /// <returns>Letters and digits separated by single spaces.</returns>
    public static string Fold(string text)
    {
        // Half an emoji, as a cut message has it, cannot be normalized.
        text = text.Any(char.IsSurrogate) ? string.Concat(text.EnumerateRunes()) : text;
        var folded = new StringBuilder(text.Length);

        foreach (var c in text.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark || c is '\'' or '’')
            {
                continue;
            }

            if (char.IsLetterOrDigit(c))
            {
                folded.Append(c == 'ı' ? 'i' : char.ToLowerInvariant(c));
            }
            else if (folded.Length > 0 && folded[^1] != ' ')
            {
                folded.Append(' ');
            }
        }

        return folded.ToString().TrimEnd();
    }

    // The start of the title counts most, then the start of a word in it, then anywhere, then the detail.
    private static int Score(string[] words, SearchItem item)
    {
        var title = Fold(item.Title);
        var detail = Fold(item.Detail);
        var score = 0;

        foreach (var word in words)
        {
            var found = title.StartsWith(word, StringComparison.Ordinal) ? 8
                : title.Contains(" " + word, StringComparison.Ordinal) ? 6
                : title.Contains(word, StringComparison.Ordinal) ? 3
                : detail.StartsWith(word, StringComparison.Ordinal) || detail.Contains(" " + word, StringComparison.Ordinal) ? 2
                : detail.Contains(word, StringComparison.Ordinal) ? 1 : 0;

            // Phone numbers are typed with or without spaces and the leading zero.
            if (found == 0 && word.All(char.IsAsciiDigit) && word.Length >= 3 && item.Target.Contains(word.TrimStart('0'), StringComparison.Ordinal))
            {
                found = 3;
            }

            if (found == 0)
            {
                return 0;
            }

            score += found;
        }

        return score;
    }
}
