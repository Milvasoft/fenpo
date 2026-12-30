namespace Fenpo.Core.Sync;

/// <summary>
/// What has to happen so that both sides have the same files.
/// </summary>
public sealed class SyncPlan
{
    // Fewer than this are never asked about.
    private const int _fewDeletions = 10;

    /// <summary>Gets the files the phone should get.</summary>
    public List<string> ToPhone { get; } = [];

    /// <summary>Gets the files the PC should get.</summary>
    public List<string> ToPc { get; } = [];

    /// <summary>Gets the files that are new on both sides: the same, or two different ones.</summary>
    public List<string> Compare { get; } = [];

    /// <summary>Gets the files that changed on both sides; both are kept.</summary>
    public List<string> KeepBoth { get; } = [];

    /// <summary>Gets the files that were deleted on the PC.</summary>
    public List<string> DeleteOnPhone { get; } = [];

    /// <summary>Gets the files that were deleted on the phone.</summary>
    public List<string> DeleteOnPc { get; } = [];

    /// <summary>Gets the files that are gone on both sides.</summary>
    public List<string> Forget { get; } = [];

    /// <summary>Gets the folders the phone should get, outer ones first.</summary>
    public List<string> FoldersToPhone { get; } = [];

    /// <summary>Gets the folders the PC should get, outer ones first.</summary>
    public List<string> FoldersToPc { get; } = [];

    /// <summary>Gets the folders that go away on the phone, inner ones first.</summary>
    public List<string> DeleteFoldersOnPhone { get; } = [];

    /// <summary>Gets the folders that go away on the PC, inner ones first.</summary>
    public List<string> DeleteFoldersOnPc { get; } = [];

    /// <summary>
    /// Gets how many files would go away, when that is so many that the user should say yes first; else 0. A folder that
    /// was emptied by mistake must not empty the other side.
    /// </summary>
    public int ManyDeletions { get; private set; }

    /// <summary>
    /// Compares both sides with what they had in common.
    /// </summary>
    /// <param name="record">What was the same last time.</param>
    /// <param name="pc">The PC's side.</param>
    /// <param name="phone">The phone's side.</param>
    /// <returns>What to do.</returns>
    public static SyncPlan Make(SyncRecord record, SyncTree pc, SyncTree phone)
    {
        var plan = new SyncPlan();

        foreach (var path in record.Files.Keys.Concat(pc.Files.Keys).Concat(phone.Files.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            // A file here and a folder of that name there: neither can take the other's place.
            if (!pc.Folders.Contains(path) && !phone.Folders.Contains(path) && !pc.Ignores(path) && !phone.Ignores(path))
            {
                plan.Decide(path, record, pc, phone);
            }
        }

        plan.DecideFolders(record, pc, phone);
        var deletions = Math.Max(plan.DeleteOnPhone.Count, plan.DeleteOnPc.Count);
        plan.ManyDeletions = deletions > _fewDeletions && deletions * 2 > record.Files.Count ? deletions : 0;
        return plan;
    }

    private void Decide(string path, SyncRecord record, SyncTree pc, SyncTree phone)
    {
        SyncStamp? here = pc.Files.TryGetValue(path, out var p) ? p : null;
        SyncStamp? there = phone.Files.TryGetValue(path, out var t) ? t : null;

        if (!record.Files.TryGetValue(path, out var known))
        {
            var list = (here, there) switch
            {
                (not null, not null) => Compare,
                (null, _) => ToPc,
                _ when record.Refused.TryGetValue(path, out var refused) && refused == here => null,
                _ => ToPhone,
            };
            list?.Add(path);
            return;
        }

        var pcChanged = here != known.Pc;
        var phoneChanged = there != known.Phone;

        var next = (here, there) switch
        {
            (null, null) => Forget,
            _ when !pcChanged && !phoneChanged => null,
            (not null, not null) when pcChanged && phoneChanged => KeepBoth,

            // A change weighs more than a deletion: the file comes back.
            (null, _) => phoneChanged ? ToPc : DeleteOnPhone,
            (_, null) => pcChanged ? ToPhone : DeleteOnPc,
            _ => pcChanged ? ToPhone : ToPc,
        };
        next?.Add(path);
    }

    private void DecideFolders(SyncRecord record, SyncTree pc, SyncTree phone)
    {
        var goneOnPhone = Gone(record, pc, phone, DeleteOnPhone);
        var goneOnPc = Gone(record, phone, pc, DeleteOnPc);
        DeleteFoldersOnPhone.AddRange(goneOnPhone.OrderByDescending(f => f.Length));
        DeleteFoldersOnPc.AddRange(goneOnPc.OrderByDescending(f => f.Length));
        FoldersToPhone.AddRange(pc.Folders.Where(f => !phone.Folders.Contains(f) && !phone.Files.ContainsKey(f) && !goneOnPc.Contains(f)).OrderBy(f => f.Length));
        FoldersToPc.AddRange(phone.Folders.Where(f => !pc.Folders.Contains(f) && !pc.Files.ContainsKey(f) && !pc.Ignores(f) && !goneOnPhone.Contains(f)).OrderBy(f => f.Length));
    }

    // Folders that were deleted on one side and hold nothing on the other that stays.
    private static HashSet<string> Gone(SyncRecord record, SyncTree without, SyncTree with, List<string> deleted)
    {
        var goes = deleted.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stays = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Keep(string folder)
        {
            while (folder.Length > 0 && stays.Add(folder))
            {
                folder = SyncTree.ParentOf(folder);
            }
        }

        foreach (var file in with.Files.Keys.Where(f => !goes.Contains(f)))
        {
            Keep(SyncTree.ParentOf(file));
        }

        foreach (var folder in with.Kept.Concat(with.Folders.Where(f => without.Folders.Contains(f) || !record.Folders.Contains(f) || without.Ignores(f))))
        {
            Keep(folder);
        }

        return with.Folders.Where(f => !stays.Contains(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
