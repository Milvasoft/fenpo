using System.Text.Json;
using Fenpo.Core.Storage;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Logging;

namespace Fenpo.Core.Channel;

/// <summary>
/// Phones paired with the Fenpo app and their BLE channel keys in a JSON file. Each key is protected by the caller's
/// means (DPAPI), so the file is useless on another account or machine. A phone whose entry cannot be read has to pair
/// again; the others stay.
/// </summary>
/// <param name="path">Full path of the file.</param>
/// <param name="protect">Protects a key for the current user.</param>
/// <param name="unprotect">Opens a protected key.</param>
/// <param name="logger">Logger.</param>
public sealed class JsonPairedAppDevices(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect, ILogger logger) : IPairedAppDevices
{
    private readonly string _path = path;
    private readonly Func<byte[], byte[]> _protect = protect;
    private readonly Func<byte[], byte[]> _unprotect = unprotect;
    private readonly ILogger _logger = logger;
    private readonly Lock _lock = new();
    private List<PairedAppDevice>? _devices;
    private int _lost;
    private StoredFileState _state;

    /// <inheritdoc/>
    public IReadOnlyList<PairedAppDevice> All
    {
        get
        {
            lock (_lock)
            {
                return [.. Load()];
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether phones were lost with a damaged file or entry and have to pair again.
    /// </summary>
    public bool PhonesLost
    {
        get
        {
            lock (_lock)
            {
                Load();
                return _lost > 0 || _state is StoredFileState.Damaged or StoredFileState.Unreadable;
            }
        }
    }

    /// <inheritdoc/>
    public void Save(PairedAppDevice device)
    {
        lock (_lock)
        {
            var devices = Load();
            devices.RemoveAll(d => d.DeviceId == device.DeviceId);
            devices.Add(device);
            Write(devices);
        }
    }

    /// <inheritdoc/>
    public void Remove(string deviceId)
    {
        lock (_lock)
        {
            var devices = Load();

            if (devices.RemoveAll(d => d.DeviceId == deviceId) > 0)
            {
                Write(devices);
            }
        }
    }

    private List<PairedAppDevice> Load()
    {
        if (_devices is not null)
        {
            return _devices;
        }

        var (entries, state) = SafeFile.Read(_path, bytes => JsonSerializer.Deserialize<List<JsonElement>>(bytes));
        _state = state;
        _devices = [];

        if (state is not (StoredFileState.Good or StoredFileState.Missing))
        {
            _logger.LogError("The list of paired phones was damaged: {State}", state);
        }

        foreach (var entry in entries ?? [])
        {
            if (Open(entry) is { } device)
            {
                _devices.Add(device);
            }
            else
            {
                _lost++;
                _logger.LogError("A paired phone's entry could not be read; that phone has to pair again");
            }
        }

        return _devices;
    }

    private PairedAppDevice? Open(JsonElement entry)
    {
        try
        {
            return entry.Deserialize<StoredDevice>() is { DeviceId: not null, ProtectedKey: not null } device
                ? new PairedAppDevice(device.DeviceId, device.Name ?? string.Empty, _unprotect(Convert.FromBase64String(device.ProtectedKey)), device.CertificateSha256 ?? string.Empty, device.Platform)
                : null;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private void Write(List<PairedAppDevice> devices)
    {
        var stored = devices.Select(d => new StoredDevice(d.DeviceId, d.Name, Convert.ToBase64String(_protect(d.BleKey)), d.CertificateSha256, d.Platform)).ToList();

        try
        {
            SafeFile.Write(_path, JsonSerializer.Serialize(stored));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Saving paired app devices failed");
        }
    }

    private sealed record StoredDevice(string? DeviceId, string? Name, string? ProtectedKey, string? CertificateSha256, DevicePlatform Platform = DevicePlatform.Unspecified);
}
