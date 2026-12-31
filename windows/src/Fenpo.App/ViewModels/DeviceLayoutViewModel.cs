using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Controls;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Input;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// Where the user's devices stand around this PC's screens, for the picture of them and the list under it.
/// </summary>
public sealed partial class DeviceLayoutViewModel : ObservableObject, IDisposable
{
    private readonly DeviceLayoutService _layout;
    private readonly PhonePointerService _phone;
    private readonly PeerInputService _pcs;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _look;

    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceLayoutViewModel"/> class.
    /// </summary>
    /// <param name="layout">The layout.</param>
    /// <param name="phone">The mouse on phones.</param>
    /// <param name="pcs">The mouse on other PCs.</param>
    /// <param name="localization">Strings.</param>
    public DeviceLayoutViewModel(DeviceLayoutService layout, PhonePointerService phone, PeerInputService pcs, LocalizationService localization)
    {
        _layout = layout;
        _phone = phone;
        _pcs = pcs;
        _localization = localization;
        _layout.Changed += OnChanged;
        _phone.Changed += OnChanged;
        _pcs.Changed += OnChanged;

        // The user may move the screens in Windows' settings while this is open.
        _look = _dispatcher.CreateTimer();
        _look.Interval = TimeSpan.FromSeconds(2);
        _look.OnTick(_layout.LookAtScreens);
        _look.Start();
        Follow();
    }

    /// <summary>
    /// Raised when the picture has to be drawn again.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Gets the devices.</summary>
    public ObservableCollection<LayoutRow> Rows { get; } = [];

    /// <summary>Gets the layout.</summary>
    public LayoutNow Now => _layout.Now;

    /// <summary>Gets or sets a value indicating whether there is a device to put somewhere.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasRows { get; set; }

    /// <summary>Gets a value indicating whether there is none.</summary>
    public bool IsEmpty => !HasRows;

    /// <summary>Gets or sets a value indicating whether an iPhone is paired.</summary>
    [ObservableProperty]
    public partial bool HasIphone { get; set; }

    /// <summary>
    /// Gets where the mouse would leave this PC in a layout.
    /// </summary>
    /// <param name="layout">The layout.</param>
    /// <returns>The layout with its ways out.</returns>
    public LayoutNow Look(DeviceLayout layout) => _layout.Look(layout);

    /// <summary>
    /// Saves a layout the user made.
    /// </summary>
    /// <param name="layout">The layout.</param>
    public void Save(DeviceLayout layout) => _layout.Save(layout);

    /// <summary>
    /// Takes a device's place away.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    public void Remove(string deviceId) => _layout.Remove(deviceId);

    /// <summary>
    /// Says where a device stands.
    /// </summary>
    /// <param name="layout">The layout.</param>
    /// <param name="deviceId">The device.</param>
    /// <returns>For example "Right of screen 3, lower part".</returns>
    public string PlaceOf(DeviceLayout layout, string deviceId)
    {
        if (layout.Against(deviceId) is not { } at)
        {
            return _localization.GetString("Layout_NotPlaced");
        }

        var place = at.Screen >= 0
            ? _localization.Format($"Layout_Screen_{at.Side}", at.Screen + 1)
            : _localization.Format($"Layout_Device_{at.Side}", Rows.FirstOrDefault(r => r.DeviceId == at.Host)?.Name ?? string.Empty);
        var upright = at.Side is ScreenSide.Left or ScreenSide.Right;
        return at.Part == 0 ? place : _localization.Format((upright, at.Part) switch
        {
            (true, < 0) => "Layout_Upper",
            (true, _) => "Layout_Lower",
            (_, < 0) => "Layout_LeftPart",
            _ => "Layout_RightPart",
        }, place);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _look.Stop();
        _layout.Changed -= OnChanged;
        _phone.Changed -= OnChanged;
        _pcs.Changed -= OnChanged;
    }

    [RelayCommand]
    private Task GoAsync(LayoutRow row) => row.Kind == PlacedKind.Pc ? _pcs.GoAsync(row.DeviceId) : _phone.GoAsync(row.DeviceId);

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Follow);

    private void Follow()
    {
        var devices = _layout.Devices;
        var now = _layout.Now;

        foreach (var gone in Rows.Where(row => devices.All(d => d.Id != row.DeviceId)).ToList())
        {
            Rows.Remove(gone);
        }

        foreach (var device in devices)
        {
            if (Rows.All(r => r.DeviceId != device.Id))
            {
                Rows.Add(new LayoutRow(device.Id, _layout, _localization));
            }
        }

        // The names first: a device's place may be told by another's name.
        foreach (var device in devices)
        {
            Rows.First(r => r.DeviceId == device.Id).Follow(device);
        }

        var busy = _phone.Active || _pcs.With is not null;

        foreach (var device in devices)
        {
            var there = device.Name.Length > 0 && (device.Kind == PlacedKind.Pc ? _pcs.With : _phone.With) == device.Name;
            var place = PlaceOf(now.Layout, device.Id);
            var row = Rows.First(r => r.DeviceId == device.Id);
            row.State = there ? _localization.GetString("Peers_MouseIsThere")
                : device.Placed && device.Problem != LayoutProblem.None ? $"{place}. {_localization.GetString($"Layout_{device.Problem}")}"
                : place;
            row.CanGo = !busy && now.ToPhones.Concat(now.ToPcs).Any(e => e.To == device.Id);
        }

        HasRows = Rows.Count > 0;
        HasIphone = _layout.HasIphone;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// A device in the list under the picture.
/// </summary>
/// <param name="deviceId">Its id.</param>
/// <param name="layout">The layout.</param>
/// <param name="localization">Strings.</param>
public sealed partial class LayoutRow(string deviceId, DeviceLayoutService layout, LocalizationService localization) : ObservableObject
{
    private readonly DeviceLayoutService _layout = layout;
    private readonly LocalizationService _localization = localization;

    // Set while the row follows what is saved, so that this is not taken for the user's hand.
    private bool _following;

    /// <summary>Gets its id.</summary>
    public string DeviceId { get; } = deviceId;

    /// <summary>Gets or sets what it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph), nameof(Tone), nameof(KindName))]
    public partial PlacedKind Kind { get; set; }

    /// <summary>Gets or sets its name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlacedName), nameof(GoName))]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets where it is, and why the mouse does not go there.</summary>
    [ObservableProperty]
    public partial string State { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether it has a place.</summary>
    [ObservableProperty]
    public partial bool Placed { get; set; }

    /// <summary>Gets or sets a value indicating whether the mouse can go there now.</summary>
    [ObservableProperty]
    public partial bool CanGo { get; set; }

    /// <summary>Gets its icon.</summary>
    public string Glyph => Kind switch
    {
        PlacedKind.Pc => "\uE7F8",
        PlacedKind.Tablet => "\uE70A",
        _ => "\uE8EA",
    };

    /// <summary>Gets the colour of its icon.</summary>
    public IconTone Tone => Kind switch
    {
        PlacedKind.Pc => IconTone.Dusk,
        PlacedKind.Tablet => IconTone.Sky,
        _ => IconTone.Bloom,
    };

    /// <summary>Gets what it is, in words.</summary>
    public string KindName => _localization.GetString($"Layout_{Kind}");

    /// <summary>Gets what the switch does, for a screen reader.</summary>
    public string PlacedName => _localization.Format("Layout_On", Name);

    /// <summary>Gets what the button does, for a screen reader.</summary>
    public string GoName => _localization.Format("Layout_GoTo", Name);

    /// <summary>
    /// Shows a device as it is.
    /// </summary>
    /// <param name="device">The device.</param>
    public void Follow(LayoutDevice device)
    {
        _following = true;
        Kind = device.Kind;
        Name = device.Name;
        Placed = device.Placed;
        _following = false;
    }

    partial void OnPlacedChanged(bool value)
    {
        if (_following)
        {
            return;
        }

        if (value)
        {
            _layout.Place(DeviceId, ScreenSide.Right);
        }
        else
        {
            _layout.Remove(DeviceId);
        }
    }
}
