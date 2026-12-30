using System.Security.Cryptography;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Sync;

/// <summary>
/// How a run of a synced folder ended.
/// </summary>
public enum SyncEnd
{
    /// <summary>Both sides are the same.</summary>
    Done,

    /// <summary>Some files were not brought over; the next run tries again.</summary>
    Partly,

    /// <summary>The phone's folder could not be read.</summary>
    NoPhone,

    /// <summary>So many files would go away that the user has to say yes.</summary>
    Asks,
}

/// <summary>
/// Outcome of a run.
/// </summary>
/// <param name="End">How it ended.</param>
/// <param name="ToPhone">Files the phone got.</param>
/// <param name="ToPc">Files the PC got.</param>
/// <param name="Deleted">Files that went away on one side, or that would.</param>
/// <param name="Conflicts">Files that changed on both sides and are there twice now.</param>
/// <param name="LeftOut">Files of the phone Windows cannot have.</param>
public sealed record SyncResult(SyncEnd End, int ToPhone = 0, int ToPc = 0, int Deleted = 0, int Conflicts = 0, int LeftOut = 0);

/// <summary>
/// Keeps a folder of the phone and one of the PC the same, in both directions. Nothing is overwritten without a way back:
/// what the PC loses goes to the Recycle Bin, and a file that changed on both sides is kept twice.
/// </summary>
/// <param name="phone">The phone.</param>
/// <param name="discard">Puts a file of the PC into the Recycle Bin.</param>
public sealed class FolderSync(ISyncPhone phone, Func<string, Task> discard)
{
    private const int _filesAtOnce = 100;

    private readonly ISyncPhone _phone = phone;
    private readonly Func<string, Task> _discard = discard;

    /// <summary>
    /// Brings both sides together.
    /// </summary>
    /// <param name="root">The PC's folder; it must exist.</param>
    /// <param name="phoneRoot">The phone's path.</param>
    /// <param name="record">What was the same last time; it is updated.</param>
    /// <param name="save">Saves the record; called after every step, so a broken connection costs little.</param>
    /// <param name="deleteMany">The user said yes to many deletions.</param>
    /// <param name="progress">Gets how many files were moved.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>How it went.</returns>
    /// <exception cref="IOException">The PC's folder cannot be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">The PC's folder cannot be read or written.</exception>
    public async Task<SyncResult> RunAsync(string root, string phoneRoot, SyncRecord record, Action save, bool deleteMany = false, Action<int>? progress = null, CancellationToken cancellationToken = default)
    {
        record.Ready();

        if (await PhoneFolderScan.ReadAsync(_phone, phoneRoot, cancellationToken) is not { } there)
        {
            return new SyncResult(SyncEnd.NoPhone);
        }

        // After the phone, which takes longer: what changes here meanwhile is seen.
        var here = PcFolderScan.Read(root);
        var plan = SyncPlan.Make(record, here, there.Tree);

        if (plan.ManyDeletions > 0 && !deleteMany)
        {
            return new SyncResult(SyncEnd.Asks, Deleted: plan.ManyDeletions);
        }

        var workshop = Path.Combine(root, PcFolderScan.Workshop);

        try
        {
            var run = new Run(this, root, workshop, record, save, here, there, progress, cancellationToken);
            return await run.DoAsync(plan);
        }
        finally
        {
            Clear(workshop);
        }
    }

    private static void Clear(string workshop)
    {
        try
        {
            if (Directory.Exists(workshop))
            {
                Directory.Delete(workshop, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A virus scanner still reads in it; the next run clears it.
        }
    }

    private sealed class Run(FolderSync sync, string root, string workshop, SyncRecord record, Action save, SyncTree here, PhoneFolderScan there, Action<int>? progress, CancellationToken cancellationToken)
    {
        private int _toPhone;
        private int _toPc;
        private int _deleted;
        private int _conflicts;
        private bool _whole = true;

        public async Task<SyncResult> DoAsync(SyncPlan plan)
        {
            foreach (var path in plan.Forget)
            {
                record.Files.Remove(path);
            }

            // Deletions first, while what was just read is still true.
            await DeleteAsync(plan);
            await MakeFoldersAsync(plan);
            var different = await CompareAsync([.. plan.Compare, .. plan.KeepBoth]);
            var copies = new List<string>();

            foreach (var path in different)
            {
                if (SetAside(path) is { } copy)
                {
                    copies.Add(copy);
                    _conflicts++;
                }
                else
                {
                    _whole = false;
                }
            }

            // One that could not be set aside must not be replaced.
            await ToPcAsync([.. plan.ToPc, .. different.Where(p => !File.Exists(PathOf(p)))]);
            await ToPhoneAsync([.. plan.ToPhone, .. copies]);
            await DeleteFoldersAsync(plan);
            record.Folders = here.Folders.Where(there.Tree.Folders.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var gone in record.Refused.Keys.Where(k => !here.Files.ContainsKey(k)).ToList())
            {
                record.Refused.Remove(gone);
            }

            save();
            return new SyncResult(_whole ? SyncEnd.Done : SyncEnd.Partly, _toPhone, _toPc, _deleted, _conflicts, there.Tree.LeftOut);
        }

        private string PathOf(string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));

        // Whether the PC's file is still as it was when the run began.
        private bool IsAsRead(string path) => PcFolderScan.Stamp(PathOf(path)) is var now && (here.Files.TryGetValue(path, out var read) ? now == read : now is null);

        private async Task DeleteAsync(SyncPlan plan)
        {
            foreach (var path in plan.DeleteOnPc)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (IsAsRead(path) && await TryAsync(() => sync._discard(PathOf(path))) && !File.Exists(PathOf(path)))
                {
                    record.Files.Remove(path);
                    here.Files.Remove(path);
                    _deleted++;
                }
                else
                {
                    _whole = false;
                }
            }

            foreach (var path in plan.DeleteOnPhone)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!File.Exists(PathOf(path)) && await sync._phone.ChangeAsync(FileChangeKind.Delete, there.Paths[path], string.Empty) is not null)
                {
                    record.Files.Remove(path);
                    there.Tree.Files.Remove(path);
                    _deleted++;
                }
                else
                {
                    _whole = false;
                }
            }

            save();
        }

        private async Task MakeFoldersAsync(SyncPlan plan)
        {
            foreach (var path in plan.FoldersToPc)
            {
                await TryAsync(() =>
                {
                    Directory.CreateDirectory(PathOf(path));
                    here.Folders.Add(path);
                    return Task.CompletedTask;
                });
            }

            foreach (var path in plan.FoldersToPhone)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = SyncTree.NameOf(path);

                if (there.Paths.TryGetValue(SyncTree.ParentOf(path), out var parent) && await sync._phone.ChangeAsync(FileChangeKind.CreateFolder, parent, name) is { } made && made.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    there.Paths[path] = made.Path;
                    there.Tree.Folders.Add(path);
                }
                else
                {
                    _whole = false;
                }
            }
        }

        // Files that are new or changed on both sides, e.g. when a folder is synced that was copied by hand before.
        private async Task<List<string>> CompareAsync(List<string> paths)
        {
            var different = paths.Where(p => here.Files[p].Size != there.Tree.Files[p].Size && there.Tree.Files[p].Size > 0).ToList();

            foreach (var (path, arrived) in await FetchAsync([.. paths.Except(different)]))
            {
                if (IsAsRead(path) && await SameAsync(arrived, PathOf(path)))
                {
                    record.Files[path] = new SyncedFile(here.Files[path], there.Tree.Files[path]);
                }
                else
                {
                    different.Add(path);
                }
            }

            save();
            return different;
        }

        // The PC's version of a file that changed on both sides gets a name of its own.
        private string? SetAside(string path)
        {
            var name = SyncTree.NameOf(path);
            var stem = Path.GetFileNameWithoutExtension(name);
            var folder = SyncTree.ParentOf(path);
            var copy = SyncTree.Join(folder, $"{stem} (PC){Path.GetExtension(name)}");

            for (var number = 2; Path.Exists(PathOf(copy)) || there.Paths.ContainsKey(copy); number++)
            {
                copy = SyncTree.Join(folder, $"{stem} (PC {number}){Path.GetExtension(name)}");
            }

            try
            {
                File.Move(PathOf(path), PathOf(copy));
                here.Files.Remove(path);
                here.Files[copy] = PcFolderScan.Stamp(PathOf(copy)) ?? default;
                record.Files.Remove(path);
                return copy;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private async Task ToPcAsync(List<string> paths)
        {
            foreach (var folder in paths.GroupBy(SyncTree.ParentOf, StringComparer.OrdinalIgnoreCase))
            {
                foreach (var files in folder.Chunk(_filesAtOnce))
                {
                    foreach (var (path, arrived) in await FetchAsync(files))
                    {
                        var target = PathOf(path);

                        // Only its time changed, as when the phone looked through its media.
                        if (IsAsRead(path) && await SameAsync(arrived, target))
                        {
                            record.Files[path] = new SyncedFile(here.Files[path], there.Tree.Files[path]);
                            continue;
                        }

                        // Changed here in the meantime: the next run sees that both did.
                        if (!IsAsRead(path) || (File.Exists(target) && !await TryAsync(() => sync._discard(target))) || File.Exists(target) || !await TryAsync(() => Place(arrived, target, there.Tree.Files[path].Modified)))
                        {
                            _whole = false;
                            continue;
                        }

                        here.Files[path] = PcFolderScan.Stamp(target) ?? default;
                        record.Files[path] = new SyncedFile(here.Files[path], there.Tree.Files[path]);
                        _toPc++;
                        progress?.Invoke(_toPhone + _toPc);
                    }

                    save();
                }
            }
        }

        private static Task Place(string arrived, string target, long modified)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            if (modified > 0)
            {
                File.SetLastWriteTimeUtc(arrived, DateTimeOffset.FromUnixTimeMilliseconds(modified).UtcDateTime);
            }

            File.Move(arrived, target);
            return Task.CompletedTask;
        }

        // Files of one folder at a time, so that no two have the same name.
        private async Task<List<(string Path, string Arrived)>> FetchAsync(IReadOnlyList<string> paths)
        {
            var all = new List<(string, string)>();

            foreach (var files in paths.GroupBy(SyncTree.ParentOf, StringComparer.OrdinalIgnoreCase).SelectMany(g => g.Chunk(_filesAtOnce)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var folder = Path.Combine(workshop, Guid.NewGuid().ToString("N"));
                File.SetAttributes(Directory.CreateDirectory(workshop).FullName, FileAttributes.Hidden | FileAttributes.Directory);
                Directory.CreateDirectory(folder);
                var arrived = await sync._phone.FetchAsync([.. files.Select(f => there.Paths[f])], folder, cancellationToken);

                foreach (var path in files)
                {
                    var file = arrived.FirstOrDefault(a => Path.GetFileName(a).Equals(SyncTree.NameOf(path), StringComparison.OrdinalIgnoreCase));
                    var size = there.Tree.Files[path].Size;

                    if (file is not null && (size == 0 || PcFolderScan.Stamp(file)?.Size == size))
                    {
                        all.Add((path, file));
                    }
                    else
                    {
                        _whole = false;
                    }
                }
            }

            return all;
        }

        private async Task ToPhoneAsync(List<string> paths)
        {
            foreach (var folder in paths.GroupBy(SyncTree.ParentOf, StringComparer.OrdinalIgnoreCase))
            {
                if (!there.Paths.TryGetValue(folder.Key, out var phoneFolder))
                {
                    _whole = false;
                    continue;
                }

                foreach (var files in folder.Chunk(_filesAtOnce))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await SendAsync(folder.Key, phoneFolder, files);
                    save();
                }
            }
        }

        private async Task SendAsync(string folder, string phoneFolder, string[] files)
        {
            var going = new Dictionary<string, SyncStamp>(StringComparer.OrdinalIgnoreCase);
            var old = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in files)
            {
                // Open in a program that lets nobody read it, or gone: the next run.
                if (!CanRead(PathOf(path)) || PcFolderScan.Stamp(PathOf(path)) is not { } stamp)
                {
                    _whole = false;
                    continue;
                }

                // The phone replaces nothing. Its old version is set aside until the new one is there.
                if (there.Tree.Files.ContainsKey(path))
                {
                    if (await sync._phone.ChangeAsync(FileChangeKind.Rename, there.Paths[path], SyncTree.NameOf(path) + PhoneFolderScan.Old) is not { } aside)
                    {
                        _whole = false;
                        continue;
                    }

                    old[path] = aside.Path;
                }

                going[path] = stamp;
            }

            if (going.Count == 0)
            {
                return;
            }

            _whole &= await sync._phone.SendAsync([.. going.Keys.Select(PathOf)], phoneFolder, cancellationToken);

            // Without an answer the old versions stay aside; the next run finds them.
            if (await sync._phone.ListAsync(phoneFolder, cancellationToken) is not { } listing)
            {
                _whole = false;
                return;
            }

            var names = listing.Entries.Where(e => !e.IsFolder).DistinctBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
            var strangers = listing.Entries.Where(e => !e.IsFolder && !e.Name.EndsWith(PhoneFolderScan.Old, StringComparison.OrdinalIgnoreCase) && !there.Paths.ContainsKey(SyncTree.Join(folder, e.Name)) && !going.ContainsKey(SyncTree.Join(folder, e.Name))).ToList();

            foreach (var (path, stamp) in going)
            {
                if (names.TryGetValue(SyncTree.NameOf(path), out var entry) && ((long)entry.Size == stamp.Size || entry.Size == 0))
                {
                    there.Paths[path] = entry.Path;
                    there.Tree.Files[path] = PhoneFolderScan.Stamp(entry);
                    record.Files[path] = new SyncedFile(stamp, there.Tree.Files[path]);
                    record.Refused.Remove(path);
                    _toPhone++;
                    progress?.Invoke(_toPhone + _toPc);

                    if (old.TryGetValue(path, out var aside))
                    {
                        await sync._phone.ChangeAsync(FileChangeKind.Delete, aside, string.Empty);
                    }

                    continue;
                }

                _whole = false;

                // The phone gave it another name. It would come back as a new file and go out again, for ever.
                if (strangers.FirstOrDefault(s => (long)s.Size == stamp.Size && s.Name.StartsWith(Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase)) is { } renamed)
                {
                    strangers.Remove(renamed);
                    await sync._phone.ChangeAsync(FileChangeKind.Delete, renamed.Path, string.Empty);
                    record.Refused[path] = stamp;
                }

                if (old.TryGetValue(path, out var before))
                {
                    await sync._phone.ChangeAsync(FileChangeKind.Rename, before, SyncTree.NameOf(path));
                }
            }
        }

        private async Task DeleteFoldersAsync(SyncPlan plan)
        {
            foreach (var path in plan.DeleteFoldersOnPc)
            {
                // Only an empty one: what came into it meanwhile stays.
                await TryAsync(() =>
                {
                    Directory.Delete(PathOf(path));
                    here.Folders.Remove(path);
                    return Task.CompletedTask;
                });
            }

            foreach (var path in plan.DeleteFoldersOnPhone)
            {
                if (await sync._phone.ListAsync(there.Paths[path], cancellationToken) is { Entries.Count: 0, LeftOut: 0 } && await sync._phone.ChangeAsync(FileChangeKind.Delete, there.Paths[path], string.Empty) is not null)
                {
                    there.Tree.Folders.Remove(path);
                }
                else
                {
                    _whole = false;
                }
            }
        }

        private async Task<bool> TryAsync(Func<Task> action)
        {
            try
            {
                await action();
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _whole = false;
                return false;
            }
        }

        private static bool CanRead(string path)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private async Task<bool> SameAsync(string first, string second)
        {
            try
            {
                await using var a = File.OpenRead(first);
                await using var b = File.OpenRead(second);

                if (a.Length != b.Length)
                {
                    return false;
                }

                var one = await SHA256.HashDataAsync(a, cancellationToken);
                var other = await SHA256.HashDataAsync(b, cancellationToken);
                return one.AsSpan().SequenceEqual(other);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
