using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Fenpo.App.Views;

/// <summary>
/// What Fenpo did in the last weeks.
/// </summary>
public sealed partial class ActivityPage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ActivityPage"/> class.
    /// </summary>
    public ActivityPage()
    {
        ViewModel = App.GetService<ActivityViewModel>();
        InitializeComponent();
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public ActivityViewModel ViewModel { get; }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
    }
}
