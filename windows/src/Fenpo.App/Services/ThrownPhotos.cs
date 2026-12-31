using Fenpo.App.Helpers;
using Fenpo.Core.Motion;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Google.Protobuf;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Windows.Storage;

namespace Fenpo.App.Services;

/// <summary>
/// Shows photos thrown from the phone flying in over the desktop (CAPABILITY_THROW).
/// </summary>
public sealed class ThrownPhotos(FileTransferService transfers, ISettingsStore settings, LocalizationService localization, ILogger<ThrownPhotos> logger)
{
    // More would cover the screen: the oldest goes.
    private const int _most = 5;

    // Small files are here by then, and fly with their own picture. A larger one flies with its icon and the progress.
    private static readonly TimeSpan _arrives = TimeSpan.FromSeconds(1.5);

    // Fenpo has more important things to do while it starts.
    private static readonly TimeSpan _afterStart = TimeSpan.FromSeconds(20);

    private readonly FileTransferService _transfers = transfers;
    private readonly ISettingsStore _settings = settings;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger<ThrownPhotos> _logger = logger;
    private readonly List<ThrownPhotoWindow> _windows = [];
    private ThrownPhotoWindow? _sample;
    private readonly List<string> _shown = [];

    /// <summary>
    /// Gets the folder where the compiled scenes are kept.
    /// </summary>
    public static string SceneCache => Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "scenes");

    /// <summary>
    /// Gets the folder with an empty file of each type that came without a preview.
    /// </summary>
    public static string IconFolder => Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "file-types");

    /// <summary>
    /// Starts showing them. Call once on the UI thread.
    /// </summary>
    /// <param name="dispatcher">UI thread dispatcher.</param>
    public void AttachUi(DispatcherQueue dispatcher)
    {
        _transfers.Thrown += (sender, e) => dispatcher.TryEnqueue(() => _ = ShowAsync(e.Transfer, e.Thrown));
        _ = PrepareAsync(_afterStart);
    }

    /// <summary>
    /// Makes what the chosen animation needs, so that the first photo does not wait for it.
    /// </summary>
    /// <returns>A task that completes when it is made.</returns>
    public Task PrepareAsync() => PrepareAsync(TimeSpan.Zero);

    /// <summary>
    /// Shows one.
    /// </summary>
    /// <param name="transfer">The photos on their way.</param>
    /// <param name="thrown">How they were thrown.</param>
    /// <returns>A task that completes when it flies.</returns>
    public Task ShowAsync(FileTransfer transfer, PhotoThrow thrown) => ShowAsync(transfer, thrown, sample: false);

    /// <summary>
    /// Shows the chosen animation with Fenpo's logo as the photo. Nothing is saved.
    /// </summary>
    /// <returns>A task that completes when it flies.</returns>
    public async Task ShowSampleAsync()
    {
        const string picture = "Sample.png";
        _sample?.Close();
        var transfer = new FileTransfer("sample", string.Empty, incoming: true, [new Protocol.V1.FileInfo { Name = "Fenpo", Size = 1 }], []);
        transfer.SetState(FileTransferState.Completed);

        try
        {
            var logo = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "Throw", picture));
            await ShowAsync(transfer, new PhotoThrow { X = 0.4f, Angle = 12, Speed = 3, PreviewJpeg = ByteString.CopyFrom(logo) }, sample: true);
        }
        catch (IOException exception)
        {
            _logger.LogWarning(exception, "The sample photo could not be read");
        }
    }

    private async Task PrepareAsync(TimeSpan delay)
    {
        await Task.Delay(delay);
        var scenes = ThrowAnimations.ScenesOf(_settings.Current.ThrowAnimation);

        try
        {
            await Task.Run(() =>
            {
                foreach (var scene in scenes)
                {
                    ThrowRenderer.Prepare(scene, SceneCache);
                }
            });
        }
        catch (Exception exception)
        {
            _logger.LogInformation("The scenes of thrown photos could not be prepared: {Reason}", exception.Message);
        }
    }

    private static async Task EndAsync(FileTransfer transfer)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        transfer.Changed += OnChanged;
        OnChanged(null, EventArgs.Empty);
        await Task.WhenAny(ended.Task, Task.Delay(_arrives));
        transfer.Changed -= OnChanged;

        void OnChanged(object? sender, EventArgs e)
        {
            if (transfer.State is FileTransferState.Completed or FileTransferState.Failed or FileTransferState.Cancelled)
            {
                ended.TrySetResult();
            }
        }
    }

    private async Task ShowAsync(FileTransfer transfer, PhotoThrow thrown, bool sample)
    {
        try
        {
            if (thrown.PreviewJpeg.Length == 0)
            {
                await EndAsync(transfer);

                if (transfer.State is FileTransferState.Failed or FileTransferState.Cancelled)
                {
                    return;
                }
            }

            if (_windows.Count >= _most)
            {
                _windows[0].Close();
            }

            var animation = ThrowAnimations.Next(_settings.Current.ThrowAnimation, _shown, Random.Shared);
            _logger.LogInformation("A thrown photo comes in with {Animation}", animation);
            var window = new ThrownPhotoWindow(transfer, thrown, animation, sample, _localization, _logger);
            _windows.Add(window);

            if (sample)
            {
                _sample = window;
            }

            window.Closed += (sender, e) =>
            {
                _windows.Remove(window);

                if (_sample == window)
                {
                    _sample = null;
                }
            };
            await window.FlyAsync();
        }
        catch (Exception exception)
        {
            // The photo itself is not lost: it arrives like any other.
            _logger.LogWarning(exception, "A thrown photo could not be shown");
        }
    }
}
