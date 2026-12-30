using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Fenpo.Core.Pages;

/// <summary>
/// What a browser window says about its page: the address as the address bar shows it, whether the window is a private
/// one, and the address that goes on at the right moment of a video.
/// </summary>
public static partial class OpenPageText
{
    // Less is the start.
    private static readonly TimeSpan _worthSaying = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Reads the address bar. Browsers leave out "https://", and the bar also holds searches and pages of the browser itself.
    /// </summary>
    /// <param name="shown">The address bar's text.</param>
    /// <returns>A web address another device can open, or null.</returns>
    public static string? Address(string? shown)
    {
        var text = shown?.Trim();

        if (string.IsNullOrEmpty(text) || text.Length > 8000 || text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return null;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            // "about:blank", "mailto:someone": a scheme without slashes. A colon before a number is a port.
            if (NotAnAddress().IsMatch(text))
            {
                return null;
            }

            text = $"https://{text}";
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.UserInfo.Length == 0 && CanBeReached(uri)
            ? uri.AbsoluteUri
            : null;
    }

    /// <summary>
    /// Puts how far a video is into the address of a site that has a way for it.
    /// </summary>
    /// <param name="address">Address.</param>
    /// <param name="position">How far it is, when known.</param>
    /// <returns>The address to open.</returns>
    public static string At(string address, TimeSpan? position)
    {
        if (position is not { } at || at < _worthSaying || !Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            return address;
        }

        var seconds = ((long)at.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        var host = uri.Host.ToLowerInvariant();

        if (host == "vimeo.com" || host.EndsWith(".vimeo.com", StringComparison.Ordinal))
        {
            return new UriBuilder(uri) { Fragment = $"t={seconds}s" }.Uri.AbsoluteUri;
        }

        if (host == "youtu.be" || ((host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal)) && uri.AbsolutePath == "/watch"))
        {
            var rest = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("t=", StringComparison.Ordinal) && !p.StartsWith("start=", StringComparison.Ordinal));
            return new UriBuilder(uri) { Query = string.Join('&', [.. rest, $"t={seconds}s"]) }.Uri.AbsoluteUri;
        }

        return address;
    }

    /// <summary>
    /// Whether a browser window is a private one. Without a word list: the words differ by language, where they stand does
    /// not.
    /// </summary>
    /// <param name="title">The window's title.</param>
    /// <param name="spoken">The window's name for screen readers.</param>
    /// <returns>True for a private or guest window.</returns>
    public static bool IsPrivate(string title, string spoken)
    {
        if (title.Contains("InPrivate", StringComparison.OrdinalIgnoreCase) || spoken.Contains("InPrivate", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // "Page — Mozilla Firefox", and in a private window "Page — Mozilla Firefox Private Browsing".
        var firefox = title.LastIndexOf("Mozilla Firefox", StringComparison.Ordinal);

        if (firefox >= 0)
        {
            return title[(firefox + "Mozilla Firefox".Length)..].Trim().Length > 0;
        }

        // "Page - Google Chrome", for screen readers "Page - Google Chrome (Incognito)". The page's own brackets are in both.
        return spoken.TrimEnd().EndsWith(')') && !title.TrimEnd().EndsWith(')');
    }

    /// <summary>
    /// Leaves the browser's name out of a window title.
    /// </summary>
    /// <param name="title">Window title.</param>
    /// <returns>The page's title.</returns>
    public static string PageTitle(string title)
    {
        var text = Invisible().Replace(title, string.Empty).Trim();
        var end = Math.Max(text.LastIndexOf(" - ", StringComparison.Ordinal), text.LastIndexOf(" — ", StringComparison.Ordinal));
        return end > 0 ? text[..end].Trim() : text;
    }

    // This PC itself means another device there.
    private static bool CanBeReached(Uri uri)
    {
        var host = uri.Host.Trim('[', ']');
        return IPAddress.TryParse(host, out var address)
            ? !IPAddress.IsLoopback(address)
            : host.Contains('.', StringComparison.Ordinal) && !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.\-]*:(?!\d)")]
    private static partial Regex NotAnAddress();

    // Edge writes a zero-width space into its own name.
    [GeneratedRegex(@"[\u200B-\u200F\u202A-\u202E\u2060\uFEFF]")]
    private static partial Regex Invisible();
}
