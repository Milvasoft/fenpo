using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Fenpo.App.Views;

/// <summary>
/// The connection check: reached from the settings and from the home page while the phone is not connected.
/// </summary>
public sealed partial class ConnectionPage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectionPage"/> class.
    /// </summary>
    public ConnectionPage()
    {
        ViewModel = App.GetService<ConnectionCheckViewModel>();
        InitializeComponent();
        CheckList.Fix = ViewModel.FixAsync;
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public ConnectionCheckViewModel ViewModel { get; }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
    }
}
