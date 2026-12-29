namespace Fenpo.Core.Settings;

/// <summary>
/// The card on the home page that says once what an update brought.
/// </summary>
public static class WhatsNew
{
    /// <summary>
    /// The current news. Goes up by one with every release worth a card; the card's texts change with it.
    /// </summary>
    public const int Edition = 1;

    /// <summary>
    /// Gets a value indicating whether the card is shown. Someone who just installed Fenpo has nothing to catch up on:
    /// the first start marks the news as seen.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <returns>True until the user closed it.</returns>
    public static bool IsDue(AppSettings settings) => settings is { FirstVersion: not null, SetupCompleted: true } && settings.NewsSeen < Edition;
}
