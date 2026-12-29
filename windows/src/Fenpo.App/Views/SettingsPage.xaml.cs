using Fenpo.App.Controls;
using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;

namespace Fenpo.App.Views;

/// <summary>
/// Settings page.
/// </summary>
public sealed partial class SettingsPage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsPage"/> class.
    /// </summary>
    public SettingsPage()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        Rules = App.GetService<NotificationSettingsViewModel>();
        Commands = App.GetService<PcCommandsViewModel>();
        Sharing = App.GetService<SharingSettingsViewModel>();
        Layout = App.GetService<ArrangementViewModel>();
        InitializeComponent();

        RadioButton[] themes = [ThemeSystem, ThemeLight, ThemeDark];
        themes[ViewModel.ThemeIndex].IsChecked = true;
    }

    /// <summary>
    /// Scrolls to a setting and puts the focus on its control.
    /// </summary>
    /// <param name="label">The row's label.</param>
    public void Reveal(string label)
    {
        if (!IsLoaded)
        {
            Loaded += OnLoaded;
            return;
        }

        if (Find(this, label) is { } text)
        {
            text.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.3, AnimationDesired = false });

            // The row is the grid around the label and its hint.
            for (var parent = VisualTreeHelper.GetParent(text); parent is not null and not Page; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is Grid grid && FocusManager.FindFirstFocusableElement(grid) is Control control)
                {
                    control.Focus(FocusState.Keyboard);
                    Motion.Glow(grid);
                    break;
                }
            }
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            Reveal(label);
        }
    }

    // The picker's own button is at least 242 wide, more than a row beside its text has room for.
    private void OnQuietPickerSized(object sender, SizeChangedEventArgs e)
    {
        if (FindButton((DependencyObject)sender) is { } button)
        {
            button.MinWidth = 0;
        }

        static Button? FindButton(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);

                if ((child as Button ?? FindButton(child)) is { } found)
                {
                    return found;
                }
            }

            return null;
        }
    }

    private static TextBlock? Find(DependencyObject root, string text)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is TextBlock block && block.Text == text)
            {
                return block;
            }

            if (Find(child, text) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public SettingsViewModel ViewModel { get; }

    /// <summary>
    /// Gets the sharing section's view model.
    /// </summary>
    public SharingSettingsViewModel Sharing { get; }

    /// <summary>
    /// Gets the order of the menu and the home page's cards, and what is off.
    /// </summary>
    public ArrangementViewModel Layout { get; }

    /// <summary>
    /// Gets what the phone may start.
    /// </summary>
    public PcCommandsViewModel Commands { get; }

    /// <summary>
    /// Gets the notification rules and alerts.
    /// </summary>
    public NotificationSettingsViewModel Rules { get; }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
        Sharing.Dispose();
        Rules.Dispose();
        Layout.Dispose();
    }

    private void OnMoveUpClick(object sender, RoutedEventArgs e) => Move((Button)sender, up: true);

    private void OnMoveDownClick(object sender, RoutedEventArgs e) => Move((Button)sender, up: false);

    // The row is made anew at its new place; the focus follows it, so the keyboard can move it on.
    private void Move(Button button, bool up)
    {
        var row = (ArrangedRow)button.Tag;
        var list = Parent(button);
        Layout.Move(row, up);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (list?.ContainerFromItem(row) is { } place && Buttons(place).ToList() is [var upper, var lower])
            {
                var again = up ? upper : lower;
                (again.IsEnabled ? again : up ? lower : upper).Focus(FocusState.Programmatic);
            }
        });

        static ItemsControl? Parent(DependencyObject child)
        {
            for (var parent = VisualTreeHelper.GetParent(child); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is ItemsControl items)
                {
                    return items;
                }
            }

            return null;
        }

        static IEnumerable<Button> Buttons(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);

                foreach (var found in child is Button hit ? [hit] : Buttons(child))
                {
                    yield return found;
                }
            }
        }
    }

    private void OnTourClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().StartTour();

    private void OnPairClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().ShowPairing();

    private void OnConnectAppClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().ShowAppPairing();

    private void OnCheckClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().Navigate("Connection");

    private async void OnRepairClick(object sender, RoutedEventArgs e) => await PhoneDialogs.RepairAsync(this);

    private async void OnChoosePhoneClick(object sender, RoutedEventArgs e) => await PhoneDialogs.ChooseAsync(this);

    // "Active" is the phone in use, "Other" the second paired phone.
    private async void OnForgetClick(object sender, RoutedEventArgs e)
    {
        var status = App.GetService<Fenpo.Core.Devices.IPhoneStatusSource>();
        var kind = sender is FrameworkElement { Tag: "Other" }
            ? status.Active == Fenpo.Core.Devices.PhoneKind.Iphone ? Fenpo.Core.Devices.PhoneKind.Android : Fenpo.Core.Devices.PhoneKind.Iphone
            : status.Active;
        var localization = App.GetService<Services.LocalizationService>();

        if (await AskForgetAsync(PhoneStatusText.Name(status.StatusOf(kind), localization), kind))
        {
            // The iPhone's Bluetooth pairing goes too; the Android phone's is part of Fenpo's own record.
            if (kind == Fenpo.Core.Devices.PhoneKind.Iphone)
            {
                await App.GetService<Fenpo.Bluetooth.BluetoothHostedService>().ForgetIphoneAsync();
            }

            var channel = App.GetService<Services.PhoneChannel>();

            // Of several Android phones only the one in use goes; the next takes its place.
            await (kind == Fenpo.Core.Devices.PhoneKind.Android && channel.AndroidId is { } id ? channel.ForgetDeviceAsync(id) : channel.ForgetAsync(kind));
        }
    }

    private void OnUseMoreClick(object sender, RoutedEventArgs e) => ViewModel.UsePhone((PairedPhoneViewModel)((FrameworkElement)sender).Tag);

    private async void OnForgetMoreClick(object sender, RoutedEventArgs e)
    {
        var phone = (PairedPhoneViewModel)((FrameworkElement)sender).Tag;

        if (await AskForgetAsync(phone.Name, Fenpo.Core.Devices.PhoneKind.Android))
        {
            await ViewModel.ForgetPhoneAsync(phone);
        }
    }

    private async Task<bool> AskForgetAsync(string name, Fenpo.Core.Devices.PhoneKind kind)
    {
        var localization = App.GetService<Services.LocalizationService>();
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = localization.Format("Forget_Title", name),
            Content = localization.GetString(kind == Fenpo.Core.Devices.PhoneKind.Iphone ? "Forget_TextIphone" : "Forget_Text"),
            PrimaryButtonText = localization.GetString("Forget_Confirm"),
            CloseButtonText = localization.GetString("Forget_Cancel"),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ActualTheme,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async void OnChangeFolderClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.GetService<MainWindow>()));

        if (await picker.PickSingleFolderAsync() is { } folder)
        {
            ViewModel.SetIncomingFolder(folder.Path);
        }
    }

    private async void OnChangeBackupFolderClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.GetService<MainWindow>()));

        if (await picker.PickSingleFolderAsync() is { } folder)
        {
            ViewModel.SetBackupFolder(folder.Path);
        }
    }

    private async void OnAddCommandClick(object sender, RoutedEventArgs e)
    {
        var kind = (string)((FrameworkElement)sender).Tag;
        await EditCommandAsync(kind == "own" ? null : Commands.Ready(kind));
    }

    private async void OnEditCommandClick(object sender, RoutedEventArgs e) => await EditCommandAsync(((PcCommandItem)((FrameworkElement)sender).Tag).Entry);

    private void OnRemoveCommandClick(object sender, RoutedEventArgs e) => Commands.Remove((PcCommandItem)((FrameworkElement)sender).Tag);

    private async Task EditCommandAsync(Fenpo.Core.Commands.PcCommandEntry? entry) => await new PcCommandDialog(Commands, entry) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync();

    private async void OnAddSharedFolderClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.GetService<MainWindow>()));

        if (await picker.PickSingleFolderAsync() is { } folder)
        {
            Sharing.AddFolder(folder.Path);
        }
    }

    private void OnRemoveSharedFolderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SharedFolderItem folder })
        {
            Sharing.RemoveFolderCommand.Execute(folder);
        }
    }

    private void OnThemeChecked(object sender, RoutedEventArgs e) => ViewModel.ThemeIndex = ReferenceEquals(sender, ThemeLight) ? 1 : ReferenceEquals(sender, ThemeDark) ? 2 : 0;
}
