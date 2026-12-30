using Fenpo.Protocol.V1;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.Services;

/// <summary>
/// Shows photos thrown from the phone flying in over the desktop (CAPABILITY_THROW).
/// </summary>
public sealed class ThrownPhotos(FileTransferService transfers, LocalizationService localization, ILogger<ThrownPhotos> logger)
{
    // More would cover the screen: the oldest goes.
    private const int _most = 5;

    private readonly FileTransferService _transfers = transfers;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger<ThrownPhotos> _logger = logger;
    private readonly List<ThrownPhotoWindow> _windows = [];

    /// <summary>
    /// Starts showing them. Call once on the UI thread.
    /// </summary>
    /// <param name="dispatcher">UI thread dispatcher.</param>
    public void AttachUi(DispatcherQueue dispatcher) => _transfers.Thrown += (sender, e) => dispatcher.TryEnqueue(() => _ = ShowAsync(e.Transfer, e.Thrown));

    /// <summary>
    /// Shows one.
    /// </summary>
    /// <param name="transfer">The photos on their way.</param>
    /// <param name="thrown">How they were thrown.</param>
    /// <returns>A task that completes when it flies.</returns>
    public async Task ShowAsync(FileTransfer transfer, PhotoThrow thrown)
    {
        try
        {
            if (_windows.Count >= _most)
            {
                _windows[0].Close();
            }

            var window = new ThrownPhotoWindow(transfer, thrown, _localization, _logger);
            _windows.Add(window);
            window.Closed += (sender, e) => _windows.Remove(window);
            await window.FlyAsync();
        }
        catch (Exception exception)
        {
            // The photo itself is not lost: it arrives like any other.
            _logger.LogWarning(exception, "A thrown photo could not be shown");
        }
    }
}
