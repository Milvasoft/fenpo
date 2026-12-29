using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Fenpo.App.Views;

/// <summary>
/// Sound, screen and mouse between the PC and the phone, and the phone's own settings.
/// </summary>
public sealed partial class ControlPage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ControlPage"/> class.
    /// </summary>
    public ControlPage()
    {
        ViewModel = App.GetService<ControlViewModel>();
        InitializeComponent();
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public ControlViewModel ViewModel { get; }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
    }
}
