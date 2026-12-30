using System.Diagnostics;
using System.Runtime.InteropServices;
using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Pages;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Windows.Media.Control;

namespace Fenpo.App.Services;

/// <summary>
/// Going on with a page on the other device: tells the phone which page is open in the browser here, and asks an Android
/// phone for its own. Addresses are only passed on, never kept or logged.
/// </summary>
public sealed class OpenPageService(PhoneChannel channel, ISettingsStore settings, PcIdentity identity, ILogger<OpenPageService> logger) : IHostedService
{
    private static readonly TimeSpan _reading = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan _answer = TimeSpan.FromSeconds(8);

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly PcIdentity _identity = identity;
    private readonly ILogger<OpenPageService> _logger = logger;

    /// <summary>
    /// Gets a value indicating whether the phone can say which page it has open.
    /// </summary>
    public bool PhoneTells => _channel.IsConnected && _channel.Supports(Capability.OpenItem);

    private static bool Allowed(AppSettings settings) => settings.TellsOpenPage && settings.IsOn(AppPart.Control);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _identity.PageAllowed = Allowed(_settings.Current);
        _settings.Changed += OnSettingsChanged;
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.OpenItemRequest)
            {
                _ = TellAsync(message);
            }
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Asks the phone which page it has open.
    /// </summary>
    /// <returns>Its answer, with an address this PC may open; null when it did not answer.</returns>
    public async Task<OpenItem?> AskAsync()
    {
        if (!PhoneTells || (await _channel.RequestOverWifiAsync(new Envelope { OpenItemRequest = new OpenItemRequest() }, _answer))?.OpenItem is not { } item)
        {
            return null;
        }

        _logger.LogInformation("The phone's open page: {State}", item.State);

        // Only what a browser opens: anything else could start a program.
        return item.State == OpenItemState.Found && OpenPageText.Address(item.Url) is null ? new OpenItem { State = OpenItemState.Nothing } : item;
    }

    /// <summary>
    /// Opens a page the phone told in this PC's browser.
    /// </summary>
    /// <param name="item">Answer from <see cref="AskAsync"/>.</param>
    public void Open(OpenItem item)
    {
        if (OpenPageText.Address(item.Url) is { } address)
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings current)
    {
        if (Allowed(current) != _identity.PageAllowed)
        {
            _identity.PageAllowed = Allowed(current);
            _ = _channel.SendToEveryAsync(Capability.Notes, new Envelope { Hello = PcHello.Create(_identity) });
        }
    }

    private async Task TellAsync(ChannelMessage message)
    {
        var item = new OpenItem { State = OpenItemState.NotAllowed };

        if (Allowed(_settings.Current))
        {
            item.State = OpenItemState.Nothing;

            try
            {
                // On its own thread: a browser that hangs would block one of the pool for as long.
                var page = await Task.Factory.StartNew(() => BrowserWindows.Find(), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(_reading);

                if (page is { Address: null })
                {
                    item.State = OpenItemState.Private;
                }
                else if (page is not null)
                {
                    var position = await PositionAsync(page);
                    item = new OpenItem { State = OpenItemState.Found, Url = OpenPageText.At(page.Address, position), Title = page.Title, App = page.Browser };

                    if (position is { } at)
                    {
                        item.PositionMs = (ulong)at.TotalMilliseconds;
                    }
                }
            }
            catch (Exception exception) when (exception is TimeoutException or COMException or InvalidCastException or UnauthorizedAccessException)
            {
                _logger.LogInformation("The browser did not say which page is open: {Reason}", exception.Message);
            }
        }

        _logger.LogInformation("{Phone} asked for the open page: {State}", message.Device.Name, item.State);
        await _channel.ReplyAsync(message, new Envelope { OpenItem = item });
    }

    // How far the page's video is: Windows knows it from the browser, by the name of the video.
    private static async Task<TimeSpan?> PositionAsync(BrowserPage page)
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1));

            foreach (var session in manager.GetSessions())
            {
                if (!session.SourceAppUserModelId.Contains(page.Process, StringComparison.OrdinalIgnoreCase) && page.Process != "firefox")
                {
                    continue;
                }

                var name = (await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1)))?.Title;

                if (string.IsNullOrWhiteSpace(name) || !page.Title.Contains(name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var timeline = session.GetTimelineProperties();
                var info = session.GetPlaybackInfo();
                var since = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? DateTimeOffset.UtcNow - timeline.LastUpdatedTime : TimeSpan.Zero;
                var position = timeline.Position + (since * (info.PlaybackRate ?? 1));
                return timeline.EndTime > TimeSpan.Zero && position > timeline.EndTime ? null : position;
            }
        }
        catch (Exception exception) when (exception is TimeoutException or COMException or UnauthorizedAccessException)
        {
            // The page opens at its start.
        }

        return null;
    }
}
