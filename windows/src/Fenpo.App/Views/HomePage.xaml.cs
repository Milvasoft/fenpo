using System.ComponentModel;
using Fenpo.App.ViewModels;
using Fenpo.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Fenpo.App.Views;

/// <summary>
/// The overview: the phone, what it does, and what the user does often.
/// </summary>
public sealed partial class HomePage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HomePage"/> class.
    /// </summary>
    public HomePage()
    {
        ViewModel = App.GetService<HomeViewModel>();
        Shortcuts = App.GetService<ShortcutsViewModel>();
        Clipboard = App.GetService<ClipboardViewModel>();
        Layout = App.GetService<ArrangementViewModel>();
        InitializeComponent();
        Arrange();
        ViewModel.PropertyChanged += OnViewModelChanged;
        Shortcuts.Control.PropertyChanged += OnControlChanged;
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public HomeViewModel ViewModel { get; }

    /// <summary>
    /// Gets the shortcuts and the phone's controls.
    /// </summary>
    public ShortcutsViewModel Shortcuts { get; }

    /// <summary>
    /// Gets what was copied.
    /// </summary>
    public ClipboardViewModel Clipboard { get; }

    /// <summary>
    /// Gets the order of the cards and shortcuts.
    /// </summary>
    public ArrangementViewModel Layout { get; }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.PropertyChanged -= OnViewModelChanged;
        Shortcuts.Control.PropertyChanged -= OnControlChanged;
        ViewModel.Dispose();
        Shortcuts.Dispose();
        Clipboard.Dispose();
        Layout.Dispose();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HomeViewModel.Arranged))
        {
            Arrange();
        }
    }

    // The card with the phone's settings comes and goes with the phone.
    private void OnControlChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ControlViewModel.HasPhoneSettings))
        {
            Arrange();
        }
    }

    // Each card goes to the column that is shorter so far; a card alone gets the width.
    private void Arrange()
    {
        var cards = Arrangement.Cards(ViewModel.Arranged).Where(card => card != HomeCard.PhoneControls || Shortcuts.Control.HasPhoneSettings).Select(card => card switch
        {
            HomeCard.Notifications => (NotificationsCard, 2),
            HomeCard.Media => (MediaCard, 1),
            HomeCard.Shortcuts => (ShortcutsCard, 4),
            HomeCard.PhoneControls => (PhoneControlsCard, 2),
            HomeCard.Clipboard => (ClipboardCard, 2),
            HomeCard.SendFiles => (SendFilesCard, 2),
            _ => (TransfersCard, 2),
        }).ToList();
        FirstCards.Children.Clear();
        OtherCards.Children.Clear();

        var (first, other) = (0, 0);

        foreach (var (card, height) in cards)
        {
            var left = first <= other;
            (left ? FirstCards : OtherCards).Children.Add(card);
            first += left ? height : 0;
            other += left ? 0 : height;
        }

        Grid.SetColumnSpan(FirstCards, cards.Count > 1 ? 1 : 2);

        SendFileAction.Visibility = ViewModel.Arranged.IsOn(AppPart.Files) ? Visibility.Visible : Visibility.Collapsed;
        CameraAction.Visibility = ViewModel.Arranged.IsOn(AppPart.Camera) ? Visibility.Visible : Visibility.Collapsed;
        var actions = ActionsGrid.Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible).ToList();
        ActionsGrid.ColumnDefinitions.Clear();

        for (var i = 0; i < actions.Count; i++)
        {
            ActionsGrid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(actions[i], i);
        }
    }

    private void OnSeeAllClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().Navigate("Notifications");

    private void OnFilesClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().Navigate("Files");

    private void OnSendFileClick(object sender, RoutedEventArgs e) => _ = App.GetService<MainWindow>().SendFilesAsync();

    private void OnMirrorClick(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowScreenMirror();

    private void OnClipboardClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().Navigate("Clipboard");

    private void OnControlClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().Navigate("Control");

    private void OnShortcutClick(object sender, RoutedEventArgs e)
    {
        var shortcut = ((ShortcutTile)((Button)sender).Tag).Id;

        if (!Shortcuts.Switch(shortcut))
        {
            _ = App.GetService<MainWindow>().OpenAsync(shortcut);
        }
    }

    private void OnFilesOver(object sender, DragEventArgs e)
    {
        if (ViewModel.CanSendFiles && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            DropGlow.Visibility = Visibility.Visible;
        }
    }

    private void OnFilesLeave(object sender, DragEventArgs e) => DropGlow.Visibility = Visibility.Collapsed;

    private async void OnFilesDropped(object sender, DragEventArgs e)
    {
        DropGlow.Visibility = Visibility.Collapsed;

        if (ViewModel.CanSendFiles && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            var items = await e.DataView.GetStorageItemsAsync();
            await ViewModel.SendAsync([.. items.OfType<StorageFile>().Select(f => f.Path)]);
        }
    }

    // "Use as camera": the Camera page with its preview started.
    private void OnCameraClick(object sender, RoutedEventArgs e)
    {
        App.GetService<MainWindow>().Navigate("Camera");
        _ = App.GetService<Services.CameraService>().StartCameraAsync("Fenpo");
    }

    private void OnCheckClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().Navigate("Connection");

    private void OnTourClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().StartTour();

    private void OnPairClick(object sender, RoutedEventArgs e) => App.GetService<MainWindow>().ShowPairing();
}
