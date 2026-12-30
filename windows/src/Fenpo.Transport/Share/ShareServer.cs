using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Fenpo.Core.Transfers;
using Fenpo.Transport.LocalSend;
using Microsoft.Extensions.Logging;

namespace Fenpo.Transport.Share;

/// <summary>
/// Shares files with a device that has no Fenpo: a page on this PC that opens from a QR code. It listens only while the
/// user shares, on one address of the local network, and answers only under an address with a random key that is new every
/// time. It is plain HTTP: a browser would warn about a certificate nobody knows, so the user is told to share on a
/// network they trust.
/// </summary>
/// <param name="logger">Logger.</param>
public sealed class ShareServer(ILogger<ShareServer> logger) : IAsyncDisposable
{
    private const int _maxConnections = 16;
    private static readonly TimeSpan _headerTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _stallTimeout = TimeSpan.FromSeconds(60);

    private readonly ILogger<ShareServer> _logger = logger;
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _slots = new(_maxConnections, _maxConnections);
    private List<string> _files = [];
    private CancellationTokenSource? _running;
    private TcpListener? _listener;
    private byte[] _root = [];
    private ShareTexts? _texts;
    private string _folder = string.Empty;
    private bool _receives;

    /// <summary>
    /// Raised on the connection's thread when a file was downloaded whole.
    /// </summary>
    public event EventHandler<string>? Downloaded;

    /// <summary>
    /// Raised on the connection's thread when a file arrived; its path.
    /// </summary>
    public event EventHandler<string>? Received;

    /// <summary>
    /// Raised on the connection's thread when the page is opened.
    /// </summary>
    public event EventHandler? Opened;

    /// <summary>
    /// Gets the address the QR code holds, or null while nothing is shared.
    /// </summary>
    public Uri? Address { get; private set; }

    /// <summary>
    /// Gets or sets what the page offers. A page that is open already shows it when it is loaded again.
    /// </summary>
    public IReadOnlyList<string> Files
    {
        get
        {
            lock (_lock)
            {
                return [.. _files];
            }
        }

        set
        {
            lock (_lock)
            {
                _files = [.. value];
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the other device may send files back.
    /// </summary>
    public bool Receives
    {
        get => Volatile.Read(ref _receives);
        set => Volatile.Write(ref _receives, value);
    }

    /// <summary>
    /// Starts to share.
    /// </summary>
    /// <param name="address">The PC's address in the local network.</param>
    /// <param name="folder">Where files from the other device go.</param>
    /// <param name="texts">What the page says.</param>
    /// <returns>False when Windows does not let Fenpo listen there.</returns>
    public bool Start(IPAddress address, string folder, ShareTexts texts)
    {
        if (_running is not null)
        {
            return true;
        }

        try
        {
            _listener = new TcpListener(address, 0);
            _listener.Start();
        }
        catch (SocketException exception)
        {
            _logger.LogWarning("Sharing by link could not start: {Reason}", exception.SocketErrorCode);
            _listener = null;
            return false;
        }

        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        _root = Encoding.ASCII.GetBytes($"/{key}/");
        _texts = texts;
        _folder = folder;
        Address = new Uri(string.Create(CultureInfo.InvariantCulture, $"http://{address}:{((IPEndPoint)_listener.LocalEndpoint).Port}/{key}/"));
        _running = new CancellationTokenSource();
        _ = AcceptLoopAsync(_listener, _running.Token);
        _logger.LogInformation("Sharing by link started");
        return true;
    }

    /// <summary>
    /// Stops sharing: the address is good for nothing afterwards, and what is on its way ends.
    /// </summary>
    /// <returns>A task that completes when stopped.</returns>
    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _running, null) is not { } running)
        {
            return;
        }

        Address = null;
        _listener?.Stop();
        _listener = null;
        Files = [];
        await running.CancelAsync();
        running.Dispose();
        _logger.LogInformation("Sharing by link stopped");
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _slots.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(cancellationToken);

                if (!_slots.Wait(0, CancellationToken.None))
                {
                    client.Dispose();
                    continue;
                }

                _ = Task.Run(() => ServeAsync(client, cancellationToken), CancellationToken.None);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            catch (SocketException exception)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                _logger.LogDebug("Sharing by link, accept: {Reason}", exception.Message);
            }
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken stopping)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(stopping);

        try
        {
            using (client)
            await using (var stream = client.GetStream())
            {
                var http = new HttpConnection(stream);
                ending.CancelAfter(_headerTimeout);

                while (await http.ReadRequestAsync(ending.Token) is { } request)
                {
                    // A page kept open by a slow phone is fine as long as bytes move.
                    if (!await HandleAsync(http, stream, request, ending) || request.Close)
                    {
                        break;
                    }

                    ending.CancelAfter(_headerTimeout);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or InvalidDataException or ObjectDisposedException or FormatException or UnauthorizedAccessException)
        {
            _logger.LogDebug("A connection to the shared page ended: {Reason}", exception.Message);
        }
        finally
        {
            _slots.Release();
        }
    }

    // False when the connection must not go on: whatever comes on it is not read.
    private async Task<bool> HandleAsync(HttpConnection http, Stream stream, HttpRequest request, CancellationTokenSource ending)
    {
        var path = Encoding.ASCII.GetBytes(request.Path);

        if (path.Length < _root.Length || !CryptographicOperations.FixedTimeEquals(path.AsSpan(0, _root.Length), _root))
        {
            await http.WriteStatusAsync(404, ending.Token);
            return false;
        }

        var rest = request.Path[_root.Length..];

        switch (request.Method)
        {
            case "GET" when rest.Length == 0:
                await WritePageAsync(http, ending.Token);
                return true;
            case "GET" or "HEAD" when rest.StartsWith("f/", StringComparison.Ordinal) && int.TryParse(rest[2..], NumberStyles.None, CultureInfo.InvariantCulture, out var index) && Files is var files && index < files.Count:
                return await SendFileAsync(http, stream, request, files[index], ending);
            case "POST" when rest == "up" && Receives:
                return await TakeFileAsync(http, request, ending);
            default:
                await http.WriteStatusAsync(404, ending.Token);
                return false;
        }
    }

    private async Task WritePageAsync(HttpConnection http, CancellationToken cancellationToken)
    {
        var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        var files = Files.Select(f => (Path.GetFileName(f), File.Exists(f) ? new FileInfo(f).Length : 0)).ToList();
        var page = Encoding.UTF8.GetBytes(SharePage.Write(_texts!, files, Receives, nonce));
        await http.WriteAsync(200, page, "text/html; charset=utf-8", cancellationToken,
        [
            ("Content-Security-Policy", $"default-src 'none'; style-src 'nonce-{nonce}'; script-src 'nonce-{nonce}'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'"),
            ("Referrer-Policy", "no-referrer"),
            ("X-Content-Type-Options", "nosniff"),
            ("Cache-Control", "no-store"),
        ]);
        Opened?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> SendFileAsync(HttpConnection http, Stream stream, HttpRequest request, string file, CancellationTokenSource ending)
    {
        FileStream input;

        try
        {
            input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation("A shared file could not be opened: {Reason}", exception.Message);
            await http.WriteStatusAsync(404, ending.Token);
            return false;
        }

        await using (input)
        {
            var (from, count, partial) = Range(request.Headers.GetValueOrDefault("Range"), input.Length);
            List<(string, string)> headers =
            [
                ("Content-Disposition", $"attachment; filename*=UTF-8''{Uri.EscapeDataString(Path.GetFileName(file))}"),
                ("Accept-Ranges", "bytes"),
                ("X-Content-Type-Options", "nosniff"),
                ("Cache-Control", "no-store"),
            ];

            if (partial)
            {
                headers.Add(("Content-Range", string.Create(CultureInfo.InvariantCulture, $"bytes {from}-{from + count - 1}/{input.Length}")));
            }

            await http.WriteHeadAsync(partial ? 206 : 200, count, "application/octet-stream", headers, ending.Token);

            if (request.Method == "HEAD")
            {
                return true;
            }

            input.Position = from;
            var buffer = new byte[128 * 1024];
            var end = from + count;

            while (count > 0)
            {
                var read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, count)), ending.Token);

                if (read == 0)
                {
                    // It became shorter meanwhile; the promised length cannot be kept.
                    return false;
                }

                ending.CancelAfter(_stallTimeout);
                await stream.WriteAsync(buffer.AsMemory(0, read), ending.Token);
                count -= read;
            }

            await stream.FlushAsync(ending.Token);

            if (end == input.Length)
            {
                Downloaded?.Invoke(this, file);
            }

            return true;
        }
    }

    private async Task<bool> TakeFileAsync(HttpConnection http, HttpRequest request, CancellationTokenSource ending)
    {
        if (request.ContentLength < 0)
        {
            await http.WriteStatusAsync(400, ending.Token);
            return false;
        }

        Directory.CreateDirectory(_folder);

        if (Free(_folder) - (100L * 1024 * 1024) < request.ContentLength)
        {
            await http.WriteStatusAsync(507, ending.Token);
            return false;
        }

        var name = IncomingName.Clean(request.Query.GetValueOrDefault("name") ?? string.Empty, "Fenpo");
        var partial = Path.Combine(_folder, $"{Guid.NewGuid():N}.fenpo-part");
        string target;

        try
        {
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await http.CopyBodyAsync(request, output, ending.Token, request.ContentLength, () => ending.CancelAfter(_stallTimeout));
            }

            lock (_lock)
            {
                target = IncomingName.UniquePath(_folder, name);
                File.Move(partial, target);
            }

            MarkOfTheWeb.Apply(target);
        }
        catch
        {
            File.Delete(partial);
            throw;
        }

        await http.WriteStatusAsync(200, ending.Token);
        _logger.LogInformation("A file came over the shared page");
        Received?.Invoke(this, target);
        return true;
    }

    // A folder on another computer does not tell; the copy then ends by itself when it is full.
    private static long Free(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return long.MaxValue;
        }
    }

    // One range, as browsers ask for when a download goes on; anything else gets the whole file.
    private static (long From, long Count, bool Partial) Range(string? header, long length)
    {
        if (header is null || !header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || header[6..].Split('-') is not [var first, var last])
        {
            return (0, length, false);
        }

        if (first.Length == 0 || !long.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var from) || from >= length)
        {
            return (0, length, false);
        }

        var to = long.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? Math.Min(asked, length - 1) : length - 1;
        return to < from ? (0, length, false) : (from, to - from + 1, true);
    }
}
