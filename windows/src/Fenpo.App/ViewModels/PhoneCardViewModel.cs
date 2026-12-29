using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// The phone at the top of the menu: its name, whether it is connected and its battery, on every page.
/// </summary>
public sealed partial class PhoneCardViewModel : ObservableObject
{
    private readonly LocalizationService _localization;
    private readonly ConnectionSwitch _connection;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneCardViewModel"/> class. It lives as long as the window.
    /// </summary>
    /// <param name="status">Phone status.</param>
    /// <param name="localization">Strings.</param>
    /// <param name="connection">Whether the user wants to be connected.</param>
    public PhoneCardViewModel(IPhoneStatusSource status, LocalizationService localization, ConnectionSwitch connection)
    {
        _connection = connection;
        _localization = localization;
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        status.Changed += (_, current) => dispatcher.Post(() => Apply(current));
        connection.Changed += (_, _) => dispatcher.Post(() => Apply(status.Current));
        Apply(status.Current);
    }

    /// <summary>Gets or sets the phone's name.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the connection caption ("Bağlı").</summary>
    [ObservableProperty]
    public partial string State { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the phone is connected (the dot is green).</summary>
    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    /// <summary>Gets or sets the battery level ("%78"), or empty when unknown.</summary>
    [ObservableProperty]
    public partial string Battery { get; set; } = string.Empty;

    /// <summary>Gets or sets what a screen reader says about the card.</summary>
    [ObservableProperty]
    public partial string Spoken { get; set; } = string.Empty;

    private void Apply(PhoneStatus status)
    {
        Name = PhoneStatusText.Name(status, _localization);
        State = PhoneStatusText.State(status, _localization, _connection.IsOff);
        IsConnected = status.State == PhoneConnectionState.Connected;
        Battery = IsConnected && status.BatteryPercent is not null ? PhoneStatusText.Battery(status, _localization) : string.Empty;
        Spoken = string.Join(", ", new[] { Name, State, Battery }.Where(part => part.Length > 0));
    }
}
