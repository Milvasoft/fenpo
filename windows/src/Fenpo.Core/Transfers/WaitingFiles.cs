using System.Text.Json;
using Fenpo.Core.Storage;

namespace Fenpo.Core.Transfers;

/// <summary>
/// Files the user sent while the phone was away.
/// </summary>
/// <param name="Id">Id in the list.</param>
/// <param name="Paths">Files on the PC.</param>
/// <param name="At">When they were sent.</param>
/// <param name="Phone">The phone they are for; null in a list from before several phones worked at the same time.</param>
public sealed record WaitingSend(string Id, IReadOnlyList<string> Paths, DateTimeOffset At, string? Phone = null);

/// <summary>
/// Keeps files for a phone that is away until it comes back, also over a restart. Only their paths are stored.
/// </summary>
public sealed class WaitingFiles
{
    private readonly string _path;
    private readonly Lock _lock = new();
    private readonly List<WaitingSend> _waiting;

    /// <summary>
    /// Initializes a new instance of the <see cref="WaitingFiles"/> class.
    /// </summary>
    /// <param name="path">File the list is stored in.</param>
    public WaitingFiles(string path)
    {
        _path = path;
        _waiting = SafeFile.Read(path, bytes => JsonSerializer.Deserialize<List<WaitingSend>>(bytes)).Value ?? [];
    }

    /// <summary>
    /// Gets what waits, oldest first.
    /// </summary>
    public IReadOnlyList<WaitingSend> All
    {
        get
        {
            lock (_lock)
            {
                return [.. _waiting];
            }
        }
    }

    /// <summary>
    /// Adds files.
    /// </summary>
    /// <param name="paths">Files on the PC.</param>
    /// <param name="at">Now.</param>
    /// <param name="phone">The phone they are for.</param>
    /// <returns>The new entry.</returns>
    public WaitingSend Add(IReadOnlyList<string> paths, DateTimeOffset at, string? phone = null)
    {
        var entry = new WaitingSend(Guid.NewGuid().ToString(), paths, at, phone);

        lock (_lock)
        {
            _waiting.Add(entry);
            Save();
        }

        return entry;
    }

    /// <summary>
    /// Takes an entry out, to send it or because the user gave up on it.
    /// </summary>
    /// <param name="id">Entry.</param>
    /// <returns>The entry, or null when it is gone already.</returns>
    public WaitingSend? Take(string id)
    {
        lock (_lock)
        {
            if (_waiting.Find(w => w.Id == id) is not { } entry)
            {
                return null;
            }

            _waiting.Remove(entry);
            Save();
            return entry;
        }
    }

    /// <summary>
    /// Puts files before all others that wait.
    /// </summary>
    /// <param name="id">Id of the entry.</param>
    /// <returns>False when there is no such entry.</returns>
    public bool MoveFirst(string id)
    {
        lock (_lock)
        {
            if (_waiting.Find(w => w.Id == id) is not { } entry)
            {
                return false;
            }

            _waiting.Remove(entry);
            _waiting.Insert(0, entry);
            Save();
            return true;
        }
    }

    // The list holds while Fenpo runs even when the disk refuses it.
    private void Save()
    {
        try
        {
            SafeFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(_waiting));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
