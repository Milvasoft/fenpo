using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Controls;

/// <summary>
/// The paired phones and tablets, each with its state and battery. A click shows that one's details on the pages.
/// </summary>
public sealed partial class DeviceStrip : UserControl
{
    /// <summary>Identifies <see cref="Vertical"/>.</summary>
    public static readonly DependencyProperty VerticalProperty = DependencyProperty.Register(nameof(Vertical), typeof(bool), typeof(DeviceStrip), new PropertyMetadata(false, (sender, _) => ((DeviceStrip)sender).Arrange()));

    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceStrip"/> class.
    /// </summary>
    public DeviceStrip()
    {
        Devices = App.GetService<DevicesViewModel>();
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>
    /// Raised when the user picked a device or goes to add one.
    /// </summary>
    public event EventHandler? Picked;

    /// <summary>Gets the devices.</summary>
    public DevicesViewModel Devices { get; }

    /// <summary>
    /// Gets or sets a value indicating whether they stand one below the other.
    /// </summary>
    public bool Vertical
    {
        get => (bool)GetValue(VerticalProperty);
        set => SetValue(VerticalProperty, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether a device can be added below them. Set before it is shown.
    /// </summary>
    public bool CanAdd { get; set; }

    private void Arrange() => List.ItemsPanel = (ItemsPanelTemplate)Resources[Vertical ? "Stacked" : "SideBySide"];

    private void OnDeviceClick(object sender, RoutedEventArgs e)
    {
        Devices.Show((DeviceViewModel)((FrameworkElement)sender).Tag);
        Picked?.Invoke(this, EventArgs.Empty);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (AddButton is not null)
        {
            AutomationProperties.SetName(AddButton, App.GetService<LocalizationService>().GetString("Settings_AddDevice/Text"));
        }
    }

    private void OnAddPhoneClick(object sender, RoutedEventArgs e)
    {
        Picked?.Invoke(this, EventArgs.Empty);
        App.GetService<MainWindow>().ShowPairing();
    }

    private void OnAddComputerClick(object sender, RoutedEventArgs e)
    {
        Picked?.Invoke(this, EventArgs.Empty);
        App.GetService<MainWindow>().Navigate("Computers");
    }
}
