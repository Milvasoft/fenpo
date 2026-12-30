namespace Fenpo.Core.Settings;

/// <summary>
/// A language Fenpo speaks.
/// </summary>
/// <param name="Tag">Its tag, as in the Strings folder.</param>
/// <param name="Name">Its own name.</param>
public sealed record AppLanguage(string Tag, string Name);

/// <summary>
/// The languages Fenpo speaks.
/// </summary>
public static class AppLanguages
{
    /// <summary>
    /// Gets them all: the two Fenpo is written in, then the translations by name.
    /// </summary>
    public static IReadOnlyList<AppLanguage> All { get; } =
    [
        new("tr-TR", "Türkçe"),
        new("en-US", "English"),
        new("de-DE", "Deutsch"),
        new("es-ES", "Español"),
        new("fr-FR", "Français"),
        new("it-IT", "Italiano"),
        new("pt-BR", "Português (Brasil)"),
        new("ru-RU", "Русский"),
    ];

    /// <summary>
    /// Finds what Windows shows for the languages of the user: the first one Fenpo speaks, else English.
    /// </summary>
    /// <param name="preferred">The user's languages, the most wanted first.</param>
    /// <returns>The language.</returns>
    public static AppLanguage For(IEnumerable<string> preferred)
    {
        var known = preferred.Select(p => All.FirstOrDefault(l => Primary(l.Tag).Equals(Primary(p), StringComparison.OrdinalIgnoreCase)));
        return known.OfType<AppLanguage>().FirstOrDefault() ?? All[1];
    }

    private static string Primary(string tag) => tag.Split('-')[0];
}
