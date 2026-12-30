using Fenpo.Bluetooth.Ams;
using Fenpo.Bluetooth.AppChannel;
using Fenpo.Bluetooth.Ancs;
using Fenpo.Bluetooth.Link;
using Fenpo.Bluetooth.Map;
using Fenpo.Bluetooth.Pbap;
using Fenpo.Bluetooth.Status;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.Bluetooth;

/// <summary>
/// Finds the paired iPhone and keeps the link and its clients running. Until a phone is paired it looks again every few
/// seconds, so the pairing wizard sees the phone as soon as Windows has paired it. An iPhone whose bond broke is left
/// alone (<see cref="AppSettings.BrokenPhoneIds"/>) until it is paired again or forgotten.
/// </summary>
public sealed class BluetoothHostedService(
    PairedPhoneLocator locator,
    IphoneLink link,
    AncsClient ancs,
    AmsClient ams,
    MapMessageSource messages,
    PhonebookSource contacts,
    FenpoGattServer channel,
    PhoneStatusTracker status,
    ISettingsStore settings,
    ConnectionSwitch connection,
    ILogger<BluetoothHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan _searchInterval = TimeSpan.FromSeconds(5);

    private readonly PairedPhoneLocator _locator = locator;
    private readonly IphoneLink _link = link;
    private readonly AncsClient _ancs = ancs;
    private readonly AmsClient _ams = ams;
    private readonly MapMessageSource _messages = messages;
    private readonly PhonebookSource _contacts = contacts;
    private volatile bool _namesWanted = true;
    private readonly FenpoGattServer _channel = channel;
    private readonly PhoneStatusTracker _status = status;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<BluetoothHostedService> _logger = logger;
    private readonly SemaphoreSlim _relocate = new(0, 1);
    private readonly SemaphoreSlim _searchNow = new(0, 1);
    private readonly ChannelSupervisor _supervisor = new(() => connection.IsOff ? Task.FromResult(BluetoothState.Paused) : channel.StartAsync(), channel.StopAsync, logger);
    private readonly ConnectionSwitch _connection = connection;
    private readonly RadioWatcher _radio = new(logger);
    private readonly PairedPhoneWatcher _pairings = new(logger);
    private readonly PhoneExclusions _exclusions = new(settings);
    private readonly SemaphoreSlim _choosing = new(1, 1);
    private volatile bool _radioWasOff;

    /// <summary>
    /// Raised on a background thread when <see cref="Choices"/> may have changed.
    /// </summary>
    public event EventHandler? ChoicesChanged;

    /// <summary>
    /// Raised on a background thread when <see cref="ChannelState"/> changed.
    /// </summary>
    public event EventHandler<BluetoothState>? ChannelStateChanged;

    /// <summary>
    /// Gets the phone in use, once found.
    /// </summary>
    public PairedPhone? Phone { get; private set; }

    /// <summary>
    /// Gets the paired phones the user may pick the iPhone from: when there are several, or when none was recognised as
    /// an iPhone. Empty when there is nothing to pick.
    /// </summary>
    public IReadOnlyList<PairedPhone> Choices { get; private set; } = [];

    /// <summary>
    /// Gets what Bluetooth on this PC can do for the Fenpo channel.
    /// </summary>
    public BluetoothState ChannelState => _supervisor.State == BluetoothState.Running && _channel.IsHidden ? BluetoothState.Hidden : _supervisor.State;

    /// <summary>
    /// The PC woke up: Windows keeps neither the Fenpo service nor the link to the iPhone reliably through sleep, so
    /// both are made again.
    /// </summary>
    public void OnWake()
    {
        _supervisor.Rebuild();
        _ = ReopenLinkAsync("the PC woke up");
    }

    /// <summary>
    /// Removes the iPhone's Bluetooth pairing from Windows (its LE and classic records), and those of iPhones whose bond
    /// broke, and stops using it; the search starts over, so a phone paired again afterwards is found.
    /// </summary>
    /// <returns>A task that completes when Windows removed the pairing.</returns>
    public async Task ForgetIphoneAsync()
    {
        var phone = Phone;
        var broken = _settings.Current.BrokenPhoneIds;
        _logger.LogInformation("Forgetting the iPhone {Name} and {Broken} with a broken bond", phone?.Name, broken.Count);
        await _link.StopAsync();
        Phone = null;
        _settings.Update(s => s with { PhoneDeviceId = null, BrokenPhoneIds = [] });

        // The iPhone itself may be on this list by mistake. An Android phone comes back on it with its next Hello.
        _exclusions.Clear();

        var ids = new List<string>(new[] { phone?.LeDeviceId, phone?.ClassicDeviceId }.OfType<string>());

        foreach (var id in broken)
        {
            ids.Add(id);

            try
            {
                if (await _locator.FindClassicOfAsync(id) is { } classic)
                {
                    ids.Add(classic);
                }
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ArgumentException)
            {
                _logger.LogWarning(exception, "Looking up {Id} failed", id);
            }
        }

        foreach (var id in ids.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var device = await Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(id);
                var result = await device.Pairing.UnpairAsync();
                _logger.LogInformation("Unpairing {Id}: {Status}", id, result.Status);
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ArgumentException)
            {
                _logger.LogWarning(exception, "Unpairing {Id} failed", id);
            }
        }

        _status.Update(s => s with { State = PhoneConnectionState.NotPaired });

        // The loop holds the phone it had, or is between two looks for one.
        Release(phone is null ? _searchNow : _relocate);
    }

    /// <summary>
    /// Uses a paired phone the user picked as the iPhone, whatever its name; what was held against it is dropped.
    /// </summary>
    /// <param name="leDeviceId">BluetoothLEDevice id, from <see cref="Choices"/>.</param>
    public void UseIphone(string leDeviceId)
    {
        if (IsInUse(leDeviceId))
        {
            return;
        }

        _logger.LogInformation("The user picked {Id} as the iPhone", leDeviceId);
        ClearMarks(leDeviceId);
        _settings.Update(s => s with { PhoneDeviceId = leDeviceId });
        _status.Update(s => s with { Name = string.Empty });
        Release(Phone is null ? _searchNow : _relocate);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A broken mark lasts one run: a phone that really lost the bond refuses encryption again within a minute, and a
        // wrong mark (1.0.2 set them on a phone at the edge of range) does not keep the iPhone away for good.
        if (_settings.Current.BrokenPhoneIds.Count > 0)
        {
            _logger.LogInformation("Trying {Count} iPhone(s) marked with a broken bond again", _settings.Current.BrokenPhoneIds.Count);
            _settings.Update(s => s with { BrokenPhoneIds = [] });
        }

        _exclusions.CleanAfterUpdate();
        _ancs.Attach();
        _ams.Attach();
        _messages.TurnOn(_settings.Current.IsOn(AppPart.Messages));
        _namesWanted = NeedsNames(_settings.Current);
        _settings.Changed += (sender, current) => OnSettingsChanged(current);
        _messages.Attach();
        _contacts.Attach();

        _channel.AndroidPhoneSeen += (sender, id) => OnAndroidPhoneSeen(id);
        _channel.IphoneSeen += (sender, id) => OnIphoneSeen(id);
        _link.ServicesReady += (sender, services) => OnServicesReady(services);
        _link.BrokenBondDetected += (sender, args) => OnBrokenBond();
        _status.ActiveChanged += (sender, kind) => _ = UseMessagesOfAsync(kind);
        var android = _status.StatusOf(PhoneKind.Android).Name;
        _status.Changed += (sender, status) =>
        {
            // Another Android phone took its place.
            if (_status.Active == PhoneKind.Android && Interlocked.Exchange(ref android, status.Name) != status.Name)
            {
                _ = UseMessagesOfAsync(PhoneKind.Android);
            }
        };
        _status.Attach();
        _connection.Changed += (sender, args) => OnConnectionSwitched();

        // The Fenpo service is advertised all the time so the iPhone app can find and wake for this PC (S4). It has its
        // own loop: Bluetooth that is off or a failing adapter must not hold up the search for the iPhone, nor end it.
        _channel.ServiceLost += (sender, args) => _supervisor.Rebuild();
        _supervisor.StateChanged += (sender, state) => ChannelStateChanged?.Invoke(this, ChannelState);
        _channel.HiddenChanged += (sender, args) => ChannelStateChanged?.Invoke(this, ChannelState);
        _radio.TurnedOff += (sender, args) => OnRadioOff();
        _radio.TurnedOn += (sender, args) => OnRadioOn();
        _radio.Start();
        _pairings.Paired += (sender, id) => OnPairedInWindows(id);
        _pairings.Changed += (sender, args) => _ = RefreshChoicesAsync();
        _pairings.Start();
        var supervising = Task.Run(() => _supervisor.RunAsync(stoppingToken), CancellationToken.None);

        try
        {
            await SearchAsync(stoppingToken);
        }
        finally
        {
            _radio.Dispose();
            _pairings.Dispose();
            await supervising;
        }
    }

    // Only messages and calls show names from the phone book.
    private static bool NeedsNames(AppSettings settings) => settings.IsOn(AppPart.Messages) || settings.IsOn(AppPart.Calls);

    private void OnSettingsChanged(AppSettings current)
    {
        _messages.TurnOn(current.IsOn(AppPart.Messages));
        var wanted = NeedsNames(current);

        if (wanted != _namesWanted)
        {
            _namesWanted = wanted;
            _ = UseMessagesOfAsync(_status.Active);
        }
    }

    private async Task SearchAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (_connection.IsOff)
            {
                if (_status.StatusOf(PhoneKind.Iphone).State is not (PhoneConnectionState.NotPaired or PhoneConnectionState.BrokenBond))
                {
                    _status.Update(s => s with { State = PhoneConnectionState.Disconnected });
                }

                await _searchNow.WaitAsync(_searchInterval, stoppingToken);
                continue;
            }

            try
            {
                var broken = await ForgetUnpairedBrokenAsync(stoppingToken);
                var excluded = _exclusions.Ids.Concat(broken).ToList();
                var preferred = excluded.Contains(_settings.Current.PhoneDeviceId ?? string.Empty, StringComparer.OrdinalIgnoreCase) ? null : _settings.Current.PhoneDeviceId;
                var phone = await _locator.FindAsync(preferred, excluded, stoppingToken);

                if (phone is not null && await _link.StartAsync(phone.LeDeviceId, stoppingToken))
                {
                    // Whatever was asked for before was about another phone.
                    _relocate.Wait(0, CancellationToken.None);
                    Phone = phone;
                    _ = RefreshChoicesAsync();
                    await UseMessagesOfAsync(_status.Active);
                    _settings.Update(s => s with { PhoneDeviceId = phone.LeDeviceId });
                    _status.Update(s => s with { Name = phone.Name, State = _link.IsConnected ? PhoneConnectionState.Connecting : PhoneConnectionState.Disconnected });

                    // Stay with this phone until it turns out to be the wrong one or its bond broke.
                    await _relocate.WaitAsync(stoppingToken);
                    _logger.LogInformation("Letting go of {Name}; looking for the paired iPhone again", phone.Name);
                    Phone = null;
                    await _link.StopAsync();
                    _ = RefreshChoicesAsync();
                    await UseMessagesOfAsync(_status.Active);
                    continue;
                }

                if (phone is null && _settings.Current.PhoneDeviceId is not null)
                {
                    _settings.Update(s => s with { PhoneDeviceId = null });
                }

                _status.Update(s => s with { State = broken.Count > 0 ? PhoneConnectionState.BrokenBond : PhoneConnectionState.NotPaired });
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(exception, "Looking for the paired phone failed");
            }

            await _searchNow.WaitAsync(_searchInterval, stoppingToken);
        }
    }

    // Everything over Bluetooth goes with it: the iPhone's services, its messages and the channel to Fenpo on the phone.
    private void OnConnectionSwitched()
    {
        _supervisor.Rebuild();
        Release(_connection.IsOff && Phone is not null ? _relocate : _searchNow);
        _ = UseMessagesOfAsync(_status.Active);
    }

    private void OnRadioOff()
    {
        _radioWasOff = true;

        // The service went with the radio; the start then finds Bluetooth off and says so.
        _supervisor.Rebuild();
    }

    private void OnRadioOn()
    {
        _supervisor.TryNow();

        // Also raised once at the start, when nothing has to be opened again.
        if (_radioWasOff)
        {
            _radioWasOff = false;
            _ = ReopenLinkAsync("Bluetooth is back");
        }
    }

    // The iPhone in use is opened again; without one the search goes on at once.
    private async Task ReopenLinkAsync(string reason)
    {
        if (Phone is null)
        {
            Release(_searchNow);
            return;
        }

        try
        {
            await _link.ReopenAsync(reason);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Opening the iPhone again failed");
        }
    }

    private static void Release(SemaphoreSlim semaphore)
    {
        try
        {
            semaphore.Release();
        }
        catch (SemaphoreFullException)
        {
            // Asked for already.
        }
    }

    // MAP and PBAP run against the phone in use: the iPhone's classic record, or the Android phone's, found by the name
    // Fenpo on it reported. The iPhone link keeps running either way (ANCS for later, proximity).
    private async Task UseMessagesOfAsync(PhoneKind kind)
    {
        try
        {
            if (_connection.IsOff)
            {
                _messages.UsePhone(null, kind);
                _contacts.UsePhone(null);
                return;
            }

            if (kind == PhoneKind.Iphone)
            {
                _messages.UsePhone(Phone?.ClassicDeviceId);
                _contacts.UsePhone(_namesWanted ? Phone?.ClassicDeviceId : null);
                return;
            }

            var name = _status.StatusOf(PhoneKind.Android).Name;
            var classic = name.Length > 0 ? await _locator.FindClassicAsync(name) : null;
            _logger.LogInformation("Messages from the Android phone (classic record {Classic})", classic is null ? "missing" : "present");
            _messages.UsePhone(classic, PhoneKind.Android);
            _contacts.UsePhone(null);
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or OperationCanceledException)
        {
            _logger.LogWarning(exception, "Switching messages to the {Phone} failed", kind);
        }
    }

    // An Android phone bonded for the Fenpo channel is a paired LE phone too, and it bonds again with a new address
    // after a lost bond. Whatever keeps having none of the iPhone services is not the iPhone (S1 saw all three on it).
    private void OnServicesReady(LinkServices services)
    {
        if (Phone is not { } phone)
        {
            return;
        }

        var apple = services.Services.ContainsKey(Gatt.GattUuids.Ancs) || services.Services.ContainsKey(Gatt.GattUuids.Ams) || services.Services.ContainsKey(Gatt.GattUuids.AppleContinuity);
        var verdict = _exclusions.OnDiscovery(phone.LeDeviceId, apple, services.Complete, services.Encrypted);

        if (apple)
        {
            return;
        }

        _logger.LogInformation("{Name} shows no iPhone services ({Count} services, complete {Complete}, encrypted {Encrypted}): {Verdict}", phone.Name, services.Services.Count, services.Complete, services.Encrypted, verdict);

        if (verdict == DiscoveryVerdict.AskAgain)
        {
            _ = DiscoverAgainAsync(phone);
        }
        else if (verdict == DiscoveryVerdict.NotAnIphone)
        {
            Release(_relocate);
        }
    }

    // A link that stays up brings no second discovery by itself.
    private async Task DiscoverAgainAsync(PairedPhone phone)
    {
        await Task.Delay(PhoneExclusions.BetweenDiscoveries + TimeSpan.FromSeconds(5));

        if (ReferenceEquals(Phone, phone) && !_exclusions.Trusts(phone.LeDeviceId))
        {
            _link.Rediscover("no iPhone services yet");
        }
    }

    // The phone keeps asking its user to pair while Fenpo connects to it; Fenpo lets go of it until it is paired again.
    private void OnBrokenBond()
    {
        if (Phone is not { } phone)
        {
            return;
        }

        if (!_settings.Current.BrokenPhoneIds.Contains(phone.LeDeviceId, StringComparer.OrdinalIgnoreCase))
        {
            _settings.Update(s => s with { BrokenPhoneIds = [.. s.BrokenPhoneIds, phone.LeDeviceId] });
        }

        Release(_relocate);
    }

    // Once Windows no longer has the pairing (removed in Settings, or paired again from scratch), the phone is no
    // longer left out.
    private async Task<IReadOnlyList<string>> ForgetUnpairedBrokenAsync(CancellationToken cancellationToken)
    {
        var broken = _settings.Current.BrokenPhoneIds;

        if (broken.Count == 0)
        {
            return broken;
        }

        var paired = await _locator.PairedLeDeviceIdsAsync(cancellationToken);
        var stillPaired = broken.Where(id => paired.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList();

        if (stillPaired.Count != broken.Count)
        {
            _logger.LogInformation("{Count} iPhone(s) with a broken bond are no longer paired", broken.Count - stillPaired.Count);
            _settings.Update(s => s with { BrokenPhoneIds = stillPaired });
        }

        return stillPaired;
    }

    // The iPhone's Fenpo app said hello over an encrypted channel, so it is an iPhone and its bond with this PC works: a
    // mark on it was wrong (1.0.2 set one on a phone at the edge of range) and the search picks it up again.
    private void OnIphoneSeen(string leDeviceId) => ClearMarks(leDeviceId);

    private void OnAndroidPhoneSeen(string leDeviceId)
    {
        _exclusions.OnAndroidHello(leDeviceId);

        if (IsInUse(leDeviceId))
        {
            Release(_relocate);
        }
    }

    // Paired again, a phone keeps its id: whatever was held against it belongs to the old pairing. The link opened with
    // the old one is of no use either.
    private void OnPairedInWindows(string leDeviceId)
    {
        ClearMarks(leDeviceId);

        if (IsInUse(leDeviceId))
        {
            Release(_relocate);
        }
        else
        {
            Release(_searchNow);
        }
    }

    private bool IsInUse(string leDeviceId) => string.Equals(Phone?.LeDeviceId, leDeviceId, StringComparison.OrdinalIgnoreCase);

    private void ClearMarks(string leDeviceId)
    {
        _exclusions.Remove(leDeviceId);

        if (_settings.Current.BrokenPhoneIds.Contains(leDeviceId, StringComparer.OrdinalIgnoreCase))
        {
            _logger.LogInformation("{Id} no longer counts as a broken bond", leDeviceId);
            _settings.Update(s => s with { BrokenPhoneIds = [.. s.BrokenPhoneIds.Where(id => !string.Equals(id, leDeviceId, StringComparison.OrdinalIgnoreCase))] });
        }
    }

    // Asked when a pairing comes or goes and when the phone in use changes, not at every turn of the search: it opens
    // each paired device.
    private async Task RefreshChoicesAsync()
    {
        await _choosing.WaitAsync();

        try
        {
            var phones = await _locator.PhonesAsync([.. _exclusions.Ids, .. _settings.Current.BrokenPhoneIds]);
            Choices = phones.Count > 1 || Phone is null ? phones : [];
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Listing the paired phones failed");
            return;
        }
        finally
        {
            _choosing.Release();
        }

        ChoicesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc/>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await _channel.DisposeAsync();
        await _messages.DisposeAsync();
        await _link.DisposeAsync();
    }
}
