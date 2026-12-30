using System.Runtime.InteropServices;
using Fenpo.Core.Media;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Helpers;

/// <summary>
/// Plays the phone's microphone on certain speakers, a virtual cable's, with little delay (WASAPI). Windows converts to
/// what the speakers want.
/// </summary>
internal sealed partial class CablePlayer : IDisposable
{
    private const uint _convert = 0x80000000;
    private const uint _convertWell = 0x08000000;
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(5);

    private readonly string _speakers;
    private readonly MicBuffer _sound;
    private readonly ILogger _logger;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;

    /// <summary>
    /// Initializes a new instance of the <see cref="CablePlayer"/> class and starts playing.
    /// </summary>
    /// <param name="speakers">Windows' id of the speakers.</param>
    /// <param name="sound">What to play.</param>
    /// <param name="logger">Logger.</param>
    public CablePlayer(string speakers, MicBuffer sound, ILogger logger)
    {
        _speakers = speakers;
        _sound = sound;
        _logger = logger;
        _thread = new Thread(Run) { IsBackground = true, Name = "Fenpo phone microphone", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _stop.Set();

        if (_thread.Join(TimeSpan.FromSeconds(2)))
        {
            _stop.Dispose();
        }
    }

    // The cable's format can be changed while it plays, which ends one round.
    private void Run()
    {
        while (!_stop.IsSet)
        {
            try
            {
                Play();
            }
            catch (Exception exception) when (exception is COMException or InvalidCastException)
            {
                _logger.LogInformation("The virtual cable cannot be played on for now (0x{Result:X8})", exception.HResult);
                _stop.Wait(TimeSpan.FromSeconds(1));
            }
        }
    }

    private unsafe void Play()
    {
        var client = Speakers.Open<IAudioClient>(_speakers);
        var format = new SoundFormat { Tag = 1, Channels = 1, Rate = MicBuffer.Rate, BytesPerSecond = MicBuffer.Rate * 2, BlockAlign = 2, Bits = 16 };
        Marshal.ThrowExceptionForHR(client.Initialize(0, _convert | _convertWell, 400_000, 0, ref format, 0));
        Marshal.ThrowExceptionForHR(client.GetBufferSize(out var size));
        var iid = typeof(IAudioRenderClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref iid, out var service));
        var render = (IAudioRenderClient)service;
        Marshal.ThrowExceptionForHR(client.Start());

        // 20 ms are always on their way; the rest of the lead waits in the buffer.
        var ahead = Math.Min(size, MicBuffer.Rate / 50);

        try
        {
            while (!_stop.Wait(_pause))
            {
                Marshal.ThrowExceptionForHR(client.GetCurrentPadding(out var waiting));

                if (waiting >= ahead)
                {
                    continue;
                }

                var frames = ahead - waiting;
                Marshal.ThrowExceptionForHR(render.GetBuffer(frames, out var data));
                _sound.Take(new Span<short>((void*)data, (int)frames));
                Marshal.ThrowExceptionForHR(render.ReleaseBuffer(frames, 0));
            }
        }
        finally
        {
            client.Stop();
            Marshal.ReleaseComObject(render);
            Marshal.ReleaseComObject(client);
        }
    }

    [ComImport]
    [Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig]
        int GetBuffer(uint frames, out nint data);

        [PreserveSig]
        int ReleaseBuffer(uint frames, uint flags);
    }
}
