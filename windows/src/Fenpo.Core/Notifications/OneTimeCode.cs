using System.Globalization;
using System.Text.RegularExpressions;

namespace Fenpo.Core.Notifications;

/// <summary>
/// Finds the one-time code in a notification ("482 913 is your code"), so that it can be copied with one click.
/// </summary>
public static partial class OneTimeCode
{
    // Further than this from a word such as "code", a number is something else.
    private const int _reach = 90;

    /// <summary>
    /// Finds the code.
    /// </summary>
    /// <param name="title">Notification title.</param>
    /// <param name="text">Notification text.</param>
    /// <returns>The digits or letters to type, without spaces; null when the notification has no code.</returns>
    public static string? Find(string title, string text)
    {
        var titleSpeaksOfCode = Keyword().IsMatch(title);
        return FindIn(text, titleSpeaksOfCode) ?? (titleSpeaksOfCode ? FindIn(title, false) : null);
    }

    private static string? FindIn(string text, bool announced)
    {
        var words = Keyword().Matches(text);

        if (words.Count == 0 && !announced)
        {
            return null;
        }

        string? best = null;
        var bestDistance = int.MaxValue;

        foreach (var match in Candidate().Matches(text).Where(m => !IsSomethingElse(text, m)))
        {
            var distance = words.Count == 0 ? _reach : words.Min(w => Distance(w, match));

            // "Your 2026 report" next to a real code: years lose.
            if (match.Length == 4 && int.TryParse(match.ValueSpan, CultureInfo.InvariantCulture, out var year) && year is >= 1990 and <= 2099)
            {
                distance += _reach / 2;
            }

            if (distance <= _reach && distance < bestDistance)
            {
                best = match.Groups["code"].Value;
                bestDistance = distance;
            }
        }

        best ??= Lettered().Match(text) is { Success: true } lettered ? lettered.Groups["code"].Value : null;
        return best?.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
    }

    // The last digits of a card or an account, as banks write them.
    private static bool IsSomethingElse(string text, Match match) => CardBefore().IsMatch(text[..match.Index]) || CardAfter().IsMatch(text[(match.Index + match.Length)..]);

    private static int Distance(Match word, Match number) => word.Index < number.Index ? number.Index - (word.Index + word.Length) : word.Index - (number.Index + number.Length);

    [GeneratedRegex(@"(?<![\p{L}])(kod(u|un|unuz|unu|unuzu|umuz)?(?![\p{L}])|[şsŞ][iıİI]fre|parola|do[ğgĞ]rulama|tek\s*kullan[ıiİI]ml[ıiİI]k|code(?![\p{L}])|passcode|password|verification|otp(?![\p{L}])|pin(?![\p{L}]))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Keyword();

    // 4 to 8 digits, or two groups of three. Not part of an amount, a date, a time, a phone number or a longer id.
    [GeneratedRegex(@"(?<![\p{L}\d_*#+/:₺$€£]|[₺$€£]\s|\d[ .,\-]|\p{L}\p{L}-)(?:\p{Lu}-)?(?<code>\d{3}[ -]\d{3}|\d{4,8})(?![\p{L}\d_*/:%]|[.,\-]\d|\s\d|\s?(?:TL|₺|\$|€|£|USD|EUR|GBP|TRY)(?!\p{L}))", RegexOptions.CultureInvariant)]
    private static partial Regex Candidate();

    // Codes with letters only right after the word: "code: 7F3K9Q".
    [GeneratedRegex(@"(?:(?i:kodu?(?:n|nuz)?|code|otp)\s*(?::|(?i:is))\s*)(?<code>(?=[A-Z0-9]*\d)[A-Z0-9]{5,8})(?![\p{L}\d])", RegexOptions.CultureInvariant)]
    private static partial Regex Lettered();

    [GeneratedRegex(@"(son\s*(4|dört)\s*(hane\p{L}*|rakam\p{L}*)?|sonu|ending(\s*(in|with))?|last\s*(4|four)(\s*digits)?)\s*:?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CardBefore();

    [GeneratedRegex(@"^\s*(ile\s+biten|no['’]?lu|nolu|numaral[ıi])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CardAfter();
}
