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
/// A paired phone or tablet.
/// </summary>
/// <param name="Id">Its id; <see cref="PhoneChannel.BluetoothIphone"/> for an iPhone without Fenpo.</param>
/// <param name="Kind">What it runs.</param>
/// <param name="Status">Its latest status.</param>
/// <param name="Shown">True for the one whose details the pages show.</param>
/// <param name="Linked">True for the iPhone on the Bluetooth link, with its notifications, calls and player.</param>
public sealed record KnownPhone(string Id, PhoneKind Kind, PhoneStatus Status, bool Shown, bool Linked = false);

/// <summary>
/// Fenpo on the phones over both channels as one: the Wi‑Fi control connection (④) and the BLE channel (③). Every paired
/// phone works at the same time and its messages are passed on (DECISIONS #78). What the PC starts by itself goes to the
/// phone the pages show (<see cref="Phone"/>), over Wi‑Fi while it is up and over Bluetooth otherwise; what it offered in
/// Hello decides which features are on. Keeps each phone's status up to date: app and Wi‑Fi connected, the OS version, and
/// for all but the iPhone on the Bluetooth link the name, model and battery from DeviceState.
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
    /// <summary>
    /// Id of the iPhone paired in Windows' Bluetooth settings while Fenpo on it is not paired.
    /// </summary>
    public const string BluetoothIphone = "iphone";

    // Ids count per session: two phones may use the same one at a time.
    private readonly ConcurrentDictionary<Envelope, (string DeviceId, TaskCompletionSource<Envelope?> Answer)> _requests = new(ReferenceEqualityComparer.Instance);

    // How long the PC waits for a phone it asked to come to Wi‑Fi (protocol/README.md, "Wi‑Fi on demand").
    private static readonly TimeSpan WifiWait = TimeSpan.FromSeconds(10);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _wifiWaiters = new();
    private readonly ControlServer _wifi = wifi;
    private readonly FenpoGattServer _ble = ble;
    private readonly PhoneStatusTracker _status = status;
    private readonly IPairedAppDevices _devices = devices;
    private readonly LanWatcher _network = network;
    private readonly ISettingsStore _settings = settings;

    // The Android phone that is shown while an Android phone is; all of them work.
    private volatile string? _android;

    // The iPhone or iPad shown instead of the one on the Bluetooth link; null for that one.
    private volatile string? _otherIphone;

    // Each phone's own status, connected or not.
    private readonly ConcurrentDictionary<string, PhoneStatus> _phones = new();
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
    /// Raised when anything about any paired phone changed: its status, or which one is shown.
    /// </summary>
    public event EventHandler? PhonesChanged;

    /// <summary>
    /// Raised with the PC's signal as an Android phone measures it on the BLE link (proximity lock).
    /// </summary>
    public event EventHandler<(string DeviceId, int Dbm)>? AndroidRssi;

    /// <summary>
    /// Raised after a phone's Hello on either channel (a notification snapshot follows on that channel).
    /// </summary>
    public event EventHandler<ChannelMessage>? HelloReceived;

    /// <summary>
    /// Gets the phone that is shown, when Fenpo on it is connected. What the user starts on the PC goes there.
    /// </summary>
    public PairedAppDevice? Phone => Shown(_status.Active);

    /// <summary>
    /// Gets a value indicating whether Fenpo on a phone like the one shown was connected to this PC once, so it can come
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

        // Any paired phone; each feature takes only a stream of the phone it runs with (FNP-WIN-05).
        _wifi.MediaStreamAllowed = device => _devices.All.Any(d => d.DeviceId == device.DeviceId);
        _status.ActiveChanged += (sender, kind) => Changed?.Invoke(this, EventArgs.Empty);
        _ble.HelloReceived += (sender, e) => OnHello(e.Device, e.Hello, overWifi: false);
        _ble.SessionClosed += (sender, device) => OnLeft(device, overWifi: false);
        _ble.MessageReceived += (sender, e) => OnMessage(new ChannelMessage(e.Device, e.Envelope, OverWifi: false));
        _network.Changed += OnNetworkChanged;

        foreach (var device in _devices.All)
        {
            _phones[device.DeviceId] = Away(device);
        }

        _status.AnyChanged += (sender, e) => PhonesChanged?.Invoke(this, EventArgs.Empty);
        ReadIphone();

        // An Android phone is paired as long as its record is; the iPhone is paired in Windows Bluetooth settings.
        var androids = _devices.All.Where(d => d.Platform == DevicePlatform.Android).ToList();

        if ((androids.FirstOrDefault(d => d.DeviceId == _settings.Current.AndroidInUse) ?? androids.LastOrDefault()) is { } android)
        {
            _android = android.DeviceId;
            TellShown(android.DeviceId);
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
        return Phone is { } phone && await SendToAsync(phone.DeviceId, envelope, cancellationToken);
    }

    /// <summary>
    /// Sends a message to a certain phone, over Wi‑Fi when it is up and over Bluetooth otherwise.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when that phone is not connected or the message does not fit the Bluetooth channel.</returns>
    public async Task<bool> SendToAsync(string deviceId, Envelope envelope, CancellationToken cancellationToken = default)
    {
        if (await TrySendAsync(deviceId, envelope, cancellationToken))
        {
            return true;
        }

        // Too large for Bluetooth while the phone sleeps in the background: wake its Wi‑Fi and send there.
        return await EnsureWifiAsync(deviceId, envelope.BodyCase.ToString(), cancellationToken) && await _wifi.SendAsync(deviceId, envelope, cancellationToken);
    }

    /// <summary>
    /// Makes sure a phone is on Wi‑Fi. When only Bluetooth is up (the phone's app is in the background), the
    /// phone is asked over Bluetooth to open its Wi‑Fi connection (WifiWanted) and the PC waits a few seconds for it.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="reason">What needs Wi‑Fi, for the log and the phone's log.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when the phone is on Wi‑Fi.</returns>
    public async Task<bool> EnsureWifiAsync(string deviceId, string reason, CancellationToken cancellationToken = default)
    {
        if (!_connected.TryGetValue(deviceId, out var phone))
        {
            return false;
        }

        // A Wi‑Fi connection that stopped answering is not one the phone can be reached on: it is asked to come again.
        if ((IsOnWifi(deviceId) && _wifi.IsAnswering(deviceId)) || !_bleHellos.ContainsKey(deviceId))
        {
            return IsOnWifi(deviceId);
        }

        var waiter = _wifiWaiters.GetOrAdd(deviceId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        if (!_ble.Send(deviceId, new Envelope { WifiWanted = new WifiWanted { Reason = reason } }))
        {
            return IsOnWifi(deviceId);
        }

        _logger.LogInformation("Asked {Phone} to come to Wi-Fi for {Reason}", phone.Name, reason);

        try
        {
            if (!IsOnWifi(deviceId) || !_wifi.IsAnswering(deviceId))
            {
                await waiter.Task.WaitAsync(WifiWait, cancellationToken);
            }
        }
        catch (TimeoutException)
        {
            _logger.LogInformation("{Phone} did not come to Wi-Fi within {Seconds} s", phone.Name, WifiWait.TotalSeconds);
        }

        return IsOnWifi(deviceId);
    }

    /// <summary>
    /// Gets a value indicating whether Fenpo on the phone of <paramref name="kind"/> that is shown is on the Bluetooth
    /// channel. Unlike the Wi‑Fi connection, that channel only reaches as far as Bluetooth does (proximity lock).
    /// </summary>
    /// <param name="kind">Which phone.</param>
    /// <returns>True while its Bluetooth channel is up.</returns>
    public bool OnBluetooth(PhoneKind kind) => Shown(kind) is { } phone && OnBluetooth(phone.DeviceId);

    /// <summary>
    /// Gets a value indicating whether Fenpo on a certain phone is on the Bluetooth channel.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True while its Bluetooth channel is up.</returns>
    public bool OnBluetooth(string deviceId) => _bleHellos.ContainsKey(deviceId);

    /// <summary>
    /// Gets a value indicating whether Fenpo on any phone is connected.
    /// </summary>
    public bool AnyConnected => !_connected.IsEmpty;

    /// <summary>
    /// Gets the id of the Android phone that is shown while an Android phone is, connected or not.
    /// </summary>
    public string? AndroidId => _android;

    /// <summary>
    /// Gets the id of the phone that is shown, connected or not; null while none is paired.
    /// </summary>
    public string? ShownId => Phones.FirstOrDefault(p => p.Shown)?.Id;

    /// <summary>
    /// Gets every paired phone and tablet: the iPhone on the Bluetooth link first, then the others in the order they were
    /// paired.
    /// </summary>
    public IReadOnlyList<KnownPhone> Phones
    {
        get
        {
            var active = _status.Active;
            var linked = LinkedIphone();
            var iphone = _status.StatusOf(PhoneKind.Iphone);
            var phones = new List<KnownPhone>();

            if (linked is not null || iphone.State != PhoneConnectionState.NotPaired || _settings.Current.PhoneDeviceId is not null)
            {
                // Only Fenpo knows it until it is paired in Windows' Bluetooth settings too.
                var known = iphone.State == PhoneConnectionState.NotPaired && linked is not null ? _phones.GetValueOrDefault(linked) ?? iphone : iphone;
                phones.Add(new KnownPhone(linked ?? BluetoothIphone, PhoneKind.Iphone, known, active == PhoneKind.Iphone && _otherIphone is null, Linked: true));
            }

            foreach (var device in _devices.All.Where(d => d.DeviceId != linked).OrderBy(d => KindOf(d)))
            {
                var kind = KindOf(device);
                phones.Add(new KnownPhone(device.DeviceId, kind, StatusOf(device), active == kind && device.DeviceId == (kind == PhoneKind.Android ? _android : _otherIphone)));
            }

            return phones;
        }
    }

    /// <summary>
    /// Gets the phone its user carries: the one picked in Settings, otherwise the first. Leaving with it locks the PC.
    /// </summary>
    public KnownPhone? Carried => Phones is { Count: > 0 } phones ? phones.FirstOrDefault(p => p.Id == _settings.Current.CarriedPhone) ?? phones[0] : null;

    /// <summary>
    /// Shows a phone's details on the pages. It changes nothing for the others: they go on working.
    /// </summary>
    /// <param name="id">Id from <see cref="Phones"/>.</param>
    public void Show(string id)
    {
        if (Phones.FirstOrDefault(p => p.Id == id) is not { Shown: false } phone)
        {
            return;
        }

        if (phone.Kind == PhoneKind.Android)
        {
            _android = id;
            _settings.Update(s => s with { AndroidInUse = id });
        }
        else
        {
            _otherIphone = id == BluetoothIphone || id == LinkedIphone() ? null : id;
        }

        TellShown(id);

        if (phone.Kind == PhoneKind.Iphone && _otherIphone is null)
        {
            _status.ShowOtherIphone(null);
        }

        _status.Use(phone.Kind);
        Changed?.Invoke(this, EventArgs.Empty);
        PhonesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gets a value indicating whether a connected phone offered a feature in its Hello.
    /// </summary>
    /// <param name="capability">Feature.</param>
    /// <returns>True when one did.</returns>
    public bool AnyOffers(Capability capability) => _connected.Keys.Any(id => Supports(id, capability));

    /// <summary>
    /// Gets a value indicating whether a certain phone is connected and offered a feature in its Hello.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="capability">Feature.</param>
    /// <returns>True when it did.</returns>
    public bool Supports(string deviceId, Capability capability) => HelloOf(deviceId) is { } hello && hello.Capabilities.Contains(capability);

    /// <summary>
    /// Gets a value indicating whether a device is a tablet, as its Hello says.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>Null while it is not connected.</returns>
    public bool? IsTablet(string deviceId) => HelloOf(deviceId)?.Tablet;

    /// <summary>
    /// Gets the ids of the connected phones that offered a feature in their Hello.
    /// </summary>
    /// <param name="capability">Feature.</param>
    /// <returns>Their ids.</returns>
    public IReadOnlyList<string> Offering(Capability capability) => [.. _connected.Keys.Where(id => Supports(id, capability))];

    /// <summary>
    /// Sends a message to every connected phone that offered a feature in its Hello.
    /// </summary>
    /// <param name="capability">Feature the phone must have offered.</param>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when no such phone took it.</returns>
    public async Task<bool> SendToEveryAsync(Capability capability, Envelope envelope, CancellationToken cancellationToken = default)
    {
        var sent = false;

        foreach (var id in Offering(capability))
        {
            sent |= await TrySendAsync(id, envelope.Clone(), cancellationToken);
        }

        return sent;
    }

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

        await RemoveAsync(device);

        // Another one is shown in its place.
        if (deviceId == _android)
        {
            _android = _devices.All.LastOrDefault(d => d.Platform == DevicePlatform.Android)?.DeviceId;
            _settings.Update(s => s with { AndroidInUse = _android });

            if (_android is { } next)
            {
                TellShown(next);
            }
            else
            {
                _status.Update(PhoneKind.Android, _ => PhoneStatus.Unknown);
            }
        }

        if (deviceId == _otherIphone)
        {
            _otherIphone = null;
            _status.ShowOtherIphone(null);
        }

        ReadIphone();
        Changed?.Invoke(this, EventArgs.Empty);
        PhonesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gets a value indicating whether Fenpo on a certain phone is connected.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True when connected.</returns>
    public bool IsPresent(string deviceId) => IsOnAnyChannel(deviceId);

    /// <summary>
    /// Gets the name of a paired phone.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>Its name; empty when it is not paired.</returns>
    public string NameOf(string deviceId) => _devices.All.FirstOrDefault(d => d.DeviceId == deviceId)?.Name ?? string.Empty;

    /// <summary>
    /// Gets what Fenpo on a phone announced.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <returns>Its capabilities; empty while it is not connected.</returns>
    public IReadOnlyCollection<Capability> Offered(PhoneKind kind) => (Shown(kind) is { } phone ? HelloOf(phone.DeviceId) : null)?.Capabilities ?? (IReadOnlyCollection<Capability>)[];

    /// <summary>
    /// Gets how long a phone took to answer over Wi‑Fi the last time it was asked.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <returns>The time, or null when it is not on Wi‑Fi or was not asked.</returns>
    public TimeSpan? RoundTrip(PhoneKind kind) => Shown(kind) is { } phone ? _wifi.RoundTrip(phone.DeviceId) : null;

    /// <summary>
    /// Asks every phone on Wi‑Fi for an answer, so <see cref="RoundTrip"/> is current.
    /// </summary>
    public void Ask() => _wifi.PingAll();

    /// <summary>
    /// Forgets Fenpo on the phone of <paramref name="kind"/> that <see cref="IPhoneStatusSource.StatusOf"/> describes: its
    /// pairing record and its connections. Bluetooth pairings are removed by the caller.
    /// </summary>
    /// <param name="kind">Which phone.</param>
    /// <returns>A task that completes when its connections are closed.</returns>
    public Task ForgetAsync(PhoneKind kind) => (kind == PhoneKind.Android ? _android : LinkedIphone()) is { } id ? ForgetDeviceAsync(id) : Task.CompletedTask;

    /// <summary>
    /// Sends a message over Wi‑Fi only (file transfers), asking a phone in the background to come to Wi‑Fi first.
    /// </summary>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when the phone is not connected over Wi‑Fi.</returns>
    public async Task<bool> SendOverWifiAsync(Envelope envelope, CancellationToken cancellationToken = default)
    {
        return Phone is { } phone && await SendOverWifiToAsync(phone.DeviceId, envelope, cancellationToken);
    }

    /// <summary>
    /// Gets how long a stream of a phone whose connection broke is waited for.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>The time; zero for a phone that does not open it again.</returns>
    public TimeSpan StreamsGoOn(string deviceId) => _wifi.StreamsGoOn(deviceId);

    /// <summary>
    /// Gets a value indicating whether a certain phone is on Wi‑Fi.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True while it is.</returns>
    public bool IsOnWifi(string deviceId) => _wifiHellos.ContainsKey(deviceId);

    /// <summary>
    /// Sends a message over Wi‑Fi to a certain phone, asking it to come there first when it sleeps.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when that phone is not on Wi‑Fi.</returns>
    public async Task<bool> SendOverWifiToAsync(string deviceId, Envelope envelope, CancellationToken cancellationToken = default)
    {
        return await EnsureWifiAsync(deviceId, envelope.BodyCase.ToString(), cancellationToken) && await _wifi.SendAsync(deviceId, envelope, cancellationToken);
    }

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
    private async Task<bool> TrySendAsync(string deviceId, Envelope envelope, CancellationToken cancellationToken = default)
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

        // Paired again later, it is a new phone: it must not find an old permission.
        if (_settings.Current.SystemWindowsPhones.Contains(device.DeviceId))
        {
            _settings.Update(s => s with { SystemWindowsPhones = [.. s.SystemWindowsPhones.Where(id => id != device.DeviceId)] });
        }

        await _wifi.DisconnectAsync(device.DeviceId);
        _ble.Forget(device.DeviceId);
        _connected.TryRemove(device.DeviceId, out _);
        _wifiHellos.TryRemove(device.DeviceId, out _);
        _bleHellos.TryRemove(device.DeviceId, out _);
        _phones.TryRemove(device.DeviceId, out _);
        DropRequests(device.DeviceId, all: true);
    }

    private static bool IsExtension(Hello hello) => hello.SessionRole is SessionRole.Share or SessionRole.Files or SessionRole.Broadcast;

    private static PhoneKind? KindOf(Hello? hello) => hello?.Platform switch
    {
        DevicePlatform.Ios => PhoneKind.Iphone,
        DevicePlatform.Android => PhoneKind.Android,
        _ => null,
    };

    // Records from before platforms were kept are an iPhone's until its Hello says otherwise.
    private PhoneKind KindOf(PairedAppDevice device) => KindOf(HelloOf(device.DeviceId)) ?? (device.Platform == DevicePlatform.Android ? PhoneKind.Android : PhoneKind.Iphone);

    private static PhoneStatus Away(PairedAppDevice device) => PhoneStatus.Unknown with { Name = device.Name, HasAppPhone = true, State = PhoneConnectionState.Disconnected };

    private PhoneStatus StatusOf(PairedAppDevice device) => _phones.GetValueOrDefault(device.DeviceId) ?? Away(device);

    // Fenpo on the iPhone that is on the Bluetooth link. The two channels do not know each other: the name decides, then
    // the model (apps see only "iPhone" as the name), then the order. A device of another model is never taken for it.
    private string? LinkedIphone()
    {
        var iphone = _status.StatusOf(PhoneKind.Iphone);
        var devices = _devices.All.Where(d => KindOf(d) == PhoneKind.Iphone)
            .Select(d => (Device: d, Model: _phones.GetValueOrDefault(d.DeviceId)?.ModelIdentifier))
            .Where(d => iphone.ModelIdentifier is not { Length: > 0 } model || d.Model is not { Length: > 0 } own || own == model)
            .ToList();
        var linked = devices.FirstOrDefault(d => d.Device.Name == iphone.Name).Device
            ?? devices.FirstOrDefault(d => d.Model is { Length: > 0 } model && model == iphone.ModelIdentifier).Device
            ?? devices.FirstOrDefault().Device;
        return linked?.DeviceId;
    }

    // What Fenpo tells about the iPhone on the Bluetooth link goes next to what the link tells.
    private void ReadIphone()
    {
        var app = LinkedIphone() is { } id ? _phones.GetValueOrDefault(id) : null;
        _status.Update(PhoneKind.Iphone, s => s with
        {
            AppConnected = app?.AppConnected == true,
            HasAppPhone = app is not null,
            WifiConnected = app?.WifiConnected == true,
            OverVpn = app?.OverVpn == true,
            OsVersion = app?.OsVersion ?? s.OsVersion,
            FocusActive = app?.FocusActive == true,
            StorageTotal = app?.StorageTotal,
            StorageFree = app?.StorageFree,
        });
    }

    // Brings what the pages show in line with a phone's own status.
    private void TellShown(string deviceId)
    {
        if (!_phones.TryGetValue(deviceId, out var status))
        {
            return;
        }

        if (deviceId == _android)
        {
            _status.Update(PhoneKind.Android, _ => _phones.GetValueOrDefault(deviceId) ?? status);
        }
        else if (deviceId == _otherIphone)
        {
            _status.ShowOtherIphone(status);
        }
    }

    private void UpdatePhone(PairedAppDevice device, PhoneKind kind, Func<PhoneStatus, PhoneStatus> change)
    {
        // A phone that was removed meanwhile does not come back.
        if (_devices.All.All(d => d.DeviceId != device.DeviceId))
        {
            return;
        }

        _phones.AddOrUpdate(device.DeviceId, _ => change(Away(device)), (_, before) => change(before));
        TellShown(device.DeviceId);

        if (kind == PhoneKind.Iphone)
        {
            ReadIphone();
        }

        PhonesChanged?.Invoke(this, EventArgs.Empty);
    }

    private Hello? HelloOf(string deviceId) => _wifiHellos.TryGetValue(deviceId, out var wifi) ? wifi : _bleHellos.TryGetValue(deviceId, out var ble) ? ble : null;

    private void OnPaired(PairedAppDevice device)
    {
        UpdatePhone(device, KindOf(device), s => s with { Name = device.Name });

        // The phone the user just paired is the one they want to see.
        if (device.Platform == DevicePlatform.Android)
        {
            if (_status.Active == PhoneKind.Android)
            {
                Show(device.DeviceId);
            }
            else
            {
                _android = device.DeviceId;
                _settings.Update(s => s with { AndroidInUse = device.DeviceId });
                TellShown(device.DeviceId);
            }
        }
    }

    // The phone's messages go to another of its Wi‑Fi sessions now. Status, addresses and the player went out with that
    // session's Hello, so only the state is confirmed; telling Hello again would restart the notification snapshot.
    private void OnWifiMoved(PairedAppDevice device)
    {
        if (!_wifiHellos.TryGetValue(device.DeviceId, out var hello) || KindOf(hello) is not { } kind)
        {
            return;
        }

        // It came back with the session it had, perhaps because it was asked to.
        if (_wifi.IsAnswering(device.DeviceId))
        {
            EndWifiWait(device.DeviceId);
        }

        UpdatePhone(device, kind, s => s with { AppConnected = IsOnAnyChannel(device.DeviceId), WifiConnected = _wifiHellos.ContainsKey(device.DeviceId), OverVpn = _wifi.IsOverVpn(device.DeviceId) });
    }

    private void EndWifiWait(string deviceId)
    {
        if (_wifiWaiters.TryRemove(deviceId, out var waiter))
        {
            waiter.TrySetResult();
        }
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
            EndWifiWait(device.DeviceId);
        }

        if (besideTheApp)
        {
            _logger.LogInformation("An extension of Fenpo on {Phone} opened a session ({Role})", device.Name, hello.SessionRole);
            return;
        }

        if (overWifi)
        {
            DropRequests(device.DeviceId);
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

        if (KindOf(hello) is { } kind)
        {
            UpdatePhone(device, kind, s => s with
            {
                AppConnected = true,
                HasAppPhone = true,
                WifiConnected = _wifiHellos.ContainsKey(device.DeviceId), OverVpn = _wifi.IsOverVpn(device.DeviceId),
                OsVersion = string.IsNullOrEmpty(hello.OsVersion) ? s.OsVersion : hello.OsVersion,

                // Without a Bluetooth link of its own here, Fenpo on it is the connection.
                Name = device.Name,
                State = PhoneConnectionState.Connected,
                ModelIdentifier = string.IsNullOrEmpty(hello.Model) ? s.ModelIdentifier : hello.Model,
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

        // Read again inside the update: a Hello handled meanwhile on another thread must not be undone.
        UpdatePhone(device, kind, s => s with
        {
            AppConnected = IsOnAnyChannel(device.DeviceId),
            WifiConnected = _wifiHellos.ContainsKey(device.DeviceId), OverVpn = _wifi.IsOverVpn(device.DeviceId),
            State = IsOnAnyChannel(device.DeviceId) ? PhoneConnectionState.Connected : PhoneConnectionState.Disconnected,

            // Focus is known only while Fenpo on the phone is connected; without it the PC is not kept quiet.
            FocusActive = connected && s.FocusActive,
        });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The kind's phone that is shown, while it is connected.
    private PairedAppDevice? Shown(PhoneKind kind) => (kind == PhoneKind.Android ? _android : _otherIphone ?? LinkedIphone()) is { } id ? _connected.GetValueOrDefault(id) : null;

    private bool IsOnAnyChannel(string deviceId) => _wifiHellos.ContainsKey(deviceId) || _bleHellos.ContainsKey(deviceId);

    /// <summary>
    /// Sends a request over Wi‑Fi and waits for the first message that answers it (its <c>reply_to</c>).
    /// </summary>
    /// <param name="request">Request.</param>
    /// <param name="timeout">How long to wait for the answer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The answer, or null when it could not be sent or none came in time.</returns>
    public async Task<Envelope?> RequestOverWifiAsync(Envelope request, TimeSpan timeout, CancellationToken cancellationToken = default) => Phone is { } phone ? await RequestOverWifiAsync(phone.DeviceId, request, timeout, cancellationToken) : null;

    /// <summary>
    /// Sends a request to a certain phone over Wi‑Fi and waits for the first message that answers it.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="request">Request.</param>
    /// <param name="timeout">How long to wait for the answer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The answer, or null when it could not be sent or none came in time.</returns>
    public async Task<Envelope?> RequestOverWifiAsync(string deviceId, Envelope request, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        // Waiting before sending: the id is set while the message is written, and the answer may come at once.
        var answer = new TaskCompletionSource<Envelope?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests[request] = (deviceId, answer);

        try
        {
            if (!await SendOverWifiToAsync(deviceId, request, cancellationToken))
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
    private void DropRequests(string deviceId, bool all = false)
    {
        foreach (var request in _requests.Where(r => r.Value.DeviceId == deviceId && (all || r.Key.Id != 0)).Select(r => r.Key))
        {
            if (_requests.TryRemove(request, out var asked))
            {
                asked.Answer.TrySetResult(null);
            }
        }
    }

    private void OnMessage(ChannelMessage message)
    {
        // Every paired phone may do what the user allowed phones to do, until it is removed (DECISIONS #78). Whether input,
        // the screen, the clipboard and so on are allowed at all is each feature's own check.
        if (message.Envelope.ReplyTo != 0
            && _requests.FirstOrDefault(r => r.Key.Id == message.Envelope.ReplyTo && r.Value.DeviceId == message.Device.DeviceId).Key is { } request
            && _requests.TryRemove(request, out var asked))
        {
            asked.Answer.TrySetResult(message.Envelope);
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

        // The battery of the iPhone on the Bluetooth link comes from its Battery Service there (ReadIphone leaves it alone).
        UpdatePhone(message.Device, kind, s => s with
        {
            BatteryPercent = state.HasBatteryPercent ? (int)state.BatteryPercent : s.BatteryPercent,
            Charging = state.HasCharging ? state.Charging : s.Charging,
            FocusActive = state.HasFocusActive ? state.FocusActive : s.FocusActive,
            StorageTotal = state.HasStorageTotal ? (state.StorageTotal > 0 ? state.StorageTotal : null) : s.StorageTotal, // 0: may not know it any more.
            StorageFree = state.HasStorageFree ? Math.Min(state.StorageFree, state.HasStorageTotal ? state.StorageTotal : ulong.MaxValue) : s.StorageFree,
        });

        if (kind == PhoneKind.Android && state.HasBleRssiDbm)
        {
            AndroidRssi?.Invoke(this, (message.Device.DeviceId, state.BleRssiDbm));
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
