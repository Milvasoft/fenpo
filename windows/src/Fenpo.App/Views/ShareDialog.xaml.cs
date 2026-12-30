using Fenpo.App.Helpers;
using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Views;

/// <summary>
/// Shares files by QR code with a device that has no Fenpo. The files can be reached only while this window is open.
/// </summary>
public sealed partial class ShareDialog : ContentDialog
{
    // A window that was left open does not share for ever.
    private static readonly TimeSpan _longest = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Initializes a new instance of the <see cref="ShareDialog"/> class.
    /// </summary>
    /// <param name="files">What to offer at first.</param>
    public ShareDialog(IReadOnlyList<string> files)
    {
        ViewModel = App.GetService<ShareViewModel>();
        InitializeComponent();
        var end = DispatcherQueue.CreateTimer();
        end.Interval = _longest;
        end.IsRepeating = false;
        end.OnTick(Hide);
        Opened += (sender, args) =>
        {
            end.Start();
            _ = ViewModel.StartAsync(files);
        };
        Closed += (sender, args) =>
        {
            end.Stop();
            _ = ViewModel.StopAsync();
        };
    }

    /// <summary>
    /// Gets what is shared.
    /// </summary>
    public ShareViewModel ViewModel { get; }

    private async void OnAddClick(object sender, RoutedEventArgs e) => ViewModel.Add(await FilesPage.PickFilesAsync());
}
