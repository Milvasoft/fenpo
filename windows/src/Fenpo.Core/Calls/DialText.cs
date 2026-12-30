using Fenpo.Core.Contacts;

namespace Fenpo.Core.Calls;

/// <summary>
/// Numbers the PC asks the phone to call.
/// </summary>
public static class DialText
{
    private const int _longest = 32;

    /// <summary>
    /// Reduces a typed or stored number to what a dialer takes. Unlike a number for messages it may be short (112) or a
    /// service code (*100#).
    /// </summary>
    /// <param name="text">Typed text.</param>
    /// <returns>Digits with "+", "*" and "#"; null when the text is not a number.</returns>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var number = new System.Text.StringBuilder();

        foreach (var c in text.Trim())
        {
            if (char.IsAsciiDigit(c) || c is '*' or '#' || (c == '+' && number.Length == 0))
            {
                number.Append(c);
            }
            else if (!char.IsWhiteSpace(c) && c is not ('-' or '(' or ')' or '.' or '/'))
            {
                return null;
            }
        }

        return number.Length <= _longest && number.ToString().Any(char.IsAsciiDigit) ? number.ToString() : null;
    }

    /// <summary>
    /// Finds the number behind the name of a recent call.
    /// </summary>
    /// <param name="name">Name or number as the phone showed it.</param>
    /// <param name="contacts">Known numbers.</param>
    /// <returns>The number; null when nobody or more than one number has that name.</returns>
    public static string? NumberOf(string name, IEnumerable<ContactNumber> contacts)
    {
        if (Clean(name) is { } number)
        {
            return number;
        }

        var found = contacts.Where(c => string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase)).Select(c => Clean(c.Number)).OfType<string>().Distinct().Take(2).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>
    /// Finds people for what is typed in the number box.
    /// </summary>
    /// <param name="text">Part of a name or number.</param>
    /// <param name="contacts">Known numbers.</param>
    /// <param name="count">At most this many.</param>
    /// <returns>Matches; names that start with the text first.</returns>
    public static IReadOnlyList<ContactNumber> Suggest(string text, IEnumerable<ContactNumber> contacts, int count = 8)
    {
        var typed = text.Trim();

        if (typed.Length == 0)
        {
            return [];
        }

        var digits = Clean(typed)?.TrimStart('0', '+');
        return
        [
            .. contacts
                .Where(c => c.Name.Contains(typed, StringComparison.CurrentCultureIgnoreCase) || (digits is { Length: > 2 } && Clean(c.Number)?.Contains(digits, StringComparison.Ordinal) == true))
                .OrderByDescending(c => c.Name.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(count),
        ];
    }
}
