using Fenpo.Core.Search;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One line under the search box.
/// </summary>
public sealed class SearchRowViewModel
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SearchRowViewModel"/> class.
    /// </summary>
    /// <param name="item">Result.</param>
    public SearchRowViewModel(SearchItem item)
        : this(item, item.Title, item.Detail)
    {
    }

    private SearchRowViewModel(SearchItem? item, string title, string detail)
    {
        Item = item;
        Title = title;
        Detail = detail;
        Glyph = item?.Group switch
        {
            SearchGroup.Page => "\uE8A5",
            SearchGroup.Action => "\uE945",
            SearchGroup.Person => "\uE77B",
            SearchGroup.Setting => "\uE713",
            SearchGroup.Message => "\uE8BD",
            SearchGroup.File => "\uE8B7",
            SearchGroup.Notification => "\uEA8F",
            SearchGroup.Call => "\uE717",
            SearchGroup.Clipboard => "\uF0E3",
            _ => "\uE721",
        };
    }

    /// <summary>Gets the result, or null for the line that says nothing was found.</summary>
    public SearchItem? Item { get; }

    /// <summary>Gets the icon of its kind.</summary>
    public string Glyph { get; }

    /// <summary>Gets the first line.</summary>
    public string Title { get; }

    /// <summary>Gets the second line.</summary>
    public string Detail { get; }

    /// <summary>Gets a value indicating whether there is a second line.</summary>
    public bool HasDetail => Detail.Length > 0;

    /// <summary>
    /// Creates the line shown when nothing was found.
    /// </summary>
    /// <param name="text">What it says.</param>
    /// <returns>A line that opens nothing.</returns>
    public static SearchRowViewModel Nothing(string text) => new(null, text, string.Empty);

    /// <inheritdoc/>
    public override string ToString() => HasDetail ? $"{Title}, {Detail}" : Title;
}
