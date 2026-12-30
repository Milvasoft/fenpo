using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Fenpo.App.Views;

/// <summary>
/// Calls page.
/// </summary>
public sealed partial class CallsPage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CallsPage"/> class.
    /// </summary>
    public CallsPage()
    {
        ViewModel = App.GetService<CallsViewModel>();
        InitializeComponent();
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public CallsViewModel ViewModel { get; }

    private void OnNumberChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            sender.ItemsSource = ViewModel.Suggest(sender.Text);
        }
    }

    // Choosing a person only fills in the number; Enter or the button sends it.
    private void OnNumberSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is null)
        {
            _ = ViewModel.DialAsync(args.QueryText);
        }
    }

    private void OnKeyPressed(object? sender, char key) => ViewModel.Press(key);

    // Where the phone is paired, and where it is removed to pair it afresh.
    private void OnBluetoothClick(object sender, RoutedEventArgs e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));

    private void OnCallClick(object sender, RoutedEventArgs e) => _ = ViewModel.DialAsync(NumberBox.Text);

    private void OnCallBackClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CallRowViewModel { Number: { } number } row })
        {
            _ = ViewModel.DialAsync(number, row.Name == number ? string.Empty : row.Name);
        }
    }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
    }
}
