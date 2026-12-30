using System.Text.Json;
using Fenpo.Core.Storage;
using Microsoft.Extensions.Logging;

namespace Fenpo.Core.Peers;

/// <summary>
/// Another PC of the user with Fenpo on it (protocol/README.md, Two PCs), and what it may do here.
/// </summary>
/// <param name="DeviceId">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="CertificateSha256">SHA-256 of its TLS certificate, lower-case hex; what it is recognised by.</param>
public sealed record PairedPc(string DeviceId, string Name, string CertificateSha256)
{
    /// <summary>
    /// Gets where it was reached last, like "192.168.1.14:53113".
    /// </summary>
    public IReadOnlyList<string> Addresses { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether its mouse and keyboard may be used here.
    /// </summary>
    public bool MayControl { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether it may show this PC's screen. Off until the user allows it.
    /// </summary>
    public bool MayWatch { get; init; }

    /// <summary>
    /// Gets a value indicating whether the clipboard is shared with it.
    /// </summary>
    public bool SharesClipboard { get; init; } = true;
}

/// <summary>
/// The user's other PCs, in a JSON file. Kept apart from the phones: a PC's certificate opens nothing a phone's does.
/// </summary>
/// <param name="path">Full path of the file.</param>
/// <param name="logger">Logger.</param>
public sealed class PairedPcs(string path, ILogger<PairedPcs> logger)
{
    private readonly string _path = path;
    private readonly ILogger<PairedPcs> _logger = logger;
    private readonly Lock _lock = new();
    private List<PairedPc>? _pcs;

    /// <summary>
    /// Raised after a PC was added, changed or removed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the PCs.
    /// </summary>
    public IReadOnlyList<PairedPc> All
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
    /// Gets a PC.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>The PC, or null.</returns>
    public PairedPc? Find(string deviceId) => All.FirstOrDefault(p => p.DeviceId == deviceId);

    /// <summary>
    /// Adds a PC, in place of one with the same id.
    /// </summary>
    /// <param name="pc">PC.</param>
    public void Save(PairedPc pc) => Change(pcs =>
    {
        pcs.RemoveAll(p => p.DeviceId == pc.DeviceId || p.CertificateSha256 == pc.CertificateSha256);
        pcs.Add(pc);
        return true;
    });

    /// <summary>
    /// Changes a PC that is still there.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="change">What to change.</param>
    public void Update(string deviceId, Func<PairedPc, PairedPc> change) => Change(pcs =>
    {
        var index = pcs.FindIndex(p => p.DeviceId == deviceId);

        if (index < 0 || change(pcs[index]) is var changed && changed == pcs[index])
        {
            return false;
        }

        pcs[index] = changed;
        return true;
    });

    /// <summary>
    /// Forgets a PC.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    public void Remove(string deviceId) => Change(pcs => pcs.RemoveAll(p => p.DeviceId == deviceId) > 0);

    private void Change(Func<List<PairedPc>, bool> change)
    {
        lock (_lock)
        {
            var pcs = Load();

            if (!change(pcs))
            {
                return;
            }

            try
            {
                SafeFile.Write(_path, JsonSerializer.Serialize(pcs));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception, "Saving the paired PCs failed");
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private List<PairedPc> Load()
    {
        if (_pcs is null)
        {
            var (stored, state) = SafeFile.Read(_path, bytes => JsonSerializer.Deserialize<List<PairedPc>>(bytes));

            if (state is not (StoredFileState.Good or StoredFileState.Missing))
            {
                _logger.LogError("The list of paired PCs was damaged: {State}", state);
            }

            _pcs = [.. (stored ?? []).Where(p => p is { DeviceId.Length: > 0, CertificateSha256.Length: 64 })];
        }

        return _pcs;
    }
}
