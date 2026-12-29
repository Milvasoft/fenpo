namespace Fenpo.Core.Settings;

/// <summary>
/// A part of Fenpo with its own place in the menu. "My phone" and Settings are always there.
/// </summary>
public enum AppPart
{
    /// <summary>The phone's notifications.</summary>
    Notifications,

    /// <summary>Text messages.</summary>
    Messages,

    /// <summary>Incoming and recent calls.</summary>
    Calls,

    /// <summary>Files, photos, shared folders and the photo backup.</summary>
    Files,

    /// <summary>The shared clipboard.</summary>
    Clipboard,

    /// <summary>The phone's camera on the PC.</summary>
    Camera,

    /// <summary>Sound, screen, mouse and settings the PC and the phone share.</summary>
    Control,

    /// <summary>Notes to yourself.</summary>
    Notes,

    /// <summary>What Fenpo did in the last weeks.</summary>
    Activity,
}

/// <summary>
/// A card on the home page below the phone.
/// </summary>
public enum HomeCard
{
    /// <summary>The newest notifications.</summary>
    Notifications,

    /// <summary>What the phone plays.</summary>
    Media,

    /// <summary>The newest transfers.</summary>
    Transfers,
}

/// <summary>
/// One item of a list the user arranged.
/// </summary>
/// <param name="Id">Name of the <see cref="AppPart"/> or <see cref="HomeCard"/>. A text, so that settings saved by a newer Fenpo can still be read.</param>
/// <param name="Shown">Whether it is on.</param>
public sealed record ArrangedItem(string Id, bool Shown = true);

/// <summary>
/// The user's order of the menu and the home page's cards, and what they turned off.
/// </summary>
public static class Arrangement
{
    /// <summary>
    /// Completes a saved list: what this version does not know and what is there twice is left out; what the list does
    /// not know yet comes after the item it follows by default, turned on.
    /// </summary>
    /// <typeparam name="T"><see cref="AppPart"/> or <see cref="HomeCard"/>.</typeparam>
    /// <param name="saved">The saved list; empty when nothing was arranged.</param>
    /// <returns>Every item once, in the user's order.</returns>
    public static IReadOnlyList<ArrangedItem> Of<T>(IReadOnlyList<ArrangedItem> saved)
        where T : struct, Enum
    {
        var known = Enum.GetNames<T>();
        var list = saved.Where(i => known.Contains(i.Id)).DistinctBy(i => i.Id).ToList();

        for (var i = 0; i < known.Length; i++)
        {
            if (list.All(item => item.Id != known[i]))
            {
                list.Insert(i == 0 ? 0 : list.FindIndex(item => item.Id == known[i - 1]) + 1, new ArrangedItem(known[i]));
            }
        }

        return list;
    }

    /// <summary>
    /// Moves an item one place.
    /// </summary>
    /// <param name="list">A complete list.</param>
    /// <param name="id">The item.</param>
    /// <param name="up">True for one place up, false for one place down.</param>
    /// <returns>The new list; the same one when there is no place to go.</returns>
    public static IReadOnlyList<ArrangedItem> Move(IReadOnlyList<ArrangedItem> list, string id, bool up)
    {
        var moved = list.ToList();
        var from = moved.FindIndex(i => i.Id == id);
        var to = up ? from - 1 : from + 1;

        if (from < 0 || to < 0 || to >= moved.Count)
        {
            return list;
        }

        (moved[from], moved[to]) = (moved[to], moved[from]);
        return moved;
    }

    /// <summary>
    /// Turns an item on or off; it keeps its place.
    /// </summary>
    /// <param name="list">A complete list.</param>
    /// <param name="id">The item.</param>
    /// <param name="shown">On or off.</param>
    /// <returns>The new list.</returns>
    public static IReadOnlyList<ArrangedItem> Show(IReadOnlyList<ArrangedItem> list, string id, bool shown) => [.. list.Select(i => i.Id == id ? i with { Shown = shown } : i)];

    /// <summary>
    /// The cards to show: those the user left on, without those of a part that is off.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <returns>Cards in the user's order.</returns>
    public static IReadOnlyList<HomeCard> Cards(AppSettings settings)
    {
        var shown = Of<HomeCard>(settings.HomeCards).Where(i => i.Shown).Select(i => Enum.Parse<HomeCard>(i.Id));
        return [.. shown.Where(card => PartOf(card) is not { } part || settings.IsOn(part))];
    }

    /// <summary>
    /// The parts in the menu.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <returns>Parts that are on, in the user's order.</returns>
    public static IReadOnlyList<AppPart> Menu(AppSettings settings) => [.. Of<AppPart>(settings.MenuParts).Where(i => i.Shown).Select(i => Enum.Parse<AppPart>(i.Id))];

    /// <summary>
    /// The part a card shows something of.
    /// </summary>
    /// <param name="card">Card.</param>
    /// <returns>Its part, or null for a card on its own.</returns>
    public static AppPart? PartOf(HomeCard card) => card switch
    {
        HomeCard.Notifications => AppPart.Notifications,
        HomeCard.Transfers => AppPart.Files,
        _ => null,
    };
}
