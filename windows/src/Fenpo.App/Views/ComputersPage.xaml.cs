using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.Transport.Peers;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using VirtualKey = Windows.System.VirtualKey;

namespace Fenpo.App.Views;

/// <summary>
/// The user's other PCs: one mouse for all, a shared clipboard and their screens in a window here.
/// </summary>
public sealed partial class ComputersPage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ComputersPage"/> class.
    /// </summary>
    public ComputersPage()
    {
        ViewModel = App.GetService<ComputersViewModel>();
        InitializeComponent();
        ViewModel.PairingBegan += OnPairingBegan;
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public ComputersViewModel ViewModel { get; }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.PairingBegan -= OnPairingBegan;
        ViewModel.Dispose();
    }

    private static T Of<T>(object sender) => (T)((FrameworkElement)sender).Tag;

    private static string Text(string key) => App.GetService<LocalizationService>().GetString(key);

    private void OnLeftClick(object sender, RoutedEventArgs e) => ViewModel.Move(Of<PeerPlace>(sender), left: true);

    private void OnRightClick(object sender, RoutedEventArgs e) => ViewModel.Move(Of<PeerPlace>(sender), left: false);

    private void OnPairClick(object sender, RoutedEventArgs e) => _ = ViewModel.PairWithAsync(Of<NearbyPc>(sender));

    private void OnShowClick(object sender, RoutedEventArgs e)
    {
        var pc = Of<PeerRowViewModel>(sender);
        ((App)Application.Current).ShowPeerScreen(pc.DeviceId, pc.Name);
    }

    private void OnAddressKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && ViewModel.PairCommand.CanExecute(null))
        {
            e.Handled = true;
            ViewModel.PairCommand.Execute(null);
        }
    }

    private async void OnForgetClick(object sender, RoutedEventArgs e)
    {
        var pc = Of<PeerRowViewModel>(sender);
        var dialog = Dialog(App.GetService<LocalizationService>().Format("Peers_ForgetTitle", pc.Name), Text("Peers_ForgetText"), Text("Peers_ForgetConfirm"), Text("Forget_Cancel"));

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.ForgetAsync(pc);
        }
    }

    // Six digits here and there. When the other side ends it first, the question goes away.
    private async void OnPairingBegan(object? sender, PcPairing pairing)
    {
        var digits = new TextBlock
        {
            Text = $"{pairing.Code[..3]} {pairing.Code[3..]}",
            FontSize = 44,
            FontWeight = FontWeights.SemiBold,
            CharacterSpacing = 60,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        AutomationProperties.SetName(digits, string.Join(' ', pairing.Code.ToCharArray()));
        var content = new StackPanel { Spacing = 16 };
        content.Children.Add(new TextBlock { Text = App.GetService<LocalizationService>().Format("Peers_CompareText", pairing.Name), TextWrapping = TextWrapping.Wrap });
        content.Children.Add(digits);
        var dialog = Dialog(App.GetService<LocalizationService>().Format("Peers_CompareTitle", pairing.Name), content, Text("Peers_Same"), Text("Peers_NotSame"));
        _ = pairing.End.ContinueWith(_ => DispatcherQueue.Post(dialog.Hide), TaskScheduler.Default);

        try
        {
            var answer = await dialog.ShowAsync();

            // Gone because the other side ended it: nothing to answer any more.
            pairing.Decide(answer == ContentDialogResult.Primary);
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Another question is open.
            pairing.Decide(false);
        }
    }

    private ContentDialog Dialog(string title, object content, string primary, string close) => new()
    {
        XamlRoot = XamlRoot,
        RequestedTheme = ActualTheme,
        Title = title,
        Content = content,
        PrimaryButtonText = primary,
        CloseButtonText = close,
        DefaultButton = ContentDialogButton.Close,
    };
}
