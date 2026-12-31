using System.Collections.Concurrent;
using Fenpo.Protocol.V1;
using Google.Protobuf.WellKnownTypes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// A page of the phone's photo library.
/// </summary>
/// <param name="Items">Newest first.</param>
/// <param name="HasMore">Whether older items follow.</param>
/// <param name="Access">What the phone lets Fenpo see.</param>
public sealed record PhotoPage(IReadOnlyList<PhotoItem> Items, bool HasMore, PhotoAccess Access);

/// <summary>
/// What part of the library to list.
/// </summary>
/// <param name="AlbumId">Album, or empty for everything.</param>
/// <param name="Kind">Photos, videos or both.</param>
/// <param name="Query">Part of the file name, or empty.</param>
public sealed record PhotoFilter(string AlbumId = "", PhotoKind Kind = PhotoKind.Unspecified, string Query = "");

/// <summary>
/// The phone's photo library from the PC (photos.proto, CAPABILITY_PHOTOS): pages of items, thumbnails as they come,
/// and originals fetched as a file transfer the PC accepts without asking. Lists and thumbnails go over Wi‑Fi only.
/// </summary>
public sealed class PhotoLibraryService(PhoneChannel channel, FileTransferService transfers, ILogger<PhotoLibraryService> logger) : IHostedService
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(15);

    // The phone may have to get the originals from iCloud first.
    private static readonly TimeSpan _exportTime = TimeSpan.FromMinutes(10);
    private const uint _thumbnailSize = 256;

    private readonly PhoneChannel _channel = channel;
    private readonly FileTransferService _transfers = transfers;
    private readonly ILogger<PhotoLibraryService> _logger = logger;
    private readonly ConcurrentDictionary<string, byte[]> _thumbnails = new();
    private string? _phone;

    /// <summary>
    /// Raised from any thread when a thumbnail arrived, with the item id.
    /// </summary>
    public event EventHandler<string>? ThumbnailArrived;

    /// <summary>
    /// Gets a value indicating whether the phone that is shown shares its photo library now (it offers it; a phone in the background is asked to come to Wi‑Fi when the library is read).
    /// </summary>
    public bool Available => _channel.IsConnected && _channel.Supports(Capability.Photos);

    /// <summary>
    /// Gets a value indicating whether the phone also gives albums and filters its library.
    /// </summary>
    public bool HasAlbums => Available && _channel.Supports(Capability.PhotoAlbums);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.PhotoThumbnail && message.Device.DeviceId == _phone && message.Envelope.PhotoThumbnail is { Jpeg.Length: > 0 } thumbnail)
            {
                _thumbnails[thumbnail.Id] = thumbnail.Jpeg.ToByteArray();
                ThumbnailArrived?.Invoke(this, thumbnail.Id);
            }
        };

        // Another phone, or the same one after a reconnect, may have other ids.
        _channel.HelloReceived += (sender, hello) =>
        {
            if (hello.Device.DeviceId == _phone)
            {
                _thumbnails.Clear();
            }
        };
        _channel.Changed += (sender, e) => Follow();
        Follow();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Follow()
    {
        var phone = _channel.ShownId;

        if (Interlocked.Exchange(ref _phone, phone) != phone)
        {
            _thumbnails.Clear();
        }
    }

    /// <summary>
    /// A thumbnail that already arrived, or null.
    /// </summary>
    /// <param name="id">Item id.</param>
    /// <returns>JPEG bytes.</returns>
    public byte[]? Thumbnail(string id) => _thumbnails.GetValueOrDefault(id);

    /// <summary>
    /// Gets the phone's albums.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Albums in the phone's order; empty when it has none or did not answer.</returns>
    public async Task<IReadOnlyList<PhotoAlbum>> AlbumsAsync(CancellationToken cancellationToken = default)
    {
        if (!HasAlbums)
        {
            return [];
        }

        var answer = await _channel.RequestOverWifiAsync(new Envelope { PhotoAlbumsRequest = new PhotoAlbumsRequest() }, _timeout, cancellationToken);
        return answer?.PhotoAlbums is { } albums ? [.. albums.Albums] : [];
    }

    /// <summary>
    /// Lists the library, newest first.
    /// </summary>
    /// <param name="before">Only items taken before this; null for the newest.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="filter">What part of it; left out for a phone that cannot filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The page, or null when the phone did not answer.</returns>
    public async Task<PhotoPage?> ListAsync(DateTimeOffset? before, int limit, PhotoFilter filter, CancellationToken cancellationToken = default)
    {
        var request = new PhotoListRequest { Limit = (uint)limit };

        if (HasAlbums)
        {
            request.AlbumId = filter.AlbumId;
            request.Kind = filter.Kind;
            request.Query = filter.Query;
        }

        if (before is { } time)
        {
            request.Before = Timestamp.FromDateTimeOffset(time);
        }

        var answer = await _channel.RequestOverWifiAsync(new Envelope { PhotoListRequest = request }, _timeout, cancellationToken);

        if (answer?.PhotoList is not { } list)
        {
            _logger.LogInformation("Photo list not answered: {Body} {Error}", answer?.BodyCase, answer?.Error?.Code);
            return null;
        }

        return new PhotoPage([.. list.Items], list.HasMore, list.Access);
    }

    /// <summary>
    /// Asks for the thumbnails of items not yet cached; they arrive through <see cref="ThumbnailArrived"/>.
    /// </summary>
    /// <param name="ids">Item ids.</param>
    /// <returns>A task that completes when asked.</returns>
    public async Task RequestThumbnailsAsync(IEnumerable<string> ids)
    {
        foreach (var chunk in ids.Where(id => !_thumbnails.ContainsKey(id)).Chunk(60))
        {
            var request = new PhotoThumbnailRequest { MaxPx = _thumbnailSize };
            request.Ids.AddRange(chunk);
            await _channel.SendOverWifiAsync(new Envelope { PhotoThumbnailRequest = request });
        }
    }

    /// <summary>
    /// Copies originals from the phone into <paramref name="folder"/>.
    /// </summary>
    /// <param name="ids">Item ids.</param>
    /// <param name="folder">Target folder.</param>
    /// <param name="listed">Whether the transfer shows on the Files page.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved files; empty when the phone did not send them.</returns>
    public async Task<IReadOnlyList<string>> FetchAsync(IReadOnlyList<string> ids, string folder, bool listed, CancellationToken cancellationToken = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var transferId = Guid.NewGuid().ToString();
        var expected = _transfers.ExpectAsync(transferId, folder, listed, _exportTime, cancellationToken: stop.Token);
        var fetch = new PhotoFetch { TransferId = transferId };
        fetch.Ids.AddRange(ids);

        if (!await _channel.SendOverWifiAsync(new Envelope { PhotoFetch = fetch }, cancellationToken))
        {
            await stop.CancelAsync();
        }

        try
        {
            return await expected;
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        {
            _logger.LogInformation("Fetching {Count} photos failed: {Reason}", ids.Count, exception.Message);
            return [];
        }
    }
}
