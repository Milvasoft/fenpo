using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.Transport;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Views;

/// <summary>
/// Pairing with the Fenpo iPhone app through the QR code, shown over the main window's content.
/// </summary>
public sealed partial class AppPairingView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AppPairingView"/> class.
    /// </summary>
    /// <param name="viewModel">View model.</param>
    public AppPairingView(AppPairingViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.ApprovalRequested += OnApprovalRequested;
        Unloaded += (sender, e) => ViewModel.ApprovalRequested -= OnApprovalRequested;
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public AppPairingViewModel ViewModel { get; }

    // The user sees the phone's name and decides; a dialog that cannot be shown refuses the phone.
    private async void OnApprovalRequested(object? sender, PairingApproval approval)
    {
        var allowed = false;

        try
        {
            var localization = App.GetService<LocalizationService>();
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = localization.Format("PairApprove_Title", approval.DeviceName),
                Content = localization.GetString("PairApprove_Text"),
                PrimaryButtonText = localization.GetString("PairApprove_Allow"),
                CloseButtonText = localization.GetString("PairApprove_Deny"),
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = ActualTheme,
            };

            // When the time to answer runs out the phone is told so; a question left on the screen would answer nothing.
            _ = approval.Decision.ContinueWith(_ => DispatcherQueue.TryEnqueue(dialog.Hide), TaskScheduler.Default);
            allowed = await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // Another dialog is open or the window is gone: the phone is refused.
        }

        approval.Decide(allowed);
    }
}
