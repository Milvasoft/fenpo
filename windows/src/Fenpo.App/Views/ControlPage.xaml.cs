using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.Core.Settings;
using Microsoft.UI.Xaml;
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
        Layout.ViewModel.Dispose();
        ViewModel.Dispose();
    }

    private static string Text(string key) => App.GetService<LocalizationService>().GetString(key);

    // Something of somebody else comes onto the PC: the user reads what, from whom and how large it is, and decides.
    private async void OnPadDriverClick(object sender, RoutedEventArgs e)
    {
        if (await AskAsync(Text("Setup_PadTitle"), About(DriverPackage.Controller, "Setup_PadText"), Text("Setup_Confirm")))
        {
            await TellAsync(await ViewModel.SetUpPadAsync());
        }
    }

    private async void OnOwnScreenClick(object sender, RoutedEventArgs e)
    {
        var agreed = ViewModel.HasOwnScreen
            ? await AskAsync(Text("Setup_ScreenRemoveTitle"), Text("Setup_ScreenRemoveText"), Text("Setup_ScreenRemoveConfirm"))
            : await AskAsync(Text("Setup_ScreenTitle"), About(DriverPackage.Screen, "Setup_ScreenText"), Text("Setup_Confirm"));

        if (agreed)
        {
            await TellAsync(await ViewModel.SetUpOwnScreenAsync());
        }
    }

    private async void OnSystemClick(object sender, RoutedEventArgs e)
    {
        var agreed = ViewModel.RemovesSystem
            ? await AskAsync(Text("Setup_SystemRemoveTitle"), Text("Setup_SystemRemoveText"), Text("Setup_ScreenRemoveConfirm"))
            : await AskAsync(Text("Setup_SystemTitle"), Text("Setup_SystemText"), ViewModel.SystemAction);

        if (agreed)
        {
            await TellAsync(await ViewModel.SetUpSystemAsync());
        }
    }

    private async void OnPickReceiverClick(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker { FileTypeFilter = { ".exe" } };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.GetService<MainWindow>()));

        if (await picker.PickSingleFileAsync() is { } file && !ViewModel.UseReceiver(file.Path))
        {
            await TellAsync(Text("Control_IphoneWrong"));
        }
    }

    private async void OnPadKeysClick(object sender, RoutedEventArgs e)
    {
        await new PadKeysDialog(App.GetService<ISettingsStore>()) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync();
    }

    private static string About(DriverPackage driver, string text)
    {
        var localization = App.GetService<LocalizationService>();
        return localization.Format(text, driver.Name, driver.Publisher, driver.Address.Host, FilesViewModel.Size((ulong)driver.Size, localization));
    }

    private async Task<bool> AskAsync(string title, string text, string confirm) => await new ContentDialog
    {
        XamlRoot = XamlRoot,
        RequestedTheme = ActualTheme,
        Title = title,
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        PrimaryButtonText = confirm,
        CloseButtonText = Text("Forget_Cancel"),
        DefaultButton = ContentDialogButton.Close,
    }.ShowAsync() == ContentDialogResult.Primary;

    private async Task TellAsync(string text)
    {
        if (text.Length > 0 && XamlRoot is not null)
        {
            await new ContentDialog { XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, CloseButtonText = Text("Sync_ProblemClose") }.ShowAsync();
        }
    }
}
