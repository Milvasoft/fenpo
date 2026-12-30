using System.Collections.Concurrent;
using Fenpo.Bluetooth.AppChannel;
using Fenpo.Bluetooth.Status;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Fenpo.Transport;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// A message from Fenpo on the phone and the channel it came on.
/// </summary>
/// <param name="Device">Phone.</param>
/// <param name="Envelope">Message.</param>
/// <param name="OverWifi">True for the Wi‑Fi control connection, false for the BLE channel.</param>
/// <param name="WifiSession">The Wi‑Fi session it came on, to answer on; null over BLE.</param>
public sealed record ChannelMessage(PairedAppDevice Device, Envelope Envelope, bool OverWifi, object? WifiSession = null);

/// <summary>
/// Fenpo on the phone over both channels as one: the Wi‑Fi control connection (④) and the BLE channel (③). Messages go
/// to the phone in use (<see cref="IPhoneStatusSource.Active"/>), over Wi‑Fi while it is up and over Bluetooth
/// otherwise; what it offered in Hello decides which features are on. Messages from either phone are passed on. Keeps
/// each phone's status up to date: app and Wi‑Fi connected, the OS version, and for an Android phone (no Bluetooth
/// link of its own) the name, model and battery from DeviceState.
/// </summary>
public sealed class PhoneChannel(
    ControlServer wifi,
    FenpoGattServer ble,
    PhoneStatusTracker status,
    IPairedAppDevices devices,
    LanWatcher network,
    ISettingsStore settings,
    ILogger<PhoneChannel> logger) : IHostedService
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Envelope, TaskCompletionSource<Envelope?>> _requests = new(ReferenceEqualityComparer.Instance);

    // How long the PC waits for a phone it asked to come to Wi‑Fi (protocol/README.md, "Wi‑Fi on demand").
    private static readonly TimeSpan WifiWait = TimeSpan.FromSeconds(10);
    private TaskCompletionSource? _wifiWaiter;
    private readonly ControlServer _wifi = wifi;
    private readonly FenpoGattServer _ble = ble;
    private readonly PhoneStatusTracker _status = status;
    private readonly IPairedAppDevices _devices = devices;
    private readonly LanWatcher _network = network;
    private readonly ISettingsStore _settings = settings;

    // The Android phone in use; the others stay paired and connected, but only their files are taken.
    private volatile string? _android;

    // While one Android phone takes the place of another nothing is in use: features see one leave and the other come.
    private volatile bool _switching;
    private readonly ILogger<PhoneChannel> _logger = logger;
    private readonly ConcurrentDictionary<string, Hello> _wifiHellos = new();
    private readonly ConcurrentDictionary<string, Hello> _bleHellos = new();
    private readonly ConcurrentDictionary<string, PairedAppDevice> _connected = new();

    // Held while the three above change together: a phone's old session may close while its new one opens.
    private readonly Lock _channels = new();

    /// <summary>
    /// Raised from a background thread for every message the channels do not answer themselves.
    /// </summary>
    public event EventHandler<ChannelMessage>? MessageReceived;

    /// <summary>
    /// Raised when the phone connects, leaves or a channel comes or goes.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised with the PC's signal as the Android phone measures it on the BLE link (proximity lock).
    /// </summary>
    public event EventHandler<int>? AndroidRssi;

    /// <summary>
    /// Raised after a phone's Hello on either channel (a notification snapshot follows on that channel).
    /// </summary>
    public event EventHandler<ChannelMessage>? HelloReceived;

    /// <summary>
    /// Gets the phone Fenpo talks to: the phone in use, when Fenpo on it is connected.
    /// </summary>
    public PairedAppDevice? Phone => InUse(_status.Active);

    /// <summary>
    /// Gets a value indicating whether Fenpo on a phone like the one in use was connected to this PC once, so it can come
    /// again.
    /// </summary>
    public bool KnowsPhone => _devices.All.Any(d => d.Platform == (_status.Active == PhoneKind.Android ? DevicePlatform.Android : DevicePlatform.Ios));

    /// <summary>
    /// Gets a value indicating whether the phone is on either channel.
    /// </summary>
    public bool IsConnected => Phone is { } phone && (_wifiHellos.ContainsKey(phone.DeviceId) || _bleHellos.ContainsKey(phone.DeviceId));

    /// <summary>
    /// Gets a value indicating whether the phone is connected over Wi‑Fi (needed for files and large items).
    /// </summary>
    public bool WifiConnected => Phone is { } phone && _wifiHellos.ContainsKey(phone.DeviceId);

    /// <summary>
    /// Gets the phone's platform, or unspecified when it is not connected.
    /// </summary>
    public DevicePlatform Platform => Phone is { } phone && HelloOf(phone.DeviceId) is { } hello ? hello.Platform : DevicePlatform.Unspecified;

    /// <summary>
    /// Gets a value indicating whether the connected phone offered a feature in its Hello.
    /// </summary>
    /// <param name="capability">Feature.</param>
    /// <returns>True when both sides have it.</returns>
    public bool Supports(Capability capability) => Phone is { } phone && HelloOf(phone.DeviceId) is { } hello && hello.Capabilities.Contains(capability);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _wifi.HelloReceived += (sender, e) => OnHello(e.Device, e.Hello, overWifi: true);
        _wifi.SessionChanged += (sender, e) =>
        {
            if (e.Connected)
            {
                OnWifiMoved(e.Device);
            }
            else
            {
                OnLeft(e.Device, overWifi: true);
            }
        };
        _wifi.MessageReceived += (sender, e) => OnMessage(new ChannelMessage(e.Device, e.Envelope, OverWifi: true, e.Session));
        _wifi.Paired += (sender, e) => OnPaired(e.Device);

        // Only the phone in use may open a camera or screen stream (FNP-WIN-05).
        _wifi.MediaStreamAllowed = device => Phone?.DeviceId == device.DeviceId;
        _status.ActiveChanged += (sender, kind) => Changed?.Invoke(this, EventArgs.Empty);
        _ble.HelloReceived += (sender, e) => OnHello(e.Device, e.Hello, overWifi: false);
        _ble.SessionClosed += (sender, device) => OnLeft(device, overWifi: false);
        _ble.MessageReceived += (sender, e) => OnMessage(new ChannelMessage(e.Device, e.Envelope, OverWifi: false));
        _network.Changed += OnNetworkChanged;

        // An Android phone is paired as long as its record is; the iPhone is paired in Windows Bluetooth settings.
        var androids = _devices.All.Where(d => d.Platform == DevicePlatform.Android).ToList();

        if ((androids.FirstOrDefault(d => d.DeviceId == _settings.Current.AndroidInUse) ?? androids.LastOrDefault()) is { } android)
        {
            _android = android.DeviceId;
            Show(android);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _network.Changed -= OnNetworkChanged;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends a message to the phone, over Wi‑Fi when it is up and over Bluetooth otherwise.
    /// </summary>
    /// <param name="envelope">Message; version and id are filled in.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when the phone is not connected or the message does not fit the Bluetooth channel.</returns>
    public async Task<bool> SendAsync(Envelope envelope, CancellationToken cancellationToken = default)
    {
        if (Phone is not { } phone)
        {
            return false;
        }

        if (await SendToAsync(phone.DeviceId, envelope, cancellationToken))
        {
            return true;
        }

        // Too large for Bluetooth while the phone sleeps in the background: wake its Wi‑Fi and send there.
        return await EnsureWifiAsync(envelope.BodyCase.ToString(), cancellationToken) && await _wifi.SendAsync(phone.DeviceId, envelope, cancellationToken);
    }

    /// <summary>
    /// Makes sure the phone in use is on Wi‑Fi. When only Bluetooth is up (the phone's app is in the background), the
    /// phone is asked over Bluetooth to open its Wi‑Fi connection (WifiWanted) and the PC waits a few seconds for it.
    /// </summary>
    /// <param name="reason">What needs Wi‑Fi, for the log and the phone's log.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when the phone is on Wi‑Fi.</returns>
    public async Task<bool> EnsureWifiAsync(string reason, CancellationToken cancellationToken = default)
    {
        if (Phone is not { } phone)
        {
            return false;
        }

        // A Wi‑Fi connection that stopped answering is not one the phone can be reached on: it is asked to come again.
        if ((WifiConnected && _wifi.IsAnswering(phone.DeviceId)) || !_bleHellos.ContainsKey(phone.DeviceId))
        {
            return WifiConnected;
        }

        var created = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiter = Interlocked.CompareExchange(ref _wifiWaiter, created, null) ?? created;

        if (!_ble.Send(phone.DeviceId, new Envelope { WifiWanted = new WifiWanted { Reason = reason } }))
        {
            return WifiConnected;
        }

        _logger.LogInformation("Asked {Phone} to come to Wi-Fi for {Reason}", phone.Name, reason);

        try
        {
            if (!WifiConnected || !_wifi.IsAnswering(phone.DeviceId))
            {
                await waiter.Task.WaitAsync(WifiWait, cancellationToken);
            }
        }
        catch (TimeoutException)
        {
            _logger.LogInformation("{Phone} did not come to Wi-Fi within {Seconds} s", phone.Name, WifiWait.TotalSeconds);
        }

        return WifiConnected;
    }

    /// <summary>
    /// Gets a value indicating whether Fenpo on a phone of <paramref name="kind"/> is on the Bluetooth channel, in use
    /// or not. Unlike the Wi‑Fi connection, that channel only reaches as far as Bluetooth does (proximity lock).
    /// </summary>
    /// <param name="kind">Which phone.</param>
    /// <returns>True while its Bluetooth channel is up.</returns>
    public bool OnBluetooth(PhoneKind kind) => _bleHellos.Values.Any(hello => KindOf(hello) == kind);

    /// <summary>
    /// Gets a value indicating whether Fenpo on an Android phone is connected, in use or not.
    /// </summary>
    public bool AndroidConnected => InUse(PhoneKind.Android) is not null;

    /// <summary>
    /// Sends a message to the Android phone, in use or not (its notifications and player answer to it).
    /// </summary>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when it is not connected.</returns>
    public async Task<bool> SendToAndroidAsync(Envelope envelope, CancellationToken cancellationToken = default)
    {
        if (_connected.Values.FirstOrDefault(d => KindOf(HelloOf(d.DeviceId)) == PhoneKind.Android) is not { } phone)
        {
            return false;
        }

        return await SendToAsync(phone.DeviceId, envelope, cancellationToken);
    }

    /// <summary>
    /// Gets a value indicating whether a connected phone, in use or not, offered a feature in its Hello.
    /// </summary>
    /// <param name="capability">Feature.</param>
    /// <returns>True when one did.</returns>
    public bool AnyOffers(Capability capability) => _connected.Values.Any(d => HelloOf(d.DeviceId) is { } hello && hello.Capabilities.Contains(capability));

    /// <summary>
    /// Sends a message to every connected phone, in use or not, that offered a feature in its Hello (the PC's player
    /// goes to both phones).
    /// </summary>
    /// <param name="capability">Feature the phone must have offered.</param>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when no such phone took it.</returns>
    public async Task<bool> SendToEveryAsync(Capability capability, Envelope envelope, CancellationToken cancellationToken = default)
    {
        var sent = false;

        foreach (var phone in _connected.Values.Where(d => HelloOf(d.DeviceId) is { } hello && hello.Capabilities.Contains(capability)).ToList())
        {
            var copy = envelope.Clone();
            sent |= await SendToAsync(phone.DeviceId, copy, cancellationToken);
        }

        return sent;
    }

    /// <summary>
    /// Forgets the paired Android phone: its record goes, its connections close and it shows as not paired. Pairing
    /// again takes the QR code.
    /// </summary>
    /// <returns>A task that completes when done.</returns>
    public Task ForgetAndroidAsync() => ForgetAsync(PhoneKind.Android);

    /// <summary>
    /// Removes one phone's Fenpo pairing, so that its reinstalled app can pair again. The iPhone's Bluetooth pairing stays.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>A task that completes when the phone is removed.</returns>
    public async Task ForgetDeviceAsync(string deviceId)
    {
        if (_devices.All.FirstOrDefault(d => d.DeviceId == deviceId) is not { } device)
        {
            return;
        }

        var kind = device.Platform == DevicePlatform.Android ? PhoneKind.Android : PhoneKind.Iphone;

        if (_devices.All.Count(d => d.Platform == device.Platform) == 1)
        {
            await ForgetAsync(kind);
            return;
        }

        await RemoveAsync(device);

        // Another one takes the place of the phone that was in use.
        if (device.DeviceId == _android && _devices.All.LastOrDefault(d => d.Platform == DevicePlatform.Android) is { } next)
        {
            UseAndroid(next.DeviceId);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gets the id of the Android phone in use, connected or not.
    /// </summary>
    public string? AndroidId => _android;

    /// <summary>
    /// Gets the paired Android phones that are not in use.
    /// </summary>
    public IReadOnlyList<PairedAppDevice> OtherAndroids => [.. _devices.All.Where(d => d.Platform == DevicePlatform.Android && d.DeviceId != _android)];

    /// <summary>
    /// Gets a value indicating whether Fenpo on a phone is connected, in use or not.
    /// </summary>
    /// <param name="deviceId">The phone.</param>
    /// <returns>True when connected.</returns>
    public bool IsPresent(string deviceId) => IsOnAnyChannel(deviceId);

    /// <summary>
    /// Gets a value indicating whether a phone is not an Android phone put aside for another one.
    /// </summary>
    /// <param name="device">The phone.</param>
    /// <returns>True when its notifications count.</returns>
    public bool Counts(PairedAppDevice device) => !_switching && (KindOf(HelloOf(device.DeviceId)) is not { } kind || IsInUse(device.DeviceId, kind));

    /// <summary>
    /// Uses another of the paired Android phones from now on. The one before stays paired.
    /// </summary>
    /// <param name="deviceId">The phone.</param>
    public void UseAndroid(string deviceId)
    {
        if (deviceId == _android || _devices.All.FirstOrDefault(d => d.DeviceId == deviceId && d.Platform == DevicePlatform.Android) is not { } device)
        {
            return;
        }

        _logger.LogInformation("{Phone} is the Android phone in use now", device.Name);
        _switching = true;

        try
        {
            DropRequests(all: true);
            _status.Update(PhoneKind.Android, s => PhoneStatus.Unknown with { Name = device.Name, HasAppPhone = true, State = PhoneConnectionState.Disconnected });
            Changed?.Invoke(this, EventArgs.Empty);
            _android = deviceId;
            _settings.Update(s => s with { AndroidInUse = deviceId });
        }
        finally
        {
            _switching = false;
        }

        if (_bleHellos.TryGetValue(deviceId, out var ble))
        {
            OnHello(device, ble, overWifi: false);
        }

        if (_wifiHellos.TryGetValue(deviceId, out var wifi))
        {
            OnHello(device, wifi, overWifi: true);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gets what Fenpo on a phone announced, whether or not the phone is the one in use.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <returns>Its capabilities; empty while it is not connected.</returns>
    public IReadOnlyCollection<Capability> Offered(PhoneKind kind) => (InUse(kind) is { } phone ? HelloOf(phone.DeviceId) : null)?.Capabilities ?? (IReadOnlyCollection<Capability>)[];

    /// <summary>
    /// Gets how long a phone took to answer over Wi‑Fi the last time it was asked.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <returns>The time, or null when it is not on Wi‑Fi or was not asked.</returns>
    public TimeSpan? RoundTrip(PhoneKind kind) => InUse(kind) is { } phone ? _wifi.RoundTrip(phone.DeviceId) : null;

    /// <summary>
    /// Asks every phone on Wi‑Fi for an answer, so <see cref="RoundTrip"/> is current.
    /// </summary>
    public void Ask() => _wifi.PingAll();

    /// <summary>
    /// Forgets Fenpo on the phone of <paramref name="kind"/>: its pairing record and its connections. Bluetooth pairings
    /// are removed by the caller.
    /// </summary>
    /// <param name="kind">Which phone.</param>
    /// <returns>A task that completes when its connections are closed.</returns>
    public async Task ForgetAsync(PhoneKind kind)
    {
        var platform = kind == PhoneKind.Android ? DevicePlatform.Android : DevicePlatform.Ios;

        foreach (var device in _devices.All.Where(d => d.Platform == platform || KindOf(HelloOf(d.DeviceId)) == kind).ToList())
        {
            await RemoveAsync(device);
        }

        if (kind == PhoneKind.Android)
        {
            _android = null;
        }

        _status.Update(kind, s => kind == PhoneKind.Android ? PhoneStatus.Unknown : s with { AppConnected = false, HasAppPhone = false });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Sends a message over Wi‑Fi only (file transfers), asking a phone in the background to come to Wi‑Fi first.
    /// </summary>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when the phone is not connected over Wi‑Fi.</returns>
    public async Task<bool> SendOverWifiAsync(Envelope envelope, CancellationToken cancellationToken = default)
    {
        return await EnsureWifiAsync(envelope.BodyCase.ToString(), cancellationToken) && Phone is { } phone && await _wifi.SendAsync(phone.DeviceId, envelope, cancellationToken);
    }

    /// <summary>
    /// Gets how long a stream of a phone whose connection broke is waited for.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>The time; zero for a phone that does not open it again.</returns>
    public TimeSpan StreamsGoOn(string deviceId) => _wifi.StreamsGoOn(deviceId);

    /// <summary>
    /// Gets a value indicating whether a phone, in use or not, is on Wi‑Fi.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True while it is.</returns>
    public bool IsOnWifi(string deviceId) => _wifiHellos.ContainsKey(deviceId);

    /// <summary>
    /// Sends a message over Wi‑Fi to a certain phone: a transfer is reported to the phone it came from, also when the
    /// other one is in use.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when that phone is not on Wi‑Fi.</returns>
    public Task<bool> SendOverWifiToAsync(string deviceId, Envelope envelope, CancellationToken cancellationToken = default) => Phone?.DeviceId == deviceId ? SendOverWifiAsync(envelope, cancellationToken) : _wifi.SendAsync(deviceId, envelope, cancellationToken);

    /// <summary>
    /// Sends a message to every phone that is on Wi‑Fi now, without asking one to come there.
    /// </summary>
    /// <param name="envelope">Message.</param>
    /// <returns>A task that completes when it was sent.</returns>
    public async Task SendOverWifiIfUpAsync(Envelope envelope) => await SendOverWifiIfUpAsync(null, envelope);

    /// <summary>
    /// Sends over Wi‑Fi to every phone that is on it now and offers something.
    /// </summary>
    /// <param name="capability">What it has to offer; null for any phone.</param>
    /// <param name="envelope">Message.</param>
    /// <returns>A task.</returns>
    public async Task SendOverWifiIfUpAsync(Capability? capability, Envelope envelope)
    {
        foreach (var deviceId in _wifiHellos.Where(h => capability is not { } needed || h.Value.Capabilities.Contains(needed)).Select(h => h.Key))
        {
            await _wifi.SendAsync(deviceId, envelope.Clone());
        }
    }

    /// <summary>
    /// Answers a request on the channel it came on, so the phone can match <c>reply_to</c>; the other channel if that
    /// one is gone.
    /// </summary>
    /// <param name="request">Request.</param>
    /// <param name="reply">Answer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when the phone could not be reached.</returns>
    public async Task<bool> ReplyAsync(ChannelMessage request, Envelope reply, CancellationToken cancellationToken = default)
    {
        reply.ReplyTo = request.Envelope.Id;
        var deviceId = request.Device.DeviceId;

        if (request.OverWifi)
        {
            var answered = request.WifiSession is { } session ? await _wifi.ReplyAsync(session, reply, cancellationToken) : await _wifi.SendAsync(deviceId, reply, cancellationToken);
            return answered || _ble.Send(deviceId, reply);
        }

        return _ble.Send(deviceId, reply) || await _wifi.SendAsync(deviceId, reply, cancellationToken);
    }

    // Over Wi‑Fi first. While the phone owes an answer there, writing would still succeed and the message be lost, so
    // Bluetooth goes first until it answered or its session is closed.
    internal async Task<bool> SendToAsync(string deviceId, Envelope envelope, CancellationToken cancellationToken = default)
    {
        if (!_wifiHellos.ContainsKey(deviceId))
        {
            return _ble.Send(deviceId, envelope);
        }

        if (!_wifi.IsAnswering(deviceId) && _ble.Send(deviceId, envelope))
        {
            return true;
        }

        return await _wifi.SendAsync(deviceId, envelope, cancellationToken) || _ble.Send(deviceId, envelope);
    }

    private async Task RemoveAsync(PairedAppDevice device)
    {
        _logger.LogInformation("Forgetting {Phone}", device.Name);
        _devices.Remove(device.DeviceId);
        await _wifi.DisconnectAsync(device.DeviceId);
        _ble.Forget(device.DeviceId);
        _connected.TryRemove(device.DeviceId, out _);
        _wifiHellos.TryRemove(device.DeviceId, out _);
        _bleHellos.TryRemove(device.DeviceId, out _);
    }

    private static bool IsExtension(Hello hello) => hello.SessionRole is SessionRole.Share or SessionRole.Files or SessionRole.Broadcast;

    private static PhoneKind? KindOf(Hello? hello) => hello?.Platform switch
    {
        DevicePlatform.Ios => PhoneKind.Iphone,
        DevicePlatform.Android => PhoneKind.Android,
        _ => null,
    };

    private Hello? HelloOf(string deviceId) => _wifiHellos.TryGetValue(deviceId, out var wifi) ? wifi : _bleHellos.TryGetValue(deviceId, out var ble) ? ble : null;

    private void OnPaired(PairedAppDevice device)
    {
        if (device.Platform != DevicePlatform.Android)
        {
            return;
        }

        // The phone the user just paired is the one they want to use.
        if (_android is not null && _android != device.DeviceId)
        {
            UseAndroid(device.DeviceId);
            return;
        }

        _android = device.DeviceId;
        Show(device);
    }

    private void Show(PairedAppDevice device)
    {
        _status.Update(PhoneKind.Android, s => s with
        {
            HasAppPhone = true,
            Name = device.Name,
            State = s.State == PhoneConnectionState.NotPaired ? PhoneConnectionState.Disconnected : s.State,
        });
    }

    // The phone's messages go to another of its Wi‑Fi sessions now. Status, addresses and the player went out with that
    // session's Hello, so only the state is confirmed; telling Hello again would restart the notification snapshot.
    private void OnWifiMoved(PairedAppDevice device)
    {
        if (!_wifiHellos.TryGetValue(device.DeviceId, out var hello) || KindOf(hello) is not { } kind || !IsInUse(device.DeviceId, kind))
        {
            return;
        }

        // It came back with the session it had, perhaps because it was asked to.
        if (_wifi.IsAnswering(device.DeviceId))
        {
            Interlocked.Exchange(ref _wifiWaiter, null)?.TrySetResult();
        }

        _status.Update(kind, s => s with { AppConnected = IsOnAnyChannel(device.DeviceId), WifiConnected = _wifiHellos.ContainsKey(device.DeviceId), OverVpn = _wifi.IsOverVpn(device.DeviceId) });
    }

    private void OnHello(PairedAppDevice device, Hello hello, bool overWifi)
    {
        // An extension's session comes next to the app's: what the app offered stays what the phone offers.
        var besideTheApp = false;

        lock (_channels)
        {
            var hellos = overWifi ? _wifiHellos : _bleHellos;
            besideTheApp = IsExtension(hello) && hellos.TryGetValue(device.DeviceId, out var before) && !IsExtension(before);

            if (!besideTheApp)
            {
                hellos[device.DeviceId] = hello;
            }

            _connected[device.DeviceId] = device;
        }

        // An extension cannot take what the app is wanted for.
        if (overWifi && !IsExtension(hello))
        {
            Interlocked.Exchange(ref _wifiWaiter, null)?.TrySetResult();
        }

        if (besideTheApp)
        {
            _logger.LogInformation("An extension of Fenpo on {Phone} opened a session ({Role})", device.Name, hello.SessionRole);
            return;
        }

        // Questions go to the phone in use only.
        if (overWifi && Phone?.DeviceId == device.DeviceId)
        {
            DropRequests();
        }

        _logger.LogInformation("{Phone} offers {Capabilities} over {Channel}", device.Name, string.Join(", ", hello.Capabilities), overWifi ? "Wi-Fi" : "Bluetooth");

        // Records from before platforms were kept learn theirs here.
        if (device.Platform != hello.Platform && hello.Platform != DevicePlatform.Unspecified)
        {
            _devices.Save(device with { Platform = hello.Platform });
        }

        if (hello.Platform == DevicePlatform.Android)
        {
            _android ??= device.DeviceId;
        }

        if (KindOf(hello) is { } kind && IsInUse(device.DeviceId, kind))
        {
            var android = kind == PhoneKind.Android;
            _status.Update(kind, s => s with
            {
                AppConnected = true,
                HasAppPhone = true,
                WifiConnected = _wifiHellos.ContainsKey(device.DeviceId), OverVpn = _wifi.IsOverVpn(device.DeviceId),
                OsVersion = string.IsNullOrEmpty(hello.OsVersion) ? s.OsVersion : hello.OsVersion,

                // An Android phone has no Bluetooth link of its own here: Fenpo on it is the connection.
                Name = android ? device.Name : s.Name,
                State = android ? PhoneConnectionState.Connected : s.State,
                ModelIdentifier = android && !string.IsNullOrEmpty(hello.Model) ? hello.Model : s.ModelIdentifier,
            });
        }

        // The phone keeps these and tries Wi‑Fi again right away, which helps after the PC's address changed.
        if (!overWifi)
        {
            _ = SendAddressesAsync(device, overWifi: false);
        }

        HelloReceived?.Invoke(this, new ChannelMessage(device, new Envelope { Hello = hello }, overWifi));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnLeft(PairedAppDevice device, bool overWifi)
    {
        Hello? hello;
        bool connected;

        lock (_channels)
        {
            // The last session closed while the phone opened a new one: its Hello is either here already and must stay,
            // or comes after this.
            if (overWifi && _wifi.IsConnected(device.DeviceId))
            {
                return;
            }

            (overWifi ? _wifiHellos : _bleHellos).TryRemove(device.DeviceId, out hello);
            connected = IsOnAnyChannel(device.DeviceId);

            if (!connected)
            {
                _connected.TryRemove(device.DeviceId, out _);
            }
        }

        var kind = KindOf(hello ?? HelloOf(device.DeviceId)) ?? (device.Platform == DevicePlatform.Android ? PhoneKind.Android : PhoneKind.Iphone);

        _logger.LogInformation("Fenpo on {Phone} left the {Channel} channel; still connected: {Connected}", device.Name, overWifi ? "Wi-Fi" : "Bluetooth", connected);

        if (!IsInUse(device.DeviceId, kind))
        {
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        // Read again inside the update: a Hello handled meanwhile on another thread must not be undone.
        _status.Update(kind, s => s with
        {
            AppConnected = IsOnAnyChannel(device.DeviceId),
            WifiConnected = _wifiHellos.ContainsKey(device.DeviceId), OverVpn = _wifi.IsOverVpn(device.DeviceId),
            State = kind == PhoneKind.Android && !IsOnAnyChannel(device.DeviceId) ? PhoneConnectionState.Disconnected : s.State,

            // Focus is known only while Fenpo on the phone is connected; without it the PC is not kept quiet.
            FocusActive = connected && s.FocusActive,
        });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The kind's phone in use while it is connected.
    private PairedAppDevice? InUse(PhoneKind kind) => _switching ? null : _connected.Values.FirstOrDefault(d => KindOf(HelloOf(d.DeviceId)) == kind && IsInUse(d.DeviceId, kind));

    private bool IsInUse(string deviceId, PhoneKind kind) => kind != PhoneKind.Android || _android is null || _android == deviceId;

    private bool IsOnAnyChannel(string deviceId) => _wifiHellos.ContainsKey(deviceId) || _bleHellos.ContainsKey(deviceId);

    /// <summary>
    /// Sends a request over Wi‑Fi and waits for the first message that answers it (its <c>reply_to</c>).
    /// </summary>
    /// <param name="request">Request.</param>
    /// <param name="timeout">How long to wait for the answer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The answer, or null when it could not be sent or none came in time.</returns>
    public async Task<Envelope?> RequestOverWifiAsync(Envelope request, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        // Waiting before sending: the id is set while the message is written, and the answer may come at once.
        var answer = new TaskCompletionSource<Envelope?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests[request] = answer;

        try
        {
            if (!await SendOverWifiAsync(request, cancellationToken))
            {
                return null;
            }

            return await answer.Task.WaitAsync(timeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            _requests.TryRemove(request, out _);
        }
    }

    // Ids start again with each session: what was asked in the one before could take an answer that belongs to a new
    // request. What is still being sent has no id yet and goes out on the new session.
    private void DropRequests(bool all = false)
    {
        foreach (var request in _requests.Keys.Where(r => all || r.Id != 0))
        {
            if (_requests.TryRemove(request, out var answer))
            {
                answer.TrySetResult(null);
            }
        }
    }

    private void OnMessage(ChannelMessage message)
    {
        // Input into the PC, actions on it (keyboard and pointer, clipboard, URLs, commands) and its screen and sound come only from the phone in use.
        // Every paired phone keeps its bond and session, so without this check a phone the user no longer uses could
        // still drive the PC (FNP-WIN-05).
        if (message.Envelope.BodyCase is Envelope.BodyOneofCase.PcInput or Envelope.BodyOneofCase.ClipboardRequest or Envelope.BodyOneofCase.Clipboard or Envelope.BodyOneofCase.OpenUrl or Envelope.BodyOneofCase.RunPcCommand
                or Envelope.BodyOneofCase.PcSoundRequest or Envelope.BodyOneofCase.PcScreenStart or Envelope.BodyOneofCase.PcScreenStop or Envelope.BodyOneofCase.PcLoadRequest or Envelope.BodyOneofCase.PhoneInputState
                or Envelope.BodyOneofCase.PadOpen or Envelope.BodyOneofCase.PadState or Envelope.BodyOneofCase.PadClose or Envelope.BodyOneofCase.PhoneMicStatus
            && Phone?.DeviceId != message.Device.DeviceId)
        {
            _logger.LogWarning("{Phone} is not the phone in use: {Kind} ignored", message.Device.Name, message.Envelope.BodyCase);
            return;
        }

        // Another Android phone of the user may bring files and notes; its notifications, messages and state would mix
        // with those of the phone in use.
        if (message.Envelope.BodyCase is not (Envelope.BodyOneofCase.TransferOffer or Envelope.BodyOneofCase.TransferAccept or Envelope.BodyOneofCase.TransferProgress or Envelope.BodyOneofCase.TransferCancel or Envelope.BodyOneofCase.TransferPause or Envelope.BodyOneofCase.Notes)
            && KindOf(HelloOf(message.Device.DeviceId)) is { } from && !IsInUse(message.Device.DeviceId, from))
        {
            return;
        }

        if (message.Envelope.ReplyTo != 0 && _requests.Keys.FirstOrDefault(r => r.Id == message.Envelope.ReplyTo) is { } request && _requests.TryRemove(request, out var answer))
        {
            answer.TrySetResult(message.Envelope);
        }

        // The phone offers something else than before, for example its pointer once accessibility is on.
        if (message.Envelope.BodyCase == Envelope.BodyOneofCase.Hello)
        {
            OnOfferChanged(message);
            return;
        }

        if (message.Envelope.BodyCase == Envelope.BodyOneofCase.DeviceState)
        {
            OnDeviceState(message);
            return;
        }

        MessageReceived?.Invoke(this, message);
    }

    // Not a new session: nothing starts over, only what the phone offers and its name change. An extension says nothing new.
    private void OnOfferChanged(ChannelMessage message)
    {
        var hello = message.Envelope.Hello;

        lock (_channels)
        {
            var hellos = message.OverWifi ? _wifiHellos : _bleHellos;

            if (IsExtension(hello) || !hellos.TryGetValue(message.Device.DeviceId, out var before) || before.Platform != hello.Platform)
            {
                return;
            }

            hellos[message.Device.DeviceId] = hello;
        }

        _logger.LogInformation("{Phone} offers {Capabilities} now", message.Device.Name, string.Join(", ", hello.Capabilities));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnDeviceState(ChannelMessage message)
    {
        var state = message.Envelope.DeviceState;

        if (KindOf(HelloOf(message.Device.DeviceId)) is not { } kind)
        {
            return;
        }

        // The iPhone's battery comes from its Battery Service on the Bluetooth link already; Focus only from Fenpo.
        var android = kind == PhoneKind.Android;
        _status.Update(kind, s => s with
        {
            BatteryPercent = android && state.HasBatteryPercent ? (int)state.BatteryPercent : s.BatteryPercent,
            Charging = android && state.HasCharging ? state.Charging : s.Charging,
            FocusActive = state.HasFocusActive ? state.FocusActive : s.FocusActive,
            StorageTotal = state.HasStorageTotal ? (state.StorageTotal > 0 ? state.StorageTotal : null) : s.StorageTotal, // 0: may not know it any more.
            StorageFree = state.HasStorageFree ? Math.Min(state.StorageFree, state.HasStorageTotal ? state.StorageTotal : ulong.MaxValue) : s.StorageFree,
        });

        if (android && state.HasBleRssiDbm)
        {
            AndroidRssi?.Invoke(this, state.BleRssiDbm);
        }
    }

    // Over Bluetooth, or over a Wi‑Fi connection that lives on through the change (a cable plugged in next to Wi‑Fi).
    private async Task SendAddressesAsync(PairedAppDevice device, bool overWifi)
    {
        if (_wifi.Port == 0)
        {
            return;
        }

        var deviceState = new DeviceState();
        deviceState.Addresses.AddRange(_wifi.Endpoints());

        if (deviceState.Addresses.Count == 0)
        {
            return;
        }

        var envelope = new Envelope { DeviceState = deviceState };

        if (overWifi)
        {
            await _wifi.SendAsync(device.DeviceId, envelope);
        }
        else
        {
            _ble.Send(device.DeviceId, envelope);
        }
    }

    // A Wi‑Fi connection over the old address is dead without knowing it; the ping finds out.
    private void OnNetworkChanged(object? sender, IReadOnlyList<System.Net.IPAddress> addresses)
    {
        foreach (var device in _connected.Values)
        {
            _ = SendAddressesAsync(device, overWifi: !_bleHellos.ContainsKey(device.DeviceId));
        }

        _wifi.PingAll();
    }
}
