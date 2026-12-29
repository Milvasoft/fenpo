using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Services;
using Fenpo.Core.Devices;
using Fenpo.Core.Files;
using Fenpo.Protocol.V1;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One file or folder of the phone on the Files page.
/// </summary>
/// <param name="entry">The phone's entry.</param>
/// <param name="detail">Size and date.</param>
/// <param name="canChange">Whether it may be renamed and deleted.</param>
public sealed partial class PhoneFileViewModel(FolderEntry entry, string detail, bool canChange) : ObservableObject
{
    /// <summary>Gets the phone's entry.</summary>
    public FolderEntry Entry { get; } = entry;

    /// <summary>Gets the name.</summary>
    public string Name => Entry.Name;

    /// <summary>Gets the size and the date.</summary>
    public string Detail { get; } = detail;

    /// <summary>Gets a value indicating whether it may be renamed and deleted.</summary>
    public bool CanChange { get; } = canChange;

    /// <summary>Gets the icon while there is no picture.</summary>
    public string Glyph => Entry switch
    {
        { IsFolder: true } => "\uE8B7",
        _ when Entry.MimeType.StartsWith("image/", StringComparison.Ordinal) => "\uEB9F",
        _ when Entry.MimeType.StartsWith("video/", StringComparison.Ordinal) => "\uE714",
        _ when Entry.MimeType.StartsWith("audio/", StringComparison.Ordinal) => "\uE8D6",
        _ => "\uE8A5",
    };

    /// <summary>Gets a value indicating whether the phone may have a picture of it.</summary>
    public bool WantsThumbnail => Thumbnail is null && !Entry.IsFolder && (Entry.MimeType.StartsWith("image/", StringComparison.Ordinal) || Entry.MimeType.StartsWith("video/", StringComparison.Ordinal));

    /// <summary>Gets or sets the picture once it arrived.</summary>
    [ObservableProperty]
    public partial BitmapImage? Thumbnail { get; set; }
}

/// <summary>
/// One step of the way to the open folder.
/// </summary>
/// <param name="Path">Path the phone gave, empty for the list of picked folders.</param>
/// <param name="Name">Name.</param>
public sealed record PhoneFolderStep(string Path, string Name)
{
    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// The phone's folders on the Files page (files.proto, CAPABILITY_PHONE_FOLDERS): browse, copy to the PC, and when the
/// user allowed it on the phone add, rename and delete. Only Android can do it, so an iPhone's user does not see it.
/// </summary>
public sealed partial class PhoneFoldersViewModel : ObservableObject, IDisposable
{
    private readonly PhoneFolderService _folders;
    private readonly PhoneChannel _channel;
    private readonly FileTransferService _transfers;
    private readonly IPhoneStatusSource _status;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly CancellationTokenSource _closed = new();
    private readonly HashSet<string> _uploaded = [];
    private string? _device;
    private bool _wasAvailable;
    private bool _stale;
    private int _load;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneFoldersViewModel"/> class.
    /// </summary>
    /// <param name="folders">The phone's folders.</param>
    /// <param name="channel">The Fenpo channel, for connection changes.</param>
    /// <param name="transfers">Transfers, to show what was sent into the open folder.</param>
    /// <param name="status">Which phone is in use.</param>
    /// <param name="localization">Strings.</param>
    public PhoneFoldersViewModel(PhoneFolderService folders, PhoneChannel channel, FileTransferService transfers, IPhoneStatusSource status, LocalizationService localization)
    {
        _folders = folders;
        _channel = channel;
        _transfers = transfers;
        _status = status;
        _localization = localization;
        Way.Add(new PhoneFolderStep(string.Empty, localization.GetString("Folders_Phone")));
        IsAndroid = status.Active == PhoneKind.Android;
        _channel.Changed += OnChannelChanged;
        _status.ActiveChanged += OnActiveChanged;
        _transfers.Changed += OnTransfersChanged;
        _folders.CopyingChanged += OnCopyingChanged;
        ShowCopying();
        ((App)App.Current).MainWindowShown += OnMainWindowShown;

        if (IsAndroid)
        {
            _ = LoadAsync(string.Empty);
        }
    }

    /// <summary>Gets what is in the open folder.</summary>
    public ObservableCollection<PhoneFileViewModel> Items { get; } = [];

    /// <summary>Gets the way to the open folder, the picked folders first.</summary>
    public ObservableCollection<PhoneFolderStep> Way { get; } = [];

    /// <summary>Gets or sets a value indicating whether the phone in use is an Android phone.</summary>
    [ObservableProperty]
    public partial bool IsAndroid { get; set; }

    /// <summary>Gets or sets what to tell the user, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether <see cref="Notice"/> shows.</summary>
    public bool HasNotice => Notice.Length > 0;

    /// <summary>Gets or sets a value indicating whether there is something in the open folder.</summary>
    [ObservableProperty]
    public partial bool HasItems { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone showed a folder, so there is a way to walk.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Gets or sets a value indicating whether a folder is loading.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>Gets or sets a value indicating whether files can be put into the open folder.</summary>
    [ObservableProperty]
    public partial bool CanAdd { get; set; }

    /// <summary>Gets or sets how far a copy is, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCopying))]
    public partial string CopyText { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether something is being copied from the phone, also by a page that was closed.</summary>
    public bool IsCopying => CopyText.Length > 0;

    /// <summary>Gets the path of the open folder.</summary>
    public string Current => Way[^1].Path;

    /// <inheritdoc/>
    public void Dispose()
    {
        // A copy the user started goes on without the page.
        _closed.Cancel();
        _channel.Changed -= OnChannelChanged;
        _status.ActiveChanged -= OnActiveChanged;
        _transfers.Changed -= OnTransfersChanged;
        _folders.CopyingChanged -= OnCopyingChanged;
        ((App)App.Current).MainWindowShown -= OnMainWindowShown;
    }

    /// <summary>
    /// Opens a folder, or copies a file to the incoming folder and opens it.
    /// </summary>
    /// <param name="item">Item.</param>
    /// <returns>A task that completes when it opened, or failed.</returns>
    public async Task OpenAsync(PhoneFileViewModel item)
    {
        if (IsOtherPhone())
        {
            return;
        }

        if (item.Entry.IsFolder)
        {
            await LoadAsync(item.Entry.Path, item.Name);
            return;
        }

        if ((await CopyAsync([item], _transfers.IncomingFolder, listed: true)).FirstOrDefault() is not { } path)
        {
            return;
        }

        // Windows opens no programs and scripts this way; those are only shown.
        if (!await Windows.System.Launcher.LaunchFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(path)))
        {
            _transfers.Reveal(path);
        }
    }

    /// <summary>
    /// Goes back to a folder on the way.
    /// </summary>
    /// <param name="step">Step.</param>
    /// <returns>A task that completes when it is listed.</returns>
    public Task GoToAsync(PhoneFolderStep step) => LoadAsync(step.Path);

    /// <summary>
    /// Copies files and folders to the incoming folder.
    /// </summary>
    /// <param name="items">Items.</param>
    /// <returns>The copies.</returns>
    public Task<IReadOnlyList<string>> CopyToPcAsync(IReadOnlyList<PhoneFileViewModel> items) => CopyAsync(items, _transfers.IncomingFolder, listed: true);

    /// <summary>
    /// Copies files and folders to the PC. May be called on any thread: Windows chooses the one for a drop.
    /// </summary>
    /// <param name="items">Items.</param>
    /// <param name="target">Folder on the PC.</param>
    /// <param name="listed">Whether files show in the list of transfers.</param>
    /// <returns>The copies: files and folders in <paramref name="target"/>.</returns>
    public async Task<IReadOnlyList<string>> CopyAsync(IReadOnlyList<PhoneFileViewModel> items, string target, bool listed)
    {
        if (items.Count == 0 || IsOtherPhone())
        {
            return [];
        }

        Say(string.Empty);
        var result = await _folders.CopyAsync([.. items.Select(i => i.Entry)], target, listed);

        Say(result.End switch
        {
            PhoneCopyEnd.Busy => _localization.GetString("Folders_Busy"),
            PhoneCopyEnd.Cancelled => _localization.GetString("Folders_CopyCancelled"),
            PhoneCopyEnd.Failed => _localization.GetString("Folders_CopyFailed"),
            PhoneCopyEnd.Partly => _localization.GetString("Folders_CopyPartly"),
            _ when result.LeftOut > 0 => _localization.Format("Folders_CopiedLeftOut", result.Files, target, result.LeftOut),
            _ when items.Any(i => i.Entry.IsFolder) => _localization.Format("Folders_Copied", result.Files, target),
            _ => string.Empty,
        });

        return result.Made;
    }

    /// <summary>
    /// Sends files into the open folder.
    /// </summary>
    /// <param name="files">Files on the PC.</param>
    /// <param name="sender">The page's transfers, which say why a send did not start.</param>
    /// <returns>A task that completes when the offer went out or failed.</returns>
    public Task UploadAsync(IReadOnlyList<string> files, FilesViewModel sender) => CanAdd && !IsOtherPhone() ? sender.SendAsync(files, Current) : Task.CompletedTask;

    /// <summary>
    /// Makes a folder in the open one.
    /// </summary>
    /// <param name="name">Name.</param>
    /// <returns>True when the phone did it.</returns>
    public Task<bool> CreateFolderAsync(string name) => ChangeAsync(FileChangeKind.CreateFolder, Current, name);

    /// <summary>
    /// Renames an item.
    /// </summary>
    /// <param name="item">Item.</param>
    /// <param name="name">New name.</param>
    /// <returns>True when the phone did it.</returns>
    public Task<bool> RenameAsync(PhoneFileViewModel item, string name) => ChangeAsync(FileChangeKind.Rename, item.Entry.Path, name);

    /// <summary>
    /// Deletes items on the phone, for good.
    /// </summary>
    /// <param name="items">Items.</param>
    /// <returns>A task that completes when the phone answered for each.</returns>
    public async Task DeleteAsync(IReadOnlyList<PhoneFileViewModel> items)
    {
        if (IsOtherPhone())
        {
            return;
        }

        var path = Current;
        bool? all = true;
        IsLoading = true;

        foreach (var item in items)
        {
            // Without an answer the others are not tried: each would wait as long.
            if ((all &= await _folders.ChangeAsync(FileChangeKind.Delete, item.Entry.Path)) is null)
            {
                break;
            }
        }

        await RefreshAfterAsync(path, all);
    }

    /// <summary>
    /// Gets the picture of an item that came into view.
    /// </summary>
    /// <param name="item">Item.</param>
    /// <returns>A task that completes when it shows, or there is none.</returns>
    public async Task ShowThumbnailAsync(PhoneFileViewModel item)
    {
        if (!item.WantsThumbnail)
        {
            return;
        }

        try
        {
            var jpeg = await _folders.ThumbnailAsync(item.Entry, _closed.Token);

            if (jpeg.Length == 0 || item.Thumbnail is not null)
            {
                return;
            }

            var image = new BitmapImage();
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await stream.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(jpeg));
            stream.Seek(0);
            await image.SetSourceAsync(stream);
            item.Thumbnail = image;
        }
        catch (Exception exception) when (exception is OperationCanceledException or System.Runtime.InteropServices.COMException)
        {
            // The page closed, or it is no picture Windows can read: the icon stays.
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(Current);

    [RelayCommand]
    private void CancelCopy() => _folders.CancelCopy();

    private void OnCopyingChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(ShowCopying);

    private void ShowCopying() => CopyText = _folders.Copying switch
    {
        null => string.Empty,
        0 => _localization.GetString("Folders_CopyStarting"),
        { } count => _localization.Format("Folders_Copying", count),
    };

    private void Say(string notice)
    {
        if (_dispatcher.HasThreadAccess)
        {
            Notice = notice;
        }
        else
        {
            _dispatcher.TryEnqueue(() => Notice = notice);
        }
    }

    // What is listed belongs to one phone; its paths could mean something else on another one.
    private bool IsOtherPhone() => _device is not null && _channel.Phone is { } phone && phone.DeviceId != _device;

    private async Task<bool> ChangeAsync(FileChangeKind kind, string path, string name)
    {
        if (IsOtherPhone())
        {
            return false;
        }

        var folder = Current;
        IsLoading = true;
        var done = await _folders.ChangeAsync(kind, path, name);
        await RefreshAfterAsync(folder, done);
        return done == true;
    }

    private async Task RefreshAfterAsync(string folder, bool? done)
    {
        IsLoading = false;

        // The user may have gone elsewhere in the meantime.
        if (folder == Current)
        {
            await LoadAsync(folder);
        }

        if (done is null && _folders.Available)
        {
            Notice = _localization.GetString("Folders_ChangeSlow");
        }
        else if (done == false)
        {
            Notice = _localization.GetString("Folders_ChangeFailed");
        }
    }

    // Shows a folder: one on the way, or with a name one inside the open folder.
    private async Task LoadAsync(string path, string? name = null)
    {
        var load = ++_load;
        _wasAvailable = _folders.Available;

        if (!_wasAvailable)
        {
            Clear(_localization.GetString(_channel.IsConnected ? "Folders_Unsupported" : "Folders_NotConnected"));
            return;
        }

        IsLoading = true;
        var device = _channel.Phone?.DeviceId;
        var answer = await _folders.ListAsync(path);

        // Another folder was opened, or the page closed, while this one was coming.
        if (load != _load || _closed.IsCancellationRequested)
        {
            return;
        }

        IsLoading = false;

        if (answer.Listing is not { } listing)
        {
            if (answer.Gone && path.Length > 0)
            {
                await LoadAsync(string.Empty);
                Notice = _localization.GetString("Folders_Gone");
                return;
            }

            Notice = _localization.GetString(_channel.WifiConnected ? "Folders_NoAnswer" : "Folders_NeedsWifi");
            return;
        }

        if (name is not null)
        {
            Way.Add(new PhoneFolderStep(path, name));
        }
        else
        {
            while (Way.Count > 1 && Current != path)
            {
                Way.RemoveAt(Way.Count - 1);
            }
        }

        _device = device;
        var top = path.Length == 0;
        Items.Clear();

        foreach (var entry in listing.Entries)
        {
            Items.Add(new PhoneFileViewModel(entry, Detail(entry), !top && !entry.ReadOnly));
        }

        HasItems = Items.Count > 0;
        IsOpen = !top || HasItems;
        CanAdd = !top && !listing.ReadOnly;
        Notice = listing.Truncated ? _localization.GetString("Folders_Truncated")
            : HasItems ? string.Empty
            : _localization.GetString(top ? "Folders_NothingPicked" : listing.LeftOut > 0 ? "Folders_OnlyHidden" : "Folders_Empty");
    }

    private string Detail(FolderEntry entry)
    {
        var parts = new List<string>();

        if (!entry.IsFolder)
        {
            parts.Add(FilesViewModel.Size(entry.Size, _localization));
        }

        if (entry.ModifiedAt is { } at)
        {
            parts.Add(at.ToDateTimeOffset().LocalDateTime.ToString("g", System.Globalization.CultureInfo.CurrentCulture));
        }

        return string.Join(" · ", parts);
    }

    private void Clear(string notice)
    {
        while (Way.Count > 1)
        {
            Way.RemoveAt(Way.Count - 1);
        }

        _device = null;
        Items.Clear();
        HasItems = false;
        IsOpen = false;
        CanAdd = false;
        IsLoading = false;
        Notice = notice;
    }

    // Asking for a folder wakes the phone's Wi‑Fi, so while the window is hidden in the tray it waits until someone looks.
    private void OnChannelChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(() =>
    {
        if (IsOtherPhone())
        {
            Clear(string.Empty);
            _stale = true;
        }

        _stale |= _folders.Available != _wasAvailable;
        Follow();
    });

    private void OnActiveChanged(object? sender, PhoneKind kind) => _dispatcher.TryEnqueue(() =>
    {
        IsAndroid = kind == PhoneKind.Android;
        Clear(string.Empty);
        _stale = true;
        Follow();
    });

    private void OnMainWindowShown(object? sender, EventArgs e) => Follow();

    private void Follow()
    {
        if (_stale && IsAndroid && ((App)App.Current).IsMainWindowVisible)
        {
            _stale = false;
            _ = LoadAsync(Current);
        }
    }

    // What was sent into the open folder shows up once the phone has it.
    private void OnTransfersChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(() =>
    {
        var arrived = _transfers.Transfers.Where(t => t.Destination.Length > 0 && t.State == FileTransferState.Completed && _uploaded.Add(t.Id)).ToList();

        if (arrived.Any(t => t.Destination == Current))
        {
            _ = LoadAsync(Current);
        }
    });
}
