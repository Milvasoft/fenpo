using System.Collections.Concurrent;
using Fenpo.Core.Settings;
using Fenpo.Core.Sync;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Windows.Storage;

namespace Fenpo.App.Services;

/// <summary>
/// What a synced folder is doing.
/// </summary>
public enum SyncState
{
    /// <summary>Waits for the phone.</summary>
    Waiting,

    /// <summary>Files are on the way.</summary>
    Running,

    /// <summary>Both sides are the same.</summary>
    Done,

    /// <summary>Some files were left for the next time.</summary>
    Partly,

    /// <summary>The user has to agree to many deletions.</summary>
    Asks,

    /// <summary>The PC's folder is not there.</summary>
    NoPcFolder,

    /// <summary>The phone's folder cannot be read or changed.</summary>
    NoPhoneFolder,

    /// <summary>There are too many files.</summary>
    TooLarge,
}

/// <summary>
/// State of a synced folder.
/// </summary>
/// <param name="State">What it is doing.</param>
/// <param name="At">Since when.</param>
/// <param name="Result">How the last run went.</param>
/// <param name="Moved">Files moved in the running one.</param>
public sealed record SyncStatus(SyncState State, DateTimeOffset At, SyncResult? Result = null, int Moved = 0);

/// <summary>
/// Keeps folders of an Android phone and folders of the PC the same while the phone is connected over Wi‑Fi: soon after a
/// change on the PC, and every few minutes for changes on the phone.
/// </summary>
/// <param name="channel">Channels to the phone.</param>
/// <param name="folders">The phone's folders.</param>
/// <param name="transfers">Moves files.</param>
/// <param name="settings">Settings store.</param>
/// <param name="storage">Private files of Fenpo.</param>
/// <param name="logger">Logger.</param>
public sealed class FolderSyncService(PhoneChannel channel, PhoneFolderService folders, FileTransferService transfers, ISettingsStore settings, PrivateStorage storage, ILogger<FolderSyncService> logger) : IHostedService, IDisposable
{
    private static readonly TimeSpan _every = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _afterChange = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan _afterConnect = TimeSpan.FromSeconds(15);

    private readonly PhoneChannel _channel = channel;
    private readonly PhoneFolderService _folders = folders;
    private readonly FileTransferService _transfers = transfers;
    private readonly ISettingsStore _settings = settings;
    private readonly PrivateStorage _storage = storage;
    private readonly ILogger<FolderSyncService> _logger = logger;
    private readonly ConcurrentDictionary<string, SyncStatus> _states = new();
    private readonly ConcurrentDictionary<string, FileSystemWatcher> _watchers = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();
    private readonly SemaphoreSlim _one = new(1);
    private readonly CancellationTokenSource _stop = new();
    private Timer? _timer;
    private int _wereThere;

    /// <summary>
    /// Raised on a background thread when a synced folder or its state changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the synced folders.
    /// </summary>
    public IReadOnlyList<SyncedPair> Pairs => _settings.Current.SyncedFolders;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _timer = new Timer(_ => _ = SyncAllAsync());
        Pairs.ToList().ForEach(Watch);
        _channel.Changed += (sender, e) => OnChannelChanged();
        OnChannelChanged();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _stop.Cancel();
        _timer?.Dispose();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _timer?.Dispose();
        _watchers.Values.ToList().ForEach(w => w.Dispose());
    }

    /// <summary>
    /// Gets what a synced folder is doing.
    /// </summary>
    /// <param name="id">The pair.</param>
    /// <returns>Its state.</returns>
    public SyncStatus StatusOf(string id) => _states.GetValueOrDefault(id) ?? new SyncStatus(SyncState.Waiting, DateTimeOffset.Now);

    /// <summary>
    /// Starts to keep two folders the same.
    /// </summary>
    /// <param name="phonePath">The phone's folder.</param>
    /// <param name="name">Its name.</param>
    /// <param name="pcFolder">The PC's folder.</param>
    /// <returns>What is wrong, if it was not added.</returns>
    public PairProblem Add(string phonePath, string name, string pcFolder)
    {
        if (_channel.Phone is not { } phone)
        {
            return PairProblem.None;
        }

        var pair = new SyncedPair(Guid.NewGuid().ToString("N"), phone.DeviceId, phonePath, name, pcFolder);
        string[] wide = [Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)];
        var problem = SyncedPairs.Check(Pairs, pair, wide);

        if (problem == PairProblem.None)
        {
            _settings.Update(s => s with { SyncedFolders = [.. s.SyncedFolders, pair] });
            Watch(pair);
            _logger.LogInformation("A folder is synced from now on; {Count} in all", Pairs.Count);
            Changed?.Invoke(this, EventArgs.Empty);
            OnChannelChanged();
            _ = SyncAsync(pair);
        }

        return problem;
    }

    /// <summary>
    /// Ends syncing two folders; both keep their files.
    /// </summary>
    /// <param name="id">The pair.</param>
    public void Remove(string id)
    {
        _settings.Update(s => s with { SyncedFolders = [.. s.SyncedFolders.Where(p => p.Id != id)] });

        if (_running.TryGetValue(id, out var running))
        {
            running.Cancel();
        }

        if (_watchers.TryRemove(id, out var watcher))
        {
            watcher.Dispose();
        }

        _states.TryRemove(id, out _);
        _storage.Open<SyncRecord>(FileOf(id)).Delete();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Syncs a folder now.
    /// </summary>
    /// <param name="id">The pair.</param>
    /// <param name="deleteMany">The user agreed to many deletions.</param>
    public void SyncNow(string id, bool deleteMany = false)
    {
        if (Pairs.FirstOrDefault(p => p.Id == id) is { } pair)
        {
            _ = SyncAsync(pair, deleteMany);
        }
    }

    /// <summary>
    /// After many deletions the user did not want: forgets what both sides had, so the files come back from the other side.
    /// </summary>
    /// <param name="id">The pair.</param>
    public void BringBack(string id)
    {
        _storage.Open<SyncRecord>(FileOf(id)).Delete();
        SyncNow(id);
    }

    private static string FileOf(string id) => $"sync-{id}";

    private bool Reaches(SyncedPair pair) => _settings.Current.IsOn(AppPart.Files) && _folders.Reaches(pair.PhoneId);

    private void OnChannelChanged()
    {
        // One more phone that came starts the wait anew.
        var count = Pairs.Select(p => p.PhoneId).Distinct().Count(_folders.Reaches);

        if (Interlocked.Exchange(ref _wereThere, count) is var before && before == count)
        {
            return;
        }

        var there = count > 0;

        // The others go on as they were when one of several left.
        if (there && count < before)
        {
            return;
        }

        try
        {
            _timer?.Change(there ? _afterConnect : Timeout.InfiniteTimeSpan, there ? _every : Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Fenpo is closing.
        }
    }

    private void Watch(SyncedPair pair)
    {
        if (!Directory.Exists(pair.PcFolder))
        {
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(pair.PcFolder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            var wait = new Timer(_ => _ = SyncAsync(pair));

            void Later(object sender, FileSystemEventArgs e)
            {
                // What a run does itself is no change of the user.
                if (!_running.ContainsKey(pair.Id) && !e.FullPath.Contains(PcFolderScan.Workshop, StringComparison.Ordinal))
                {
                    try
                    {
                        wait.Change(_afterChange, Timeout.InfiniteTimeSpan);
                    }
                    catch (ObjectDisposedException)
                    {
                        // The pair was just removed.
                    }
                }
            }

            watcher.Changed += Later;
            watcher.Created += Later;
            watcher.Deleted += Later;
            watcher.Renamed += Later;
            watcher.Disposed += (sender, e) => wait.Dispose();
            watcher.EnableRaisingEvents = true;
            _watchers[pair.Id] = watcher;
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // The regular run finds the changes.
            _logger.LogWarning("A synced folder cannot be watched: {Reason}", exception.Message);
        }
    }

    private async Task SyncAllAsync()
    {
        foreach (var pair in Pairs)
        {
            await SyncAsync(pair);
        }
    }

    private async Task SyncAsync(SyncedPair pair, bool deleteMany = false)
    {
        if (!Reaches(pair))
        {
            return;
        }

        try
        {
            await _one.WaitAsync(_stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _running[pair.Id] = stop;

        try
        {
            // Removed while it waited.
            if (Pairs.All(p => p.Id != pair.Id) || !Reaches(pair))
            {
                return;
            }

            var before = StatusOf(pair.Id);

            if (!Directory.Exists(pair.PcFolder))
            {
                Set(pair, new SyncStatus(SyncState.NoPcFolder, DateTimeOffset.Now));
                return;
            }

            if (!_watchers.ContainsKey(pair.Id))
            {
                Watch(pair);
            }

            var file = _storage.Open<SyncRecord>(FileOf(pair.Id));
            var record = file.Read() ?? new SyncRecord();
            var sync = new FolderSync(new Phone(this, pair.PhoneId), DiscardAsync);
            var result = await sync.RunAsync(pair.PcFolder, pair.PhonePath, record, () => file.Write(record), deleteMany, moved => Set(pair, before with { State = SyncState.Running, Moved = moved }), stop.Token);

            Set(pair, new SyncStatus(
                result.End switch
                {
                    SyncEnd.Done => SyncState.Done,
                    SyncEnd.Partly => SyncState.Partly,
                    SyncEnd.Asks => SyncState.Asks,
                    _ => Reaches(pair) ? SyncState.NoPhoneFolder : SyncState.Waiting,
                },
                DateTimeOffset.Now,
                result));

            if (result.End is not SyncEnd.Done || result.ToPhone + result.ToPc + result.Deleted > 0)
            {
                _logger.LogInformation("Folder synced: {Result}", result);
            }
        }
        catch (OperationCanceledException)
        {
            // Removed, or Fenpo closes.
        }
        catch (SyncTooLargeException)
        {
            Set(pair, new SyncStatus(SyncState.TooLarge, DateTimeOffset.Now));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Syncing a folder failed: {Reason}", exception.Message);
            Set(pair, new SyncStatus(SyncState.Partly, DateTimeOffset.Now));
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Syncing a folder failed");
            Set(pair, new SyncStatus(SyncState.Partly, DateTimeOffset.Now));
        }
        finally
        {
            _running.TryRemove(pair.Id, out _);
            _one.Release();
        }
    }

    private void Set(SyncedPair pair, SyncStatus status)
    {
        if (Pairs.Any(p => p.Id == pair.Id))
        {
            _states[pair.Id] = status;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // Default sends to the Recycle Bin where the drive has one.
    private static async Task DiscardAsync(string path)
    {
        try
        {
            await (await StorageFile.GetFileFromPathAsync(path)).DeleteAsync(StorageDeleteOption.Default);
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or FileNotFoundException)
        {
            throw new IOException("The file could not be moved to the Recycle Bin", exception);
        }
    }

    // One phone's folders, shown or not; once it left nothing is asked any more.
    private sealed class Phone(FolderSyncService service, string id) : ISyncPhone
    {
        private bool IsThere => service._folders.Reaches(id);

        public async Task<FolderListing?> ListAsync(string path, CancellationToken cancellationToken) => IsThere ? (await service._folders.ListAsync(path, cancellationToken, id)).Listing : null;

        public async Task<IReadOnlyList<string>> FetchAsync(IReadOnlyList<string> paths, string folder, CancellationToken cancellationToken) => IsThere ? await service._folders.FetchAsync(paths, folder, listed: false, cancellationToken, id) : [];

        public async Task<bool> SendAsync(IReadOnlyList<string> files, string folder, CancellationToken cancellationToken) => IsThere && await service._transfers.SendQuietlyAsync(id, files, folder, cancellationToken);

        public async Task<FolderEntry?> ChangeAsync(FileChangeKind kind, string path, string name) => IsThere && await service._folders.ChangeItemAsync(kind, path, name, id) is { Ok: true } result ? result.Entry ?? new FolderEntry() : null;
    }
}
