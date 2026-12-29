using System.ComponentModel;
using Fenpo.App.ViewModels;
using Fenpo.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Fenpo.App.Views;

/// <summary>
/// "My iPhone" page.
/// </summary>
public sealed partial class HomePage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HomePage"/> class.
    /// </summary>
    public HomePage()
    {
        ViewModel = App.GetService<HomeViewModel>();
        InitializeComponent();
        Arrange();
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public HomeViewModel ViewModel { get; }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.PropertyChanged -= OnViewModelChanged;
        ViewModel.Dispose();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HomeViewModel.Arranged))
        {
            Arrange();
        }
    }

    // The user's first card is the wide one on the left, the others stand on the right; a card alone gets the width.
    private void Arrange()
    {
        var cards = Arrangement.Cards(ViewModel.Arranged).Select(card => card switch
        {
            HomeCard.Notifications => NotificationsCard,
            HomeCard.Media => MediaCard,
            _ => TransfersCard,
        }).ToList();
        FirstCards.Children.Clear();
        OtherCards.Children.Clear();

        for (var i = 0; i < cards.Count; i++)
        {
            (i == 0 ? FirstCards : OtherCards).Children.Add(cards[i]);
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
