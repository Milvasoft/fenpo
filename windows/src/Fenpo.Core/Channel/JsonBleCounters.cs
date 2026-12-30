using System.Text.Json;
using Fenpo.Core.Storage;
using Microsoft.Extensions.Logging;

namespace Fenpo.Core.Channel;

/// <summary>
/// BLE channel nonce counters in a JSON file. Send counters are reserved in blocks and the block end is saved before any
/// counter from it is used, so a crash can skip counters but never repeat one. The last counter accepted from each phone
/// is saved with every message. The file has no copy: older counters would repeat nonces. When it is lost while phones
/// are paired, those phones have to pair again, which gives them a new key and new counters.
/// </summary>
/// <param name="path">Full path of the file.</param>
/// <param name="hasPairedPhones">Tells whether any phone is paired.</param>
/// <param name="logger">Logger.</param>
public sealed class JsonBleCounters(string path, Func<bool> hasPairedPhones, ILogger logger) : IBleCounters
{
    private const ulong _block = 1000;

    private readonly string _path = path;
    private readonly Func<bool> _hasPairedPhones = hasPairedPhones;
    private readonly ILogger _logger = logger;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, ulong> _nextSend = [];
    private Counters? _saved;

    /// <inheritdoc/>
    public ulong NextSend(string deviceId)
    {
        lock (_lock)
        {
            var saved = Load();
            ThrowIfLost(saved, deviceId);
            var reserved = saved.SendReserved.GetValueOrDefault(deviceId);

            // Start after everything a previous run could have used.
            var next = _nextSend.TryGetValue(deviceId, out var value) ? value : reserved + 1;

            if (next > reserved)
            {
                Save(saved, () => saved.SendReserved[deviceId] = next + _block, () => Restore(saved.SendReserved, deviceId, reserved));
            }

            _nextSend[deviceId] = next + 1;
            return next;
        }
    }

    /// <inheritdoc/>
    public bool TryAcceptReceived(string deviceId, ulong counter)
    {
        lock (_lock)
        {
            var saved = Load();
            ThrowIfLost(saved, deviceId);

            if (saved.Received.TryGetValue(deviceId, out var last) && counter <= last)
            {
                return false;
            }

            Save(saved, () => saved.Received[deviceId] = counter, () => Restore(saved.Received, deviceId, last));
            return true;
        }
    }

    /// <inheritdoc/>
    public void Reset(string deviceId)
    {
        lock (_lock)
        {
            var saved = Load();
            saved.SendReserved[deviceId] = 0;
            saved.Received.Remove(deviceId);
            _nextSend.Remove(deviceId);
            Write(saved);
        }
    }

    /// <inheritdoc/>
    public bool IsLost(string deviceId)
    {
        lock (_lock)
        {
            try
            {
                return IsLost(Load(), deviceId);
            }
            catch (IOException)
            {
                // Not known now. Using the counters fails the same way until the file can be read.
                return false;
            }
        }
    }

    // In a file started after a loss, only phones paired since then have an entry.
    private static bool IsLost(Counters saved, string deviceId) => saved.StartedAfterLoss && !saved.SendReserved.ContainsKey(deviceId);

    private static void ThrowIfLost(Counters saved, string deviceId)
    {
        if (IsLost(saved, deviceId))
        {
            throw new BleCountersLostException();
        }
    }

    private static void Restore(Dictionary<string, ulong> counters, string deviceId, ulong before)
    {
        if (before == 0)
        {
            counters.Remove(deviceId);
        }
        else
        {
            counters[deviceId] = before;
        }
    }

    private Counters Load()
    {
        if (_saved is not null)
        {
            return _saved;
        }

        var (counters, state) = SafeFile.Read(_path, bytes => JsonSerializer.Deserialize<Counters>(bytes) is { SendReserved: not null, Received: not null } read ? read : null, useCopy: false);

        if (state == StoredFileState.Unreadable)
        {
            throw new IOException("BLE counters cannot be read now");
        }

        // Starting over would reuse nonces with the keys still in use (FNP-WIN-08). Without paired phones there are none.
        if (counters is null && _hasPairedPhones())
        {
            _logger.LogWarning("No BLE counters ({State}); phones paired before this have to pair again", state);
            counters = new Counters { StartedAfterLoss = true };
        }

        return _saved = counters ?? new Counters();
    }

    // A counter that could not be saved was not given out.
    private void Save(Counters counters, Action change, Action undo)
    {
        change();

        try
        {
            Write(counters);
        }
        catch
        {
            undo();
            throw;
        }
    }

    private void Write(Counters counters)
    {
        try
        {
            SafeFile.Write(_path, JsonSerializer.Serialize(counters), keepCopy: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(exception, "Saving BLE counters failed");
            throw;
        }
    }

    private sealed class Counters
    {
        public Dictionary<string, ulong> SendReserved { get; set; } = [];

        public Dictionary<string, ulong> Received { get; set; } = [];

        public bool StartedAfterLoss { get; set; }
    }
}

/// <summary>
/// The nonce counters of a phone's Bluetooth key are lost, so nothing can be sent or accepted with that key any more.
/// </summary>
public sealed class BleCountersLostException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BleCountersLostException"/> class.
    /// </summary>
    public BleCountersLostException()
        : base("The phone's Bluetooth counters are lost; it has to pair again")
    {
    }
}
