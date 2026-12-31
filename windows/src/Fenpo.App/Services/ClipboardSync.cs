using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using Fenpo.App.Helpers;
using Fenpo.Core.Peers;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Fenpo.Transport.Peers;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Fenpo.App.Services;

/// <summary>
/// One entry in the clipboard page's list.
/// </summary>
/// <param name="Text">Text or link; null for an image.</param>
/// <param name="ImagePng">PNG bytes of an image, or null.</param>
/// <param name="FromPhone">True when it came from the phone, false when this PC sent it.</param>
/// <param name="At">When it was copied.</param>
/// <param name="Pc">Name of the other PC it came from, or null.</param>
public sealed record ClipboardEntry(string? Text, byte[]? ImagePng, bool FromPhone, DateTimeOffset At, string? Pc = null);

/// <summary>
/// Shares the clipboard with Fenpo on the phones: what is copied on the PC goes to every phone while sharing is on, what
/// a phone sends lands on the PC's clipboard, and the phone can ask for the PC's clipboard (ClipboardRequest).
/// Content that password managers mark as private never leaves the PC. The user's other PCs share it too, those the user
/// lets.
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="link">Connections to other PCs.</param>
/// <param name="pcs">The other PCs.</param>
/// <param name="settings">Settings.</param>
/// <param name="logger">Logger.</param>
public sealed class ClipboardSync(PhoneChannel channel, PeerLink link, PairedPcs pcs, ISettingsStore settings, ILogger<ClipboardSync> logger) : IHostedService
{
    private const int _maxImageBytes = 512 * 1024;

    // A message to another PC is at most 1 MB.
    private const int _maxForPc = (1024 * 1024) - 4096;
    private const int _historyLength = 20;

    // Apps often set the clipboard twice in a row (a preview, then the final image); the last one wins.
    private static readonly TimeSpan _settle = TimeSpan.FromMilliseconds(300);

    // Windows re-encodes an image Fenpo puts on the clipboard, so its bytes no longer match what the phone sent;
    // changes right after Fenpo's own are Fenpo's.
    private static readonly TimeSpan _ownChangeWindow = TimeSpan.FromSeconds(2);

    // Something copied longer ago would surprise on the phone.
    private static readonly TimeSpan _waitsFor = TimeSpan.FromMinutes(5);

    // Set by password managers and other apps that do not want the content watched or synced.
    private static readonly string[] _privateFormats = ["ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore"];

    private readonly PhoneChannel _channel = channel;
    private readonly PeerLink _link = link;
    private readonly PairedPcs _pcs = pcs;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<ClipboardSync> _logger = logger;
    private readonly Lock _lock = new();
    private readonly List<ClipboardEntry> _history = [];
    private DispatcherQueue? _dispatcher;
    private string? _lastFingerprint;

    // Copied by Fenpo for this PC only (a verification code): not sent when the phone asks, not listed.
    private string? _privateText;
    private DateTimeOffset _ownChangeUntil;
    private int _changeGeneration;
    private Copied? _last;

    /// <summary>
    /// Raised from any thread when the list changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the latest entries, newest first. Kept in memory only.
    /// </summary>
    public IReadOnlyList<ClipboardEntry> History
    {
        get
        {
            lock (_lock)
            {
                return [.. _history];
            }
        }
    }

    /// <summary>
    /// Starts watching the clipboard on the UI thread. Call once after the main window exists.
    /// </summary>
    /// <param name="dispatcher">UI thread dispatcher.</param>
    public void AttachUi(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        dispatcher.Post(() => Clipboard.ContentChanged += (sender, e) => _ = OnPcClipboardChangedAsync());
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) => _ = OnMessageAsync(message);
        _channel.HelloReceived += (sender, message) => _ = SendWaitingAsync(message);
        _link.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.Clipboard && message.Pc.SharesClipboard)
            {
                OnPcItem(message.Pc, message.Envelope.Clipboard);
            }
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Adds sample entries to the list, for the screenshot checks (<c>--sample</c>).
    /// </summary>
    public void ShowSamples()
    {
        Remember(new ClipboardEntry("482 913", null, FromPhone: true, DateTimeOffset.Now.AddMinutes(-14)));
        Remember(new ClipboardEntry("docker compose -f deploy.yml up -d --build", null, FromPhone: false, DateTimeOffset.Now.AddMinutes(-5)));
        Remember(new ClipboardEntry("https://www.openstreetmap.org/search?query=Moda%20Sahili", null, FromPhone: true, DateTimeOffset.Now.AddMinutes(-1)));
    }

    /// <summary>
    /// Puts an entry from the list back on the PC's clipboard (without sending it to the phone again).
    /// </summary>
    /// <param name="entry">Entry.</param>
    public void CopyToPc(ClipboardEntry entry) => _dispatcher?.Post(() => _ = SetPcClipboardAsync(entry.Text, entry.ImagePng));

    /// <summary>
    /// Copies a text as if the user had.
    /// </summary>
    /// <param name="text">Text.</param>
    public void Copy(string text) => _dispatcher?.Post(() => _ = SetPcClipboardAsync(text, null));

    /// <summary>
    /// Puts a one-time code or the like on the PC's clipboard only: not to the phone, not in the list here and not in
    /// the Windows clipboard history.
    /// </summary>
    /// <param name="text">Text.</param>
    public void CopyPrivately(string text) => _dispatcher?.Post(() => _ = SetPcClipboardAsync(text, null, isPrivate: true));

    /// <summary>
    /// Puts a file on the PC's clipboard, a picture also as a picture, without sending it to the phone it came from.
    /// </summary>
    /// <param name="path">File.</param>
    /// <returns>False when the file is gone or the clipboard is in use.</returns>
    public async Task<bool> CopyFileAsync(string path)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return _dispatcher?.Post(async () => done.TrySetResult(await SetPcClipboardFileAsync(path))) == true && await done.Task;
    }

    private static string Fingerprint(string? text, byte[]? image) => text is not null ? "t:" + text : "i:" + Convert.ToHexString(SHA256.HashData(image ?? []));

    private static bool IsLink(string text) => !text.Any(char.IsWhiteSpace) && Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static async Task<byte[]?> ReadImageAsPngAsync(DataPackageView view)
    {
        var reference = await view.GetBitmapAsync();
        using var source = await reference.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(source);
        using var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        using var target = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, target);
        encoder.SetSoftwareBitmap(pixels);
        await encoder.FlushAsync();
        var bytes = new byte[target.Size];
        target.Seek(0);
        await target.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    private void Remember(ClipboardEntry entry)
    {
        lock (_lock)
        {
            _history.Insert(0, entry);

            if (_history.Count > _historyLength)
            {
                _history.RemoveRange(_historyLength, _history.Count - _historyLength);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // UI thread: the clipboard can only be read there.
    private async Task<(string? Text, byte[]? Image)?> ReadPcClipboardAsync(int maxImage = _maxImageBytes)
    {
        var view = Clipboard.GetContent();

        if (_privateFormats.Any(view.Contains))
        {
            return null;
        }

        if (view.Contains(StandardDataFormats.Text))
        {
            var text = await view.GetTextAsync();
            return string.IsNullOrEmpty(text) || text == _privateText ? null : (text, null);
        }

        if (view.Contains(StandardDataFormats.Bitmap))
        {
            var png = await ReadImageAsPngAsync(view);
            return png is { Length: > 0 } && png.Length <= maxImage ? (null, png) : null;
        }

        return null;
    }

    /// <summary>
    /// Sends text to the phone's clipboard; the PC's own stays as it is.
    /// </summary>
    /// <param name="text">Text.</param>
    /// <returns>False when it could not be sent.</returns>
    public Task<bool> SendTextAsync(string text) => _channel.SendAsync(ItemEnvelope(text, null));

    private static Envelope ItemEnvelope(string? text, byte[]? image)
    {
        var item = new ClipboardItem { ItemId = Guid.NewGuid().ToString(), CreatedAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow) };

        if (text is null)
        {
            item.Image = new ClipboardImage { MimeType = "image/png", Data = ByteString.CopyFrom(image) };
        }
        else if (IsLink(text))
        {
            item.Url = text;
        }
        else
        {
            item.Text = text;
        }

        return new Envelope { Clipboard = item };
    }

    private async Task OnPcClipboardChangedAsync()
    {
        try
        {
            if (DateTimeOffset.Now < _ownChangeUntil)
            {
                return;
            }

            var generation = ++_changeGeneration;
            await Task.Delay(_settle);

            if (generation != _changeGeneration || DateTimeOffset.Now < _ownChangeUntil)
            {
                return;
            }

            // The last copy counts, also when it is one that must not be sent.
            _last = null;

            var toPhone = _settings.Current.ClipboardShared && _channel.Phones.Count > 0;
            var toPcs = _pcs.All.Where(p => p.SharesClipboard && _link.GrantedBy(p.DeviceId).Clipboard).ToList();

            if (!toPhone && toPcs.Count == 0)
            {
                return;
            }

            if (await ReadPcClipboardAsync(toPcs.Count > 0 ? _maxForPc : _maxImageBytes) is not { } content)
            {
                return;
            }

            // Fenpo itself put this here (from the phone or the list): do not send it back.
            var fingerprint = Fingerprint(content.Text, content.Image);

            if (fingerprint == _lastFingerprint)
            {
                return;
            }

            _lastFingerprint = fingerprint;
            var listed = false;

            if (System.Text.Encoding.UTF8.GetByteCount(content.Text ?? string.Empty) <= _maxForPc)
            {
                foreach (var pc in toPcs)
                {
                    if (await _link.SendAsync(pc.DeviceId, ItemEnvelope(content.Text, content.Image)))
                    {
                        _logger.LogInformation("Clipboard {Kind} sent to {Name}", content.Text is null ? "image" : "text", pc.Name);
                        listed = true;
                    }
                }
            }

            if (listed)
            {
                Remember(new ClipboardEntry(content.Text, content.Image, FromPhone: false, DateTimeOffset.Now));
            }

            if (!toPhone || content.Image?.Length > _maxImageBytes)
            {
                return;
            }

            // Phones that are away now get it when they come back soon enough.
            var copied = new Copied(content.Text, content.Image, DateTimeOffset.Now) { Listed = listed };
            _last = copied;

            foreach (var phone in _channel.Offering(Capability.Clipboard))
            {
                await SendAsync(phone, copied);
            }
        }
        catch (Exception exception)
        {
            // The clipboard is often locked by another app for a moment; the next copy tries again.
            _logger.LogDebug(exception, "Reading the PC clipboard failed");
        }
    }

    // Copied while the phone was away: it gets the last one when it comes back soon enough.
    private async Task SendWaitingAsync(ChannelMessage hello)
    {
        if (_last is not { } copied || !_channel.Supports(hello.Device.DeviceId, Capability.Clipboard) || !_settings.Current.ClipboardShared || DateTimeOffset.Now - copied.At > _waitsFor)
        {
            return;
        }

        try
        {
            await SendAsync(hello.Device.DeviceId, copied);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Sending the waiting clipboard item failed");
        }
    }

    // Once to each phone. One that is too large for Bluetooth, which often comes first, gets another chance over Wi‑Fi.
    private async Task SendAsync(string phone, Copied copied)
    {
        lock (copied.Sent)
        {
            if (!copied.Sent.Add(phone))
            {
                return;
            }
        }

        var sent = await _channel.SendToAsync(phone, ItemEnvelope(copied.Text, copied.Image));
        _logger.LogInformation("Clipboard {Kind} to {Phone} ({Length} characters or bytes): {Sent}", copied.Text is null ? "image" : "text", _channel.NameOf(phone), copied.Text?.Length ?? copied.Image!.Length, sent);

        lock (copied.Sent)
        {
            if (!sent)
            {
                copied.Sent.Remove(phone);
                return;
            }

            if (copied.Listed)
            {
                return;
            }

            copied.Listed = true;
        }

        Remember(new ClipboardEntry(copied.Text, copied.Image, FromPhone: false, copied.At));
    }

    private async Task OnMessageAsync(ChannelMessage message)
    {
        try
        {
            switch (message.Envelope.BodyCase)
            {
                case Envelope.BodyOneofCase.Clipboard:
                    await OnPhoneItemAsync(message);
                    break;
                case Envelope.BodyOneofCase.ClipboardRequest:
                    await OnPhoneRequestAsync(message);
                    break;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Handling {Body} from {Phone} failed", message.Envelope.BodyCase, message.Device.Name);
        }
    }

    private async Task OnPhoneItemAsync(ChannelMessage message)
    {
        if (!_settings.Current.ClipboardShared)
        {
            await _channel.ReplyAsync(message, new Envelope { Error = new Error { Code = ErrorCode.Declined, Message = "Clipboard sharing is off on the PC" } });
            return;
        }

        var item = message.Envelope.Clipboard;
        var (text, image) = Read(item);

        if (text is null && image is null)
        {
            return;
        }

        // Newer than what this PC still holds for a phone that is away.
        _last = null;
        _logger.LogInformation("Clipboard {Kind} from {Phone}{Sensitive}", item.ContentCase, message.Device.Name, item.Sensitive ? " (sensitive)" : string.Empty);
        _dispatcher?.Post(() => _ = SetPcClipboardAsync(text, image));

        // A password or a code goes to the clipboard but not into the list.
        if (!item.Sensitive)
        {
            Remember(new ClipboardEntry(text, image, FromPhone: true, DateTimeOffset.Now));
        }
    }

    private static (string? Text, byte[]? Image) Read(ClipboardItem item) => item.ContentCase switch
    {
        ClipboardItem.ContentOneofCase.Text => (item.Text, null),
        ClipboardItem.ContentOneofCase.Url => (item.Url, null),
        ClipboardItem.ContentOneofCase.Image => (null, item.Image.Data.ToByteArray()),
        _ => (null, null),
    };

    private void OnPcItem(PairedPc pc, ClipboardItem item)
    {
        var (text, image) = Read(item);

        if (text is null && image is null)
        {
            return;
        }

        _logger.LogInformation("Clipboard {Kind} from {Name}", item.ContentCase, pc.Name);
        _dispatcher?.Post(() => _ = SetPcClipboardAsync(text, image));

        if (!item.Sensitive)
        {
            Remember(new ClipboardEntry(text, image, FromPhone: false, DateTimeOffset.Now, pc.Name));
        }
    }

    private async Task OnPhoneRequestAsync(ChannelMessage message)
    {
        if (!_settings.Current.ClipboardShared || _dispatcher is null)
        {
            await _channel.ReplyAsync(message, new Envelope { Error = new Error { Code = ErrorCode.Declined, Message = "Clipboard sharing is off on the PC" } });
            return;
        }

        var read = new TaskCompletionSource<(string? Text, byte[]? Image)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(async () =>
        {
            try
            {
                read.TrySetResult(await ReadPcClipboardAsync());
            }
            catch (Exception exception)
            {
                read.TrySetException(exception);
            }
        });

        var content = await read.Task.WaitAsync(TimeSpan.FromSeconds(3));

        if (content is null)
        {
            await _channel.ReplyAsync(message, new Envelope { Error = new Error { Code = ErrorCode.InvalidRequest, Message = "The PC clipboard holds no text or image" } });
            return;
        }

        var reply = ItemEnvelope(content.Value.Text, content.Value.Image);

        if (!await _channel.ReplyAsync(message, reply))
        {
            await _channel.ReplyAsync(message, new Envelope { Error = new Error { Code = ErrorCode.Unsupported, Message = "The clipboard item does not fit Bluetooth" } });
            return;
        }

        Remember(new ClipboardEntry(content.Value.Text, content.Value.Image, FromPhone: false, DateTimeOffset.Now));
    }

    // UI thread.
    private async Task<bool> SetPcClipboardFileAsync(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            var package = new DataPackage();
            package.SetStorageItems([file]);

            if (file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                package.SetBitmap(await UprightAsync(file));
            }

            _privateText = null;
            _ownChangeUntil = DateTimeOffset.Now + _ownChangeWindow;
            Clipboard.SetContent(package);
            Clipboard.Flush();
            return true;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Putting a file on the PC clipboard failed");
            return false;
        }
    }

    // Phones store a picture as the sensor sees it and note how to turn it; programs that paste pixels ignore the note.
    internal static async Task<RandomAccessStreamReference> UprightAsync(StorageFile file)
    {
        try
        {
            using var picture = await file.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(picture);
            var properties = await decoder.BitmapProperties.GetPropertiesAsync(["System.Photo.Orientation"]);

            if (properties.TryGetValue("System.Photo.Orientation", out var orientation) && orientation.Value is ushort and not 1)
            {
                using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
                var upright = new InMemoryRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, upright);
                encoder.SetSoftwareBitmap(bitmap);
                await encoder.FlushAsync();
                upright.Seek(0);
                return RandomAccessStreamReference.CreateFromStream(upright);
            }
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or IOException or ArgumentException)
        {
            // A kind of picture without such a note, or one Windows cannot read: as it is.
        }

        return RandomAccessStreamReference.CreateFromFile(file);
    }

    // UI thread.
    private async Task SetPcClipboardAsync(string? text, byte[]? image, bool isPrivate = false)
    {
        try
        {
            var package = new DataPackage();

            if (text is not null)
            {
                package.SetText(text);
            }
            else if (image is not null)
            {
                var stream = new InMemoryRandomAccessStream();
                await stream.WriteAsync(image.AsBuffer());
                stream.Seek(0);
                package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            }

            _privateText = isPrivate ? text : null;
            _lastFingerprint = Fingerprint(text, image);
            _ownChangeUntil = DateTimeOffset.Now + _ownChangeWindow;

            if (isPrivate)
            {
                Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
            }
            else
            {
                Clipboard.SetContent(package);
            }

            // Stays on the clipboard after Fenpo quits.
            Clipboard.Flush();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Setting the PC clipboard failed");
        }
    }

    // What was copied on this PC last, and which phones have it.
    private sealed record Copied(string? Text, byte[]? Image, DateTimeOffset At)
    {
        public HashSet<string> Sent { get; } = [];

        public bool Listed { get; set; }
    }
}
