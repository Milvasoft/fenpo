using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Sync;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// A synced folder in the list.
/// </summary>
/// <param name="pair">The folders.</param>
/// <param name="status">What it is doing.</param>
/// <param name="text">The same in words.</param>
public sealed class SyncedPairViewModel(SyncedPair pair, SyncStatus status, string text)
{
    /// <summary>Gets the folders.</summary>
    public SyncedPair Pair { get; } = pair;

    /// <summary>Gets both folders in a line.</summary>
    public string Title { get; } = $"{pair.Name}  ↔  {pair.PcFolder}";

    /// <summary>Gets what it is doing.</summary>
    public string Text { get; } = text;

    /// <summary>Gets a value indicating whether files are on the way.</summary>
    public bool IsRunning { get; } = status.State == SyncState.Running;

    /// <summary>Gets a value indicating whether the user has to agree to many deletions.</summary>
    public bool Asks { get; } = status.State == SyncState.Asks;

    /// <summary>Gets a value indicating whether it can be synced now.</summary>
    public bool CanSync { get; } = status.State is not (SyncState.Asks or SyncState.Running);
}

/// <summary>
/// The synced folders on the Files page.
/// </summary>
public sealed partial class FolderSyncViewModel : ObservableObject, IDisposable
{
    private readonly FolderSyncService _sync;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    /// <summary>
    /// Initializes a new instance of the <see cref="FolderSyncViewModel"/> class.
    /// </summary>
    /// <param name="sync">Synced folders.</param>
    /// <param name="localization">Texts.</param>
    public FolderSyncViewModel(FolderSyncService sync, LocalizationService localization)
    {
        _sync = sync;
        _localization = localization;
        _sync.Changed += OnChanged;
        Refresh();
    }

    /// <summary>
    /// Gets the synced folders.
    /// </summary>
    public ObservableCollection<SyncedPairViewModel> Items { get; } = [];

    /// <summary>Gets or sets a value indicating whether there is one.</summary>
    [ObservableProperty]
    public partial bool HasItems { get; set; }

    /// <inheritdoc/>
    public void Dispose() => _sync.Changed -= OnChanged;

    /// <summary>
    /// Syncs two folders from now on.
    /// </summary>
    /// <param name="folder">The phone's folder.</param>
    /// <param name="pcFolder">The PC's folder.</param>
    /// <returns>What is wrong, in words; empty when it was added.</returns>
    public string Add(PhoneFolderStep folder, string pcFolder) => _sync.Add(folder.Path, folder.Name, pcFolder) switch
    {
        PairProblem.TooWide => _localization.GetString("Sync_TooWide"),
        PairProblem.Overlaps => _localization.GetString("Sync_Overlaps"),
        _ => string.Empty,
    };

    /// <summary>Syncs a folder now.</summary>
    /// <param name="item">The folder.</param>
    public void Sync(SyncedPairViewModel item) => _sync.SyncNow(item.Pair.Id);

    /// <summary>Agrees to many deletions.</summary>
    /// <param name="item">The folder.</param>
    public void DeleteMany(SyncedPairViewModel item) => _sync.SyncNow(item.Pair.Id, deleteMany: true);

    /// <summary>Gets the deleted files back from the other side.</summary>
    /// <param name="item">The folder.</param>
    public void BringBack(SyncedPairViewModel item) => _sync.BringBack(item.Pair.Id);

    /// <summary>Ends syncing a folder.</summary>
    /// <param name="item">The folder.</param>
    public void Remove(SyncedPairViewModel item) => _sync.Remove(item.Pair.Id);

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Refresh);

    private void Refresh()
    {
        var items = _sync.Pairs.Select(p => (Pair: p, Status: _sync.StatusOf(p.Id))).Select(p => new SyncedPairViewModel(p.Pair, p.Status, Text(p.Status))).ToList();

        // Only the rows that changed: a button must not go away under the mouse.
        for (var i = 0; i < items.Count; i++)
        {
            if (i >= Items.Count)
            {
                Items.Add(items[i]);
            }
            else if (Items[i].Pair != items[i].Pair || Items[i].Text != items[i].Text || Items[i].CanSync != items[i].CanSync)
            {
                Items[i] = items[i];
            }
        }

        while (Items.Count > items.Count)
        {
            Items.RemoveAt(Items.Count - 1);
        }

        HasItems = Items.Count > 0;
    }

    private string Text(SyncStatus status)
    {
        if (status.State is not (SyncState.Done or SyncState.Partly))
        {
            return status.State switch
            {
                SyncState.Running => _localization.Format("Sync_Running", status.Moved),
                SyncState.Asks => _localization.Format("Sync_Asks", status.Result?.Deleted ?? 0),
                _ => _localization.GetString($"Sync_{status.State}"),
            };
        }

        var parts = new List<string> { _localization.Format(status.State == SyncState.Done ? "Sync_DoneAt" : "Sync_PartlyAt", status.At.LocalDateTime.ToString("t", System.Globalization.CultureInfo.CurrentCulture)) };

        if (status.Result is { } result)
        {
            void Say(string key, int count)
            {
                if (count > 0)
                {
                    parts.Add(_localization.Format(key, count));
                }
            }

            Say("Sync_ToPhone", result.ToPhone);
            Say("Sync_ToPc", result.ToPc);
            Say("Sync_Deleted", result.Deleted);
            Say("Sync_Conflicts", result.Conflicts);
            Say("Sync_LeftOut", result.LeftOut);
        }

        return string.Join(" · ", parts);
    }
}
