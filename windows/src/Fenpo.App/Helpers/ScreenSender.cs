using System.Runtime.InteropServices;
using System.Threading.Channels;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Core.SystemWindows;
using Fenpo.Protocol.V1;
using Fenpo.Transport.Media;
using Google.Protobuf;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Helpers;

/// <summary>
/// A screen of this PC that somebody looks at.
/// </summary>
/// <param name="monitor">The screen.</param>
/// <param name="video">How it is sent.</param>
internal sealed class ShownScreen(MonitorPlace monitor, VideoFormat video)
{
    /// <summary>Gets the screen.</summary>
    public MonitorPlace Monitor { get; } = monitor;

    /// <summary>Gets how it is sent.</summary>
    public VideoFormat Video { get; } = video;

    /// <summary>Gets or sets a value indicating whether the next picture has to be a whole one.</summary>
    public bool KeyFrameWanted { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the pointer is in the picture.</summary>
    public bool WithPointer { get; set; } = true;

    /// <summary>
    /// Gets or sets what connects to the system helper, which sees the lock screen and Windows' question for administrator
    /// rights; null for somebody who may not see those.
    /// </summary>
    public Func<SystemWay?>? Protected { get; set; }
}

/// <summary>
/// Writes one of the PC's screens, and its sound when wanted, on a connection.
/// </summary>
internal static class ScreenSender
{
    // After the last change the picture is sent a few times more: the first one after a change is coarse.
    private const int _refinements = 4;

    // On a slow connection one of them, about 300 ms after the change, is given the bits to be sharp.
    private const int _sharpRefinement = 1;

    // Until that one has arrived its delay says nothing about the connection.
    private static readonly TimeSpan _sharpTravels = TimeSpan.FromSeconds(1);

    // Between the parts of a large picture, so that it does not flood a Wi-Fi router.
    private static readonly TimeSpan _breath = TimeSpan.FromMilliseconds(0.5);

    // The lock screen and Windows' questions: enough to see what one types and clicks.
    private static readonly TimeSpan _protectedLook = TimeSpan.FromMilliseconds(50);

    // About 200 ms: when the network holds the sound up, the oldest goes, so it does not play later and later.
    private const int _mostSoundWaiting = 10;

    /// <summary>
    /// Sends pictures until it is cancelled or the PC is locked. One after another: the next picture is taken once the last
    /// one is on its way, so a slow network gives fewer pictures instead of late ones.
    /// </summary>
    /// <param name="shown">Screen.</param>
    /// <param name="connection">Connection.</param>
    /// <param name="withSound">Whether the PC's sound goes along.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Why it ended by itself.</returns>
    public static async Task<PcScreenState> SendAsync(ShownScreen shown, MediaConnection connection, bool withSound, ILogger logger, CancellationToken cancellationToken)
    {
        using var gate = new SemaphoreSlim(1, 1);
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var heard = withSound ? SendSoundAsync(connection, gate, logger, ended.Token) : Task.CompletedTask;

        try
        {
            return await SendPicturesAsync(shown, connection, gate, logger, cancellationToken);
        }
        finally
        {
            await ended.CancelAsync();
            await heard;
        }
    }

    private static async Task<PcScreenState> SendPicturesAsync(ShownScreen shown, MediaConnection connection, SemaphoreSlim gate, ILogger logger, CancellationToken cancellationToken)
    {
        var hidden = shown.Protected is not null && NativeMethods.IsLocked();
        using var screen = new ScreenPictures(shown.Monitor.Handle, shown.Video.Width, shown.Video.Height, shown.WithPointer, capture: !hidden);
        using var behind = new ProtectedPictures(shown, logger);
        using var timer = new HighTimer();
        using var datagrams = new ScreenDatagrams(connection, logger);
        var viaDatagrams = false;
        using var encoding = new Encoding(shown.Video, screen, logger);
        var bitrate = new BitrateControl(shown.Video.BitrateKbps);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var next = TimeSpan.Zero;
        var lockCheck = TimeSpan.Zero;
        var locked = 0;
        var refinements = 0;
        var first = true;
        var renewals = 0;
        var measureFrom = TimeSpan.Zero;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A new connection starts with a whole picture.
            if (connection.Renewals != renewals)
            {
                renewals = connection.Renewals;
                shown.KeyFrameWanted = true;
            }

            // First its turn, then the picture: the other way round it would be old by the time it is encoded.
            if (next - clock.Elapsed is { Ticks: > 0 } early)
            {
                timer.Wait(early);
            }

            // The other way starts with a whole picture too.
            var line = datagrams.Current();

            if (line is not null != viaDatagrams || line?.TakeKeyFrameWish() == true)
            {
                viaDatagrams = line is not null;
                shown.KeyFrameWanted = true;
            }

            screen.WithPointer = shown.WithPointer;
            var nowHidden = shown.Protected is not null && NativeMethods.IsLocked();

            if (nowHidden != hidden)
            {
                try
                {
                    // Windows shows its own question and the lock screen only to the helper; afterwards Fenpo looks again itself.
                    screen.Capture(!nowHidden);
                    hidden = nowHidden;
                    shown.KeyFrameWanted = true;
                    logger.LogInformation("{Where} is in front", hidden ? "A protected desktop" : "The user's desktop");
                }
                catch (COMException exception)
                {
                    // Just after unlocking Windows may not be ready yet; the next turn tries again.
                    logger.LogInformation("The screen cannot be captured yet: {Reason}", exception.Message);
                }
            }

            bool changed;

            if (hidden)
            {
                changed = behind.Take(screen);

                if (!changed)
                {
                    timer.Wait(_protectedLook);
                }
            }
            else
            {
                changed = screen.Wait(refinements > 0 || shown.KeyFrameWanted ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromMilliseconds(250));
            }

            if (clock.Elapsed - lockCheck > TimeSpan.FromSeconds(1))
            {
                lockCheck = clock.Elapsed;

                // Windows' question for administrator rights looks the same for a moment; the picture stands still then.
                locked = NativeMethods.IsLocked() && !(hidden && behind.Sees) ? locked + 1 : 0;

                if (locked == 5)
                {
                    return PcScreenState.Locked;
                }
            }

            if (changed)
            {
                refinements = _refinements;
                first = false;
            }
            else if (first || (refinements == 0 && !shown.KeyFrameWanted))
            {
                continue;
            }
            else
            {
                refinements = Math.Max(0, refinements - 1);
            }

            var time = clock.Elapsed;
            next = next + encoding.Between > time ? next + encoding.Between : time;
            var sharp = !changed && refinements == _sharpRefinement && bitrate.KbpsAtRest > bitrate.Kbps;

            if (sharp)
            {
                encoding.SetBitrate(bitrate.KbpsAtRest);
            }

            var picture = AnnexB.Read(encoding.Encode(screen, time, shown.KeyFrameWanted));

            if (sharp)
            {
                encoding.SetBitrate(bitrate.Kbps);
                measureFrom = time + _sharpTravels;
            }

            if (picture.Picture.Length == 0 || (connection.Renewals != renewals && !picture.KeyFrame))
            {
                continue;
            }

            if (picture.KeyFrame)
            {
                shown.KeyFrameWanted = false;
            }

            if (line is not null)
            {
                line.SendPicture(picture, Micro(time), () => timer.Wait(_breath));

                if (line.Delay is { } delay && time >= measureFrom && bitrate.Sent(delay, clock.Elapsed))
                {
                    encoding.SetBitrate(bitrate.Kbps);
                }

                continue;
            }

            if (picture.KeyFrame)
            {
                await WriteAsync(connection, gate, new StreamPacket { Track = StreamTrack.Video, PtsUs = Micro(time), CodecConfig = true, Data = UnsafeByteOperations.UnsafeWrap(picture.Config) }, cancellationToken);
            }

            var leaves = clock.Elapsed;
            await WriteAsync(connection, gate, new StreamPacket { Track = StreamTrack.Video, PtsUs = Micro(time), KeyFrame = picture.KeyFrame, Data = UnsafeByteOperations.UnsafeWrap(picture.Picture) }, cancellationToken);

            if (time >= measureFrom && bitrate.Sent(clock.Elapsed - leaves, clock.Elapsed))
            {
                encoding.SetBitrate(bitrate.Kbps);
            }
        }
    }

    private static async Task SendSoundAsync(MediaConnection connection, SemaphoreSlim gate, ILogger logger, CancellationToken cancellationToken)
    {
        var waiting = Channel.CreateBounded<PcmPacket>(new BoundedChannelOptions(_mostSoundWaiting) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        try
        {
            using var capture = new PcSoundCapture(packet => waiting.Writer.TryWrite(packet), logger);

            await foreach (var packet in waiting.Reader.ReadAllAsync(cancellationToken))
            {
                await WriteAsync(connection, gate, new StreamPacket { Track = StreamTrack.Audio, PtsUs = packet.TimeUs, Data = UnsafeByteOperations.UnsafeWrap(packet.Data) }, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The picture's side says why.
        }
    }

    private static ulong Micro(TimeSpan time) => (ulong)(time.Ticks / 10);

    private static async Task WriteAsync(MediaConnection connection, SemaphoreSlim gate, StreamPacket packet, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);

        try
        {
            await connection.WriteAsync(packet, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// The pictures of the system helper, fetched while a protected desktop is in front.
    /// </summary>
    private sealed class ProtectedPictures(ShownScreen shown, ILogger logger) : IDisposable
    {
        private static readonly TimeSpan _again = TimeSpan.FromSeconds(1);

        private SystemWay? _way;
        private long _tried = -1;

        /// <summary>Gets a value indicating whether the last look worked.</summary>
        public bool Sees { get; private set; }

        public bool Take(ScreenPictures screen)
        {
            if (shown.Protected is not { } open)
            {
                Close();
                return false;
            }

            if (_way is null && (_tried < 0 || System.Diagnostics.Stopwatch.GetElapsedTime(_tried) > _again))
            {
                _tried = System.Diagnostics.Stopwatch.GetTimestamp();
                _way = open();
            }

            var area = shown.Monitor.Area;
            var sight = _way?.Look(new SystemArea(area.Left, area.Top, area.Right, area.Bottom, shown.WithPointer), screen.Take) ?? SystemSight.Failed;

            if (sight == SystemSight.Failed && Sees)
            {
                logger.LogInformation("The system helper sees nothing any more");
            }

            Sees = sight != SystemSight.Failed;

            if (!Sees)
            {
                Close();
            }

            return sight == SystemSight.New;
        }

        public void Dispose() => Close();

        private void Close()
        {
            Sees = false;
            _way?.Dispose();
            _way = null;
        }
    }

    /// <summary>
    /// The graphics card's encoder, or Windows' own on the processor where that does not work.
    /// </summary>
    private sealed class Encoding : IDisposable
    {
        // More is too much for a processor beside everything else it does.
        private const uint _mostOnProcessor = 60;
        private const uint _mostPixelsOnProcessor = 1920 * 1200;

        private readonly VideoFormat _video;
        private readonly ILogger _logger;
        private ScreenEncoder _encoder;
        private uint _kbps;

        public Encoding(VideoFormat video, ScreenPictures screen, ILogger logger)
        {
            _video = video;
            _logger = logger;
            _kbps = video.BitrateKbps;

            try
            {
                _encoder = GpuEncoder.Open(screen.Device, video.Width, video.Height, Math.Max(1, video.Fps), _kbps);
                Between = TimeSpan.FromSeconds(1d / Math.Max(1, video.Fps));
            }
            catch (COMException exception)
            {
                _logger.LogInformation("The graphics card does not encode the screen: {Reason} (0x{Result:X8})", exception.Message, exception.HResult);
                _encoder = OnProcessor();
            }

            _logger.LogInformation("Encoding the screen: {Width}x{Height}, up to {Fps:F0} pictures a second, {Kbps} kbps, {Encoder}", video.Width, video.Height, 1 / Between.TotalSeconds, _kbps, _encoder.Name);
        }

        public TimeSpan Between { get; private set; }

        public byte[] Encode(ScreenPictures screen, TimeSpan time, bool keyFrame)
        {
            try
            {
                return _encoder.Encode(screen, time, keyFrame);
            }
            catch (COMException exception) when (_encoder is GpuEncoder)
            {
                _logger.LogWarning("The graphics card's encoder failed: {Reason} (0x{Result:X8}); the processor goes on", exception.Message, exception.HResult);
                _encoder.Dispose();
                _encoder = OnProcessor();
                return _encoder.Encode(screen, time, keyFrame: true);
            }
        }

        public void SetBitrate(uint kbps)
        {
            _kbps = kbps;
            _encoder.SetBitrate(kbps);
        }

        public void Dispose() => _encoder.Dispose();

        private H264Encoder OnProcessor()
        {
            var fps = Math.Clamp(_video.Fps, 1, _video.Width * _video.Height <= _mostPixelsOnProcessor ? _mostOnProcessor : _mostOnProcessor / 2);
            Between = TimeSpan.FromSeconds(1d / fps);
            return new H264Encoder(_video.Width, _video.Height, fps, _kbps);
        }
    }
}
