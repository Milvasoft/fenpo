using Fenpo.Core.Settings;

namespace Fenpo.Bluetooth.Link;

/// <summary>
/// What a discovery says about whether the phone is an iPhone.
/// </summary>
internal enum DiscoveryVerdict
{
    /// <summary>It is an iPhone, or the discovery says nothing either way.</summary>
    Keep,

    /// <summary>Nothing of an iPhone on it, but one look is not enough: discover again after a while.</summary>
    AskAgain,

    /// <summary>Not an iPhone; it is on the list now.</summary>
    NotAnIphone,
}

/// <summary>
/// The phones that are not iPhones (<see cref="AppSettings.NonApplePhoneIds"/>) and what puts them there. An iPhone that
/// lands on this list is lost to its user, who pairs again and again without effect, so it takes proof: Fenpo on the
/// phone said it is Android, or two discoveries a while apart that were complete and encrypted showed none of the iPhone
/// services. One is not enough: an iPhone that just restarted or is still locked does not show them at first.
/// </summary>
/// <param name="settings">Where the list is kept.</param>
/// <param name="time">Clock, for tests.</param>
internal sealed class PhoneExclusions(ISettingsStore settings, TimeProvider? time = null)
{
    /// <summary>
    /// How far apart the two discoveries have to be.
    /// </summary>
    public static readonly TimeSpan BetweenDiscoveries = TimeSpan.FromMinutes(1);

    private readonly ISettingsStore _settings = settings;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();

    // When a phone was first seen without iPhone services, for this run.
    private readonly Dictionary<string, DateTimeOffset> _suspects = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the Bluetooth LE ids on the list.
    /// </summary>
    public IReadOnlyList<string> Ids => _settings.Current.NonApplePhoneIds;

    /// <summary>
    /// Empties the list once after the update to the version with these rules: before, a single discovery at a bad
    /// moment put an iPhone on it for good. An Android phone comes back on it with its next Hello.
    /// </summary>
    public void CleanAfterUpdate()
    {
        if (!_settings.Current.PhoneListsCleaned)
        {
            _settings.Update(s => s with { NonApplePhoneIds = [], PhoneListsCleaned = true });
        }
    }

    /// <summary>
    /// Fenpo on the phone said hello as Android.
    /// </summary>
    /// <param name="leDeviceId">BluetoothLEDevice id.</param>
    public void OnAndroidHello(string leDeviceId) => Add(leDeviceId);

    /// <summary>
    /// The phone's services were discovered.
    /// </summary>
    /// <param name="leDeviceId">BluetoothLEDevice id.</param>
    /// <param name="hasIphoneServices">Whether any of the services only an iPhone has was among them.</param>
    /// <param name="complete">Whether the phone answered to the end.</param>
    /// <param name="encrypted">Whether the link was encrypted; an iPhone hides those services otherwise.</param>
    /// <returns>What follows from it.</returns>
    public DiscoveryVerdict OnDiscovery(string leDeviceId, bool hasIphoneServices, bool complete, bool encrypted)
    {
        lock (_lock)
        {
            if (hasIphoneServices)
            {
                _suspects.Remove(leDeviceId);
                return DiscoveryVerdict.Keep;
            }

            if (!complete || !encrypted)
            {
                return DiscoveryVerdict.Keep;
            }

            var now = _time.GetUtcNow();

            if (_suspects.TryAdd(leDeviceId, now))
            {
                return DiscoveryVerdict.AskAgain;
            }

            if (now - _suspects[leDeviceId] < BetweenDiscoveries)
            {
                return DiscoveryVerdict.Keep;
            }

            _suspects.Remove(leDeviceId);
        }

        Add(leDeviceId);
        return DiscoveryVerdict.NotAnIphone;
    }

    /// <summary>
    /// Gets a value indicating whether nothing speaks against a phone (any more), so it need not be asked again.
    /// </summary>
    /// <param name="leDeviceId">BluetoothLEDevice id.</param>
    /// <returns>False while a discovery without iPhone services stands.</returns>
    public bool Trusts(string leDeviceId)
    {
        lock (_lock)
        {
            return !_suspects.ContainsKey(leDeviceId) && !Contains(leDeviceId);
        }
    }

    /// <summary>
    /// Takes one phone off the list: it was paired in Windows again, chosen by the user, or proved to be an iPhone.
    /// </summary>
    /// <param name="leDeviceId">BluetoothLEDevice id.</param>
    public void Remove(string leDeviceId)
    {
        lock (_lock)
        {
            _suspects.Remove(leDeviceId);
        }

        if (Contains(leDeviceId))
        {
            _settings.Update(s => s with { NonApplePhoneIds = [.. s.NonApplePhoneIds.Where(id => !Same(id, leDeviceId))] });
        }
    }

    /// <summary>
    /// Empties the list: the user forgot the iPhone and is about to pair one.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            _suspects.Clear();
        }

        if (Ids.Count > 0)
        {
            _settings.Update(s => s with { NonApplePhoneIds = [] });
        }
    }

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private bool Contains(string leDeviceId) => Ids.Contains(leDeviceId, StringComparer.OrdinalIgnoreCase);

    private void Add(string leDeviceId)
    {
        if (!Contains(leDeviceId))
        {
            _settings.Update(s => s with { NonApplePhoneIds = [.. s.NonApplePhoneIds, leDeviceId] });
        }
    }
}
