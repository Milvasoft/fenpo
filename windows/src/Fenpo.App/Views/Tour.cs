using Fenpo.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Views;

/// <summary>
/// Walks through the menu and says in a sentence what each part is for. Only parts the user has in the menu.
/// </summary>
/// <param name="tip">The bubble.</param>
/// <param name="navigation">The menu.</param>
/// <param name="open">Opens a page.</param>
/// <param name="localization">Texts.</param>
internal sealed class Tour(TeachingTip tip, NavigationView navigation, Action<string> open, LocalizationService localization)
{
    private readonly TeachingTip _tip = tip;
    private readonly NavigationView _navigation = navigation;
    private readonly Action<string> _open = open;
    private readonly LocalizationService _localization = localization;
    private List<NavigationViewItem> _steps = [];
    private int _at;

    /// <summary>
    /// Starts at the first part.
    /// </summary>
    public void Start()
    {
        _tip.IsOpen = false;
        _steps = [.. _navigation.MenuItems.Concat(_navigation.FooterMenuItems).OfType<NavigationViewItem>().Where(i => i.Visibility == Visibility.Visible)];
        _at = 0;
        Show();
    }

    /// <summary>
    /// Goes on to the next part, or ends after the last one.
    /// </summary>
    public void Next()
    {
        if (++_at < _steps.Count)
        {
            Show();
        }
        else
        {
            _tip.IsOpen = false;
            _open("Home");
        }
    }

    private void Show()
    {
        var step = _steps[_at];
        var tag = (string)step.Tag;
        _open(tag);
        _tip.Target = step;
        _tip.Title = step.Content as string ?? string.Empty;
        _tip.Subtitle = _localization.GetString($"Tour_{tag}");
        _tip.ActionButtonContent = _localization.GetString(_at == _steps.Count - 1 ? "Tour_End" : "Tour_Next");
        _tip.CloseButtonContent = _at == _steps.Count - 1 ? null : _localization.GetString("Tour_Stop");
        _tip.IsOpen = true;
    }
}
