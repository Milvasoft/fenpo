using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One paired phone or tablet. It stays the same object while its details change, so the keyboard focus stays on it.
/// </summary>
/// <param name="id">Its id.</param>
/// <param name="linked">Whether it is the iPhone on the Bluetooth link.</param>
/// <param name="kind">Its kind.</param>
public sealed partial class DeviceViewModel(string id, bool linked, PhoneKind kind) : ObservableObject
{
    /// <summary>Gets its id.</summary>
    public string Id { get; } = id;

    /// <summary>Gets a value indicating whether it is the iPhone on the Bluetooth link.</summary>
    public bool Linked { get; } = linked;

    /// <summary>Gets its kind.</summary>
    public PhoneKind Kind { get; } = kind;

    /// <summary>Gets or sets its name.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets its state and battery ("Connected · 78%").</summary>
    [ObservableProperty]
    public partial string Detail { get; set; } = string.Empty;

    /// <summary>Gets or sets its model and state, for the settings.</summary>
    [ObservableProperty]
    public partial string About { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether it is connected.</summary>
    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    /// <summary>Gets or sets a value indicating whether the pages show its details.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    /// <summary>Gets or sets what a screen reader says.</summary>
    [ObservableProperty]
    public partial string Spoken { get; set; } = string.Empty;
}

/// <summary>
/// The paired phones and tablets. They all work at the same time; one of them is the one whose details the pages show.
/// </summary>
public sealed partial class DevicesViewModel : ObservableObject
{
    private readonly PhoneChannel _channel;
    private readonly ConnectionSwitch _connection;
    private readonly LocalizationService _localization;

    /// <summary>
    /// Initializes a new instance of the <see cref="DevicesViewModel"/> class. It lives as long as the app.
    /// </summary>
    /// <param name="channel">The phones.</param>
    /// <param name="connection">Whether the user wants to be connected.</param>
    /// <param name="localization">Strings.</param>
    public DevicesViewModel(PhoneChannel channel, ConnectionSwitch connection, LocalizationService localization)
    {
        _channel = channel;
        _connection = connection;
        _localization = localization;
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        _channel.Changed += (_, _) => dispatcher.Post(Apply);
        _channel.PhonesChanged += (_, _) => dispatcher.Post(Apply);
        _connection.Changed += (_, _) => dispatcher.Post(Apply);
        Apply();
    }

    /// <summary>Gets the devices.</summary>
    public ObservableCollection<DeviceViewModel> Items { get; } = [];

    /// <summary>Gets or sets a value indicating whether at least one is paired.</summary>
    [ObservableProperty]
    public partial bool HasAny { get; set; }

    /// <summary>Gets or sets a value indicating whether several are paired.</summary>
    [ObservableProperty]
    public partial bool HasMany { get; set; }

    /// <summary>Gets or sets a value indicating whether one of them is connected.</summary>
    [ObservableProperty]
    public partial bool AnyConnected { get; set; }

    /// <summary>Gets or sets the id of the one whose details the pages show.</summary>
    [ObservableProperty]
    public partial string? ShownId { get; set; }

    /// <summary>Gets or sets the names of the connected ones.</summary>
    [ObservableProperty]
    public partial string ConnectedNames { get; set; } = string.Empty;

    /// <summary>Gets or sets how many of them are connected, in words.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = string.Empty;

    /// <summary>
    /// Shows a device's details on the pages.
    /// </summary>
    /// <param name="device">The device.</param>
    public void Show(DeviceViewModel device) => _channel.Show(device.Id);

    private void Apply()
    {
        var phones = _channel.Phones;

        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!phones.Any(p => Is(Items[i], p)))
            {
                Items.RemoveAt(i);
            }
        }

        for (var i = 0; i < phones.Count; i++)
        {
            var phone = phones[i];
            var at = Items.ToList().FindIndex(d => Is(d, phone));

            if (at < 0)
            {
                Items.Insert(i, new DeviceViewModel(phone.Id, phone.Linked, phone.Kind));
            }
            else if (at != i)
            {
                Items.Move(at, i);
            }

            Fill(Items[i], phone);
        }

        var connected = Items.Count(d => d.IsConnected);
        HasAny = Items.Count > 0;
        HasMany = Items.Count > 1;
        AnyConnected = connected > 0;
        ConnectedNames = string.Join(", ", Items.Where(d => d.IsConnected).Select(d => d.Name));
        ShownId = Items.FirstOrDefault(d => d.IsShown)?.Id;
        Summary = _localization.Format("Devices_Summary", connected, Items.Count);
    }

    private static bool Is(DeviceViewModel device, KnownPhone phone) => device.Id == phone.Id && device.Linked == phone.Linked && device.Kind == phone.Kind;

    private void Fill(DeviceViewModel device, KnownPhone phone)
    {
        var state = PhoneStatusText.State(phone.Status, _localization, _connection.IsOff);
        device.Name = PhoneStatusText.Name(phone.Status, _localization);
        device.IsConnected = !_connection.IsOff && phone.Status.State == PhoneConnectionState.Connected;
        device.Detail = device.IsConnected && phone.Status.BatteryPercent is not null ? $"{state} · {PhoneStatusText.Battery(phone.Status, _localization)}" : state;
        device.About = phone.Status.ModelName is { } model ? _localization.Format("Settings_DeviceModelState", model, state) : state;
        device.IsShown = phone.Shown;
        device.Spoken = $"{device.Name}, {device.Detail}";
    }
}
