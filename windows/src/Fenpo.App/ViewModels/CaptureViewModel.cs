using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Protocol.V1;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// "Take with the phone" on the Files page: asks the phone for a photo or a scanned document and shows what came.
/// </summary>
public sealed partial class CaptureViewModel : ObservableObject, IDisposable
{
    private readonly PhoneCaptureService _capture;
    private readonly PhoneChannel _channel;
    private readonly ClipboardSync _clipboard;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private string? _path;

    /// <summary>
    /// Initializes a new instance of the <see cref="CaptureViewModel"/> class.
    /// </summary>
    /// <param name="capture">Asks the phone.</param>
    /// <param name="channel">The Fenpo channel, for connection changes.</param>
    /// <param name="clipboard">The PC's clipboard.</param>
    /// <param name="localization">Strings.</param>
    public CaptureViewModel(PhoneCaptureService capture, PhoneChannel channel, ClipboardSync clipboard, LocalizationService localization)
    {
        _capture = capture;
        _channel = channel;
        _clipboard = clipboard;
        _localization = localization;
        _capture.Changed += OnChanged;
        _channel.Changed += OnChanged;
        Refresh();
    }

    /// <summary>Gets or sets a value indicating whether the card shows: not for a connected phone whose Fenpo cannot do it.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone can be asked now.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TakePhotoCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial bool CanTake { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone was asked and nothing came yet.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    /// <summary>Gets or sets where it stands or how it ended, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether <see cref="Status"/> shows.</summary>
    public bool HasStatus => Status.Length > 0;

    /// <summary>Gets or sets the name of what came last, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile))]
    public partial string FileName { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether something came.</summary>
    public bool HasFile => FileName.Length > 0;

    /// <inheritdoc/>
    public void Dispose()
    {
        // What the user asked for still comes without the page.
        _capture.Changed -= OnChanged;
        _channel.Changed -= OnChanged;
    }

    [RelayCommand(CanExecute = nameof(CanTake))]
    private Task TakePhotoAsync() => _capture.TakeAsync(CaptureKind.Photo);

    [RelayCommand(CanExecute = nameof(CanTake))]
    private Task ScanAsync() => _capture.TakeAsync(CaptureKind.Document);

    [RelayCommand]
    private void Cancel() => _capture.Stop();

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (_path is { } path)
        {
            Status = _localization.GetString(await _clipboard.CopyFileAsync(path) ? "Capture_Copied" : "Capture_Gone");
        }
    }

    [RelayCommand]
    private void Open()
    {
        try
        {
            if (File.Exists(_path))
            {
                Process.Start(new ProcessStartInfo(_path) { UseShellExecute = true });
                return;
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No program for it.
        }

        Status = _localization.GetString("Capture_Gone");
    }

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Refresh);

    private void Refresh()
    {
        var running = _capture.Running;
        var last = _capture.Last;
        IsShown = running is not null || last is not null || !_channel.IsConnected || _capture.Available;
        IsRunning = running is not null;
        var busy = _capture.Available && _capture.CameraBusy;
        CanTake = running is null && _capture.Available && !busy;
        _path = last?.Path;
        FileName = running is null && last?.Path is { } path ? Path.GetFileName(path) : string.Empty;
        var key = (running, last?.End) switch
        {
            ({ Coming: true }, _) => "Capture_Coming",
            ({ State: CaptureState.WaitingForTap }, _) => "Capture_WaitingForTap",
            ({ State: CaptureState.Open, Kind: CaptureKind.Document }, _) => "Capture_OpenDocument",
            ({ State: CaptureState.Open }, _) => "Capture_OpenPhoto",
            (not null, _) => "Capture_Asking",
            _ when busy => "Capture_CameraBusy",
            (_, CaptureEnd.Refused) => "Capture_Refused",
            (_, CaptureEnd.Failed) => "Capture_Failed",
            (_, CaptureEnd.TimedOut) => "Capture_TimedOut",
            (_, CaptureEnd.Taken) => last?.Kind == CaptureKind.Document ? "Capture_DocumentCame" : "Capture_PhotoCame",
            _ => null,
        };
        Status = key is null ? string.Empty : _localization.GetString(key);
    }
}
