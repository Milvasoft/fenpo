using System.Threading.Channels;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Protocol.V1;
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

    /// <summary>Gets a value indicating whether the pointer is in the picture.</summary>
    public bool WithPointer { get; init; } = true;
}

/// <summary>
/// Writes one of the PC's screens, and its sound when wanted, on a connection.
/// </summary>
internal static class ScreenSender
{
    // After the last change the picture is sent a few times more: the first one after a change is coarse.
    private const int _refinements = 4;

    // About 200 ms: when the network holds the sound up, the oldest goes, so it does not play later and later.
    private const int _mostSoundWaiting = 10;

    /// <summary>
    /// Sends pictures until it is cancelled or the PC is locked. One after another: the next picture is taken once the last
    /// one is on its way, so a slow network gives fewer pictures instead of late ones.
    /// </summary>
    /// <param name="shown">Screen.</param>
    /// <param name="connection">Connection.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="sound">Logger for the PC's sound, which goes along then; null for the picture alone.</param>
    /// <returns>Why it ended by itself.</returns>
    public static async Task<PcScreenState> SendAsync(ShownScreen shown, MediaConnection connection, CancellationToken cancellationToken, ILogger? sound = null)
    {
        using var gate = new SemaphoreSlim(1, 1);
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var heard = sound is null ? Task.CompletedTask : SendSoundAsync(connection, gate, sound, ended.Token);

        try
        {
            return await SendPicturesAsync(shown, connection, gate, cancellationToken);
        }
        finally
        {
            await ended.CancelAsync();
            await heard;
        }
    }

    private static async Task<PcScreenState> SendPicturesAsync(ShownScreen shown, MediaConnection connection, SemaphoreSlim gate, CancellationToken cancellationToken)
    {
        var fps = Math.Max(1, shown.Video.Fps);
        var between = TimeSpan.FromSeconds(1d / fps);
        using var screen = new ScreenPictures(shown.Monitor.Handle, shown.Video.Width, shown.Video.Height, shown.WithPointer);
        using var encoder = new H264Encoder(shown.Video.Width, shown.Video.Height, fps, shown.Video.BitrateKbps);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lastSent = TimeSpan.FromSeconds(-1);
        var lockCheck = TimeSpan.Zero;
        var locked = 0;
        var refinements = 0;
        var first = true;
        var renewals = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A new connection starts with a whole picture.
            if (connection.Renewals != renewals)
            {
                renewals = connection.Renewals;
                shown.KeyFrameWanted = true;
            }

            var changed = screen.Wait(refinements > 0 || shown.KeyFrameWanted ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromMilliseconds(250));

            if (clock.Elapsed - lockCheck > TimeSpan.FromSeconds(1))
            {
                lockCheck = clock.Elapsed;

                // Windows' question for administrator rights looks the same for a moment; the picture stands still then.
                locked = NativeMethods.IsLocked() ? locked + 1 : 0;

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

            if (between - (clock.Elapsed - lastSent) is { Ticks: > 0 } early)
            {
                await Task.Delay(early, cancellationToken);
            }

            var time = lastSent = clock.Elapsed;
            var wanted = shown.KeyFrameWanted;
            var picture = AnnexB.Read(encoder.Encode(screen.Last, time, wanted));

            if (picture.Picture.Length == 0 || (connection.Renewals != renewals && !picture.KeyFrame))
            {
                continue;
            }

            if (picture.KeyFrame)
            {
                shown.KeyFrameWanted = false;
                await WriteAsync(connection, gate, new StreamPacket { Track = StreamTrack.Video, PtsUs = Micro(time), CodecConfig = true, Data = UnsafeByteOperations.UnsafeWrap(picture.Config) }, cancellationToken);
            }

            await WriteAsync(connection, gate, new StreamPacket { Track = StreamTrack.Video, PtsUs = Micro(time), KeyFrame = picture.KeyFrame, Data = UnsafeByteOperations.UnsafeWrap(picture.Picture) }, cancellationToken);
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
}
