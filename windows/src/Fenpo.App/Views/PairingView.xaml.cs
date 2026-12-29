using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Views;

/// <summary>
/// The pairing wizard, shown over the main window's content.
/// </summary>
public sealed partial class PairingView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PairingView"/> class.
    /// </summary>
    /// <param name="viewModel">View model.</param>
    public PairingView(PairingViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ProblemList.Fix = ViewModel.FixAsync;
        PairCodeButton.IsChecked = true;
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public PairingViewModel ViewModel { get; }

    private void OnCodeChecked(object sender, RoutedEventArgs e) => ViewModel.ShowsStore = ReferenceEquals(sender, StoreCodeButton);

    private async void OnRepairClick(object sender, RoutedEventArgs e) => await PhoneDialogs.RepairAsync(this);

    private async void OnChoosePhoneClick(object sender, RoutedEventArgs e) => await PhoneDialogs.ChooseAsync(this);

    private void OnCheckClick(object sender, RoutedEventArgs e)
    {
        ViewModel.LaterCommand.Execute(null);
        App.GetService<MainWindow>().Navigate("Connection");
    }
}
