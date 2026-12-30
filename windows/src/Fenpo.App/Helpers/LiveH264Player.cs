using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using DirectN;
using DirectN.Extensions;
using Fenpo.Protocol.V1;
using Fenpo.Video;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Helpers;

/// <summary>
/// Plays a live H.264 stream from the phone (video.proto): Windows' H.264 decoder (the same one Fenpo Kamera uses)
/// turns every frame into a picture as soon as it arrives, and <see cref="FrameReady"/> hands it to
/// <see cref="Controls.LiveVideoView"/>. With a graphics card the picture is decoded and converted to BGRA there
/// (<see cref="VideoConverter"/>) and never comes back to the processor; without one it is decoded and converted on
/// the processor. While <see cref="Paused"/> frames are skipped, not decoded. Windows' media player was dropped: after
/// a few seconds it showed only the key frames of a stream that came in evenly at 30 frames a second. Used by the
/// screen mirror window and the camera preview.
/// </summary>
public sealed class LiveH264Player : IDisposable
{
    // Frames go in but no picture has come out for this long: the decoder lost its reference (the phone switched
    // lenses or paused) and waits for a key frame; the phone is asked for one at once.
    private static readonly TimeSpan Stall = TimeSpan.FromMilliseconds(500);

    private static int _mediaFoundation;

    private readonly ChannelReader<StreamPacket> _packets;
    private readonly ILogger _logger;
    private readonly Action _keyFrameNeeded;
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;
    private readonly Stopwatch _sinceShown = Stopwatch.StartNew();
    private readonly Stopwatch _sinceKeyFrameAsked = Stopwatch.StartNew();
    private readonly Stopwatch _window = Stopwatch.StartNew();
    private readonly VideoConverter? _converter;
    private readonly H264Decoder _decoder;
    private readonly H264Decoder.PictureHandler _onPicture;
    private byte[] _config = [];
    private byte[] _picture = [];
    private bool _decoding;
    private bool _wasPaused;
    private int _framesIn;
    private int _picturesOut;
    private int _keyFrames;
    private TimeSpan _longestGap;

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveH264Player"/> class and starts playing.
    /// </summary>
    /// <param name="packets">The stream's packets; only video is used.</param>
    /// <param name="width">Encoded width.</param>
    /// <param name="height">Encoded height.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="keyFrameNeeded">Called when the picture cannot go on without a key frame (ask the phone for one).</param>
    public LiveH264Player(ChannelReader<StreamPacket> packets, uint width, uint height, ILogger logger, Action keyFrameNeeded)
    {
        _packets = packets;
        _logger = logger;
        _keyFrameNeeded = keyFrameNeeded;
        Size = (width == 0 ? 1280 : width, height == 0 ? 720 : height);

        if (Interlocked.Exchange(ref _mediaFoundation, 1) == 0)
        {
            Functions.MFStartup(0x00020070, 1).ThrowOnError(); // MF_VERSION, MFSTARTUP_LITE
        }

        _converter = VideoConverter.TryCreate(logger);
        _decoder = new H264Decoder(Size.Width, Size.Height, _converter?.Device ?? 0, _converter is not null, text => _logger.LogInformation("Live stream: {Text}", text))
        {
            SystemMemory = _converter is null,
        };
        _onPicture = OnPicture;

        _thread = new Thread(Run) { IsBackground = true, Name = "Fenpo live video" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>
    /// Receives a picture, valid only during the call: a BGRA texture on <see cref="Device"/>, or BGRA bytes.
    /// </summary>
    /// <param name="texture">An ID3D11Texture2D (BGRA, <see cref="Size"/>), or 0.</param>
    /// <param name="bgra">When <paramref name="texture"/> is 0: 4 bytes a pixel, rows without padding.</param>
    public delegate void FrameHandler(nint texture, ReadOnlySpan<byte> bgra);

    /// <summary>
    /// A picture is ready, on the decoding thread, at <see cref="Size"/>.
    /// </summary>
    public event FrameHandler? FrameReady;

    /// <summary>
    /// Gets the size the stream was announced with; pictures have this size.
    /// </summary>
    public (uint Width, uint Height) Size { get; }

    /// <summary>
    /// Gets the ID3D11Device the textures of <see cref="FrameReady"/> are on, or 0 when pictures come as bytes.
    /// </summary>
    public nint Device => _converter?.Device ?? 0;

    /// <summary>
    /// Gets or sets a value indicating whether nobody can see the picture (the window is minimized, hidden, or a game
    /// fills its screen): frames are then skipped instead of decoded, and the picture starts again at a key frame.
    /// </summary>
    public bool Paused { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        _stop.Cancel();

        if (_thread.Join(TimeSpan.FromSeconds(2)))
        {
            _decoder.Dispose();
            _converter?.Dispose();
        }
    }

    private void Run()
    {
        try
        {
            RunAsync().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }
        catch (ChannelClosedException)
        {
        }
        finally
        {
            _decoder.Reset();
        }
    }

    private async Task RunAsync()
    {
        var cancellationToken = _stop.Token;

        while (await _packets.WaitToReadAsync(cancellationToken))
        {
            while (!cancellationToken.IsCancellationRequested && _packets.TryRead(out var packet))
            {
                if (packet.Track != StreamTrack.Video)
                {
                    continue;
                }

                if (packet.CodecConfig)
                {
                    _config = packet.Data.ToByteArray();
                    continue;
                }

                if (Paused)
                {
                    _wasPaused = true;
                    continue;
                }

                if (_wasPaused)
                {
                    // Back in view: the frames skipped meanwhile are gone, so the picture starts again at a key frame.
                    _wasPaused = false;
                    _decoding = false;
                    _decoder.Flush();
                    _sinceKeyFrameAsked.Restart();
                    _keyFrameNeeded();
                }

                if (!_decoding && !packet.KeyFrame)
                {
                    continue;
                }

                Decode(packet);
                Measure(packet.KeyFrame);
            }
        }
    }

    private void Decode(StreamPacket packet)
    {
        try
        {
            byte[] data = packet.KeyFrame ? [.. _config, .. packet.Data.Span] : packet.Data.ToByteArray();
            _decoder.Decode(data, (long)packet.PtsUs * 10, _onPicture);
            _decoding = true;
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or ArgumentException)
        {
            _logger.LogWarning("Decoding the live stream failed, starting again at the next key frame: {Reason}", exception.Message);
            _decoder.Reset();
            _converter?.ForgetInputs();
            _decoding = false;
            AskForKeyFrame();
        }
    }

    private void OnPicture(in Nv12Picture picture)
    {
        if (picture.Texture != 0 && _converter is not null)
        {
            _converter.Convert(picture, Size.Width, Size.Height);
            Shown();
            FrameReady?.Invoke(_converter.Output, default);
            return;
        }

        Show(picture);
    }

    // Decoded NV12 (decoder's size and stride) to BGRA at the announced size on the processor, then out to the view.
    private unsafe void Show(in Nv12Picture picture)
    {
        var width = (int)Math.Min(Size.Width, (uint)picture.Width) & ~1;
        var height = (int)Math.Min(Size.Height, (uint)picture.Height) & ~1;
        var length = (int)(Size.Width * Size.Height * 4);

        if (_picture.Length != length)
        {
            _picture = new byte[length];
        }

        fixed (byte* bgra = _picture)
        {
            ToBgra(picture.Luma, picture.Chroma, picture.Stride, bgra, (int)Size.Width * 4, width, height);
        }

        Shown();
        FrameReady?.Invoke(0, _picture);
    }

    private void Shown()
    {
        _longestGap = _sinceShown.Elapsed > _longestGap ? _sinceShown.Elapsed : _longestGap;
        _sinceShown.Restart();
        _picturesOut++;
    }

    // BT.709 limited range, the phones' HD default; rows in parallel bands.
    private static unsafe void ToBgra(byte* luma, byte* chroma, int stride, byte* bgra, int bgraStride, int width, int height)
    {
        var lumaStart = (nint)luma;
        var chromaStart = (nint)chroma;
        var target = (nint)bgra;
        var bands = Math.Clamp(Environment.ProcessorCount, 1, 8);
        var rowsPerBand = ((height / 2) + bands - 1) / bands * 2;

        Parallel.For(0, bands, band =>
        {
            var first = band * rowsPerBand;
            var last = Math.Min(height, first + rowsPerBand);

            for (var row = first; row < last; row++)
            {
                var y = (byte*)lumaStart + (row * stride);
                var uv = (byte*)chromaStart + ((row / 2) * stride);
                var output = (byte*)target + (row * bgraStride);

                for (var column = 0; column < width; column += 2)
                {
                    var u = uv[column] - 128;
                    var v = uv[column + 1] - 128;
                    var red = (459 * v) + 128;
                    var green = (-55 * u) - (136 * v) + 128;
                    var blue = (541 * u) + 128;

                    for (var pixel = 0; pixel < 2; pixel++)
                    {
                        var c = (y[column + pixel] - 16) * 298;
                        var o = output + ((column + pixel) * 4);
                        o[0] = Clamp((c + blue) >> 8);
                        o[1] = Clamp((c + green) >> 8);
                        o[2] = Clamp((c + red) >> 8);
                        o[3] = 255;
                    }
                }
            }
        });
    }

    private static byte Clamp(int value) => (byte)Math.Clamp(value, 0, 255);

    private void AskForKeyFrame()
    {
        if (_sinceKeyFrameAsked.Elapsed > Stall)
        {
            _sinceKeyFrameAsked.Restart();
            _keyFrameNeeded();
        }
    }

    // Every few seconds: frames in, pictures out, key frames, and the longest wait between two pictures.
    private void Measure(bool keyFrame)
    {
        _framesIn++;
        _keyFrames += keyFrame ? 1 : 0;

        if (keyFrame)
        {
            _sinceKeyFrameAsked.Restart();
        }
        else if (_sinceShown.Elapsed > Stall)
        {
            _logger.LogInformation("Live stream: no picture for {Ms} ms while frames come in; asking the phone for a key frame", (int)_sinceShown.Elapsed.TotalMilliseconds);
            AskForKeyFrame();
        }

        if (_window.Elapsed >= TimeSpan.FromSeconds(3))
        {
            var seconds = _window.Elapsed.TotalSeconds;
            _logger.LogInformation("Live stream: {In:F1} frames/s in, {Out:F1} pictures/s out, {KeyFrames} key frames, {Queued} waiting, longest gap {Gap} ms, {Where}", _framesIn / seconds, _picturesOut / seconds, _keyFrames, _packets.Count, (int)_longestGap.TotalMilliseconds, _decoder.UsesGpu ? "graphics card" : "processor");
            _framesIn = 0;
            _picturesOut = 0;
            _keyFrames = 0;
            _longestGap = TimeSpan.Zero;
            _window.Restart();
        }
    }
}
