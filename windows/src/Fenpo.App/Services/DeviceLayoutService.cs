using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Input;
using Fenpo.Core.Peers;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Fenpo.Transport.Peers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Why the mouse does not go to a device now.
/// </summary>
public enum LayoutProblem
{
    /// <summary>It does, or the device has no place.</summary>
    None,

    /// <summary>It is not connected.</summary>
    Away,

    /// <summary>The phone's app is too old for it, or its accessibility service is off.</summary>
    PhoneTakesNone,

    /// <summary>The other PC's user does not allow it.</summary>
    PcTakesNone,

    /// <summary>It only knows the left and right side, and it lies above or below.</summary>
    OldSides,
}

/// <summary>
/// A device that can be put beside the PC's screens.
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Placed">Whether it has a place.</param>
/// <param name="Problem">Why the mouse does not go there now.</param>
public sealed record LayoutDevice(string Id, string Name, PlacedKind Kind, bool Placed, LayoutProblem Problem);

/// <summary>
/// The layout with where the mouse leaves this PC now.
/// </summary>
/// <param name="Layout">The devices around the screens.</param>
/// <param name="ToPhones">Parts of the edges that lead to phones and tablets.</param>
/// <param name="ToPcs">Parts that lead to other PCs.</param>
public sealed record LayoutNow(DeviceLayout Layout, IReadOnlyList<ScreenExit> ToPhones, IReadOnlyList<ScreenExit> ToPcs);

/// <summary>
/// Where the user's phones, tablets and other PCs stand around this PC's screens (DECISIONS #99). Keeps it in the
/// settings, fits it to the screens there are, and tells which part of which edge leads where.
/// </summary>
/// <param name="channel">Phones and tablets.</param>
/// <param name="pcs">Paired PCs.</param>
/// <param name="link">Connections to them.</param>
/// <param name="settings">Settings.</param>
/// <param name="identity">What this PC says about itself.</param>
/// <param name="logger">Logger.</param>
public sealed class DeviceLayoutService(PhoneChannel channel, PairedPcs pcs, PeerLink link, ISettingsStore settings, PcIdentity identity, ILogger<DeviceLayoutService> logger) : IHostedService
{
    private const long _lookEvery = 5000;
    private const long _lookAtMost = 250;

    private readonly PhoneChannel _channel = channel;
    private readonly PairedPcs _pcs = pcs;
    private readonly PeerLink _link = link;
    private readonly ISettingsStore _settings = settings;
    private readonly PcIdentity _identity = identity;
    private readonly ILogger<DeviceLayoutService> _logger = logger;
    private readonly Lock _lock = new();
    private volatile LayoutNow _now = new(DeviceLayout.Of(identity.DeviceId, [], []), [], []);
    private long _looked;

    /// <summary>
    /// Raised when a place, a screen or a device changed, on any thread.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the layout.
    /// </summary>
    public LayoutNow Now => _now;

    /// <summary>
    /// Gets this PC's id.
    /// </summary>
    public string Me => _identity.DeviceId;

    /// <summary>
    /// Gets the devices the mouse can go to, with a place or without one. iPhones let no app do this.
    /// </summary>
    public IReadOnlyList<LayoutDevice> Devices => [.. Known(_settings.Current).Select(d => new LayoutDevice(d.Id, d.Name, d.Kind, _now.Layout.Find(d.Id) is not null, ProblemOf(d.Id, d.Kind)))];

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.Changed += OnChanged;
        _channel.PhonesChanged += OnChanged;
        _pcs.Changed += OnChanged;
        _link.Changed += OnChanged;
        _settings.Changed += OnSettingsChanged;
        Refresh();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _channel.Changed -= OnChanged;
        _channel.PhonesChanged -= OnChanged;
        _pcs.Changed -= OnChanged;
        _link.Changed -= OnChanged;
        _settings.Changed -= OnSettingsChanged;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Gets a value indicating whether an iPhone is paired, which cannot be among them.
    /// </summary>
    public bool HasIphone => _settings.Current.IsOn(AppPart.Control) && _channel.Phones.Any(p => p.Kind != PhoneKind.Android);

    /// <summary>
    /// Follows the pointer: when it is somewhere no screen is known to be, or after a while, the screens are looked at
    /// again. Never on the caller's thread, which is the one of Windows' hooks.
    /// </summary>
    /// <param name="x">Where it goes.</param>
    /// <param name="y">Height.</param>
    public void Follow(int x, int y)
    {
        var since = Environment.TickCount64 - Interlocked.Read(ref _looked);

        if (since > _lookEvery || (since > _lookAtMost && !_now.Layout.Screens.Any(s => s.Contains(x, y))))
        {
            Interlocked.Exchange(ref _looked, Environment.TickCount64);
            _ = Task.Run(LookAtScreens);
        }
    }

    /// <summary>
    /// Looks whether the screens are still where they were.
    /// </summary>
    public void LookAtScreens()
    {
        if (!Screens().SequenceEqual(_now.Layout.Screens))
        {
            Refresh();
        }
    }

    /// <summary>
    /// Gets where the mouse would leave this PC in a layout, such as one the user is still dragging.
    /// </summary>
    /// <param name="layout">The layout.</param>
    /// <returns>The layout with its ways out.</returns>
    public LayoutNow Look(DeviceLayout layout)
    {
        var exits = layout.ExitsOf(Me, (id, side) => IsPc(id) ? PcTakes(id, side) : PhoneTakes(id, side));
        return new LayoutNow(layout, [.. exits.Where(e => !IsPc(e.To))], [.. exits.Where(e => IsPc(e.To))]);

        bool IsPc(string id) => layout.Find(id)?.Kind == PlacedKind.Pc;
    }

    /// <summary>
    /// Saves a layout the user made.
    /// </summary>
    /// <param name="layout">The layout.</param>
    public void Save(DeviceLayout layout)
    {
        // What is not shown now, because its feature is off, keeps its place.
        var paired = _channel.Phones.Select(p => p.Id).Concat(_pcs.All.Select(p => p.DeviceId)).ToHashSet();
        var shown = Known(_settings.Current).Select(d => d.Id).ToHashSet();
        _settings.Update(s => s with
        {
            DeviceLayout = [.. layout.Places, .. (s.DeviceLayout ?? []).Where(p => paired.Contains(p.DeviceId) && !shown.Contains(p.DeviceId))],
        });
    }

    /// <summary>
    /// Gives a device a place in the middle of a side.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="side">Side.</param>
    public void Place(string deviceId, ScreenSide side)
    {
        // A device that was paired a moment ago has to be known first.
        Refresh();

        if (Known(_settings.Current).FirstOrDefault(d => d.Id == deviceId) is { Id: not null } device)
        {
            Save(_now.Layout.PutBeside(deviceId, device.Kind, side));
        }
    }

    /// <summary>
    /// Takes a device's place away; the mouse does not go there any more.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    public void Remove(string deviceId) => Save(_now.Layout.Without(deviceId));

    /// <summary>
    /// Gets where the mouse goes over from another PC.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    /// <returns>Parts of its sides, those back to this PC among them.</returns>
    public IReadOnlyList<ScreenExit> ExitsOf(string deviceId) => _now.Layout.ExitsOf(deviceId, PcTakes);

    private static IReadOnlyList<ScreenArea> Screens() => [.. Monitors.All().Select(m => m.Area)];

    private static bool Sideways(ScreenSide side) => side is ScreenSide.Left or ScreenSide.Right;

    private bool PhoneTakes(string deviceId, ScreenSide side) => _channel.Supports(deviceId, Capability.PhoneInput) && (Sideways(side) || _channel.Supports(deviceId, Capability.InputEdges));

    private bool PcTakes(string deviceId, ScreenSide side) => _link.IsConnected(deviceId) && _link.GrantedBy(deviceId).Input && (Sideways(side) || _link.Supports(deviceId, Capability.InputEdges));

    private LayoutProblem ProblemOf(string deviceId, PlacedKind kind)
    {
        var now = _now;
        var (here, takes, sides) = kind == PlacedKind.Pc
            ? (_link.IsConnected(deviceId), _link.GrantedBy(deviceId).Input, _link.Supports(deviceId, Capability.InputEdges))
            : (_channel.IsPresent(deviceId), _channel.Supports(deviceId, Capability.PhoneInput), _channel.Supports(deviceId, Capability.InputEdges));

        return !here ? LayoutProblem.Away
            : !takes ? kind == PlacedKind.Pc ? LayoutProblem.PcTakesNone : LayoutProblem.PhoneTakesNone
            : !sides && now.Layout.SidesOf(deviceId) is { Count: > 0 } at && !at.Any(Sideways) ? LayoutProblem.OldSides
            : LayoutProblem.None;
    }

    private IEnumerable<(string Id, string Name, PlacedKind Kind)> Known(AppSettings settings)
    {
        var kinds = (settings.DeviceLayout ?? []).DistinctBy(p => p.DeviceId).ToDictionary(p => p.DeviceId, p => p.Kind);
        var phones = settings.IsOn(AppPart.Control)
            ? _channel.Phones.Where(p => p.Kind == PhoneKind.Android).Select(p => (p.Id, p.Status.Name is { Length: > 0 } name ? name : _channel.NameOf(p.Id), KindOf(p.Id)))
            : [];
        var others = settings.IsOn(AppPart.Computers) ? _pcs.All.Select(p => (p.DeviceId, p.Name, PlacedKind.Pc)) : [];
        return phones.Concat(others);

        PlacedKind KindOf(string id) => _channel.IsTablet(id) is { } tablet ? tablet ? PlacedKind.Tablet : PlacedKind.Phone : kinds.GetValueOrDefault(id, PlacedKind.Phone);
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private void OnSettingsChanged(object? sender, AppSettings settings) => Refresh();

    private void Refresh()
    {
        var screens = Screens();

        if (screens.Count > 0 && _settings.Current.DeviceLayout is null)
        {
            TakeOver(screens);
        }

        lock (_lock)
        {
            var settings = _settings.Current;
            var known = Known(settings).ToDictionary(d => d.Id, d => d.Kind);
            var places = (settings.DeviceLayout ?? []).Where(p => known.ContainsKey(p.DeviceId)).Select(p => p with { Kind = known[p.DeviceId] });
            _now = Look(DeviceLayout.Of(Me, screens, [.. places]));
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Before there was a layout, the phone had a side and the PCs a row.
    private void TakeOver(IReadOnlyList<ScreenArea> screens)
    {
        var before = _settings.Current;
        var phones = _channel.Phones.Where(p => p.Kind == PhoneKind.Android).OrderByDescending(p => p.Shown).Select(p => (p.Id, _channel.IsTablet(p.Id) == true ? PlacedKind.Tablet : PlacedKind.Phone)).ToList();
        var paired = _pcs.All.Select(p => p.DeviceId).ToHashSet();
        var layout = DeviceLayout.FromBefore(Me, screens, before.PhoneSide, phones, [.. before.PcRow.Where(id => id == Me || paired.Contains(id))]);
        _settings.Update(s => s.DeviceLayout is null ? s with { DeviceLayout = layout.Places, PhoneSide = ScreenSide.None, PcRow = [] } : s);
        _logger.LogInformation("The phone's side and the row of PCs became a layout with {Count} devices", layout.Devices.Count);
    }
}
