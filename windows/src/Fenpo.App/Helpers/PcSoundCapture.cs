using System.Runtime.InteropServices;
using Fenpo.Core.Media;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Helpers;

/// <summary>
/// Takes what the PC plays (WASAPI loopback of the default speakers) as 16-bit stereo at 48 kHz, in packets of 20 ms.
/// Windows converts to that format. Follows the user to other speakers. Silence that no program plays gives no packets.
/// </summary>
public sealed partial class PcSoundCapture : IDisposable
{
    private const uint _loopback = 0x00020000;
    private const uint _convert = 0x80000000;
    private const uint _convertWell = 0x08000000;
    private const uint _silent = 0x2;
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(8);
    private static readonly TimeSpan _deviceCheck = TimeSpan.FromSeconds(2);

    private readonly Action<PcmPacket> _onPacket;
    private readonly ILogger _logger;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;

    /// <summary>
    /// Initializes a new instance of the <see cref="PcSoundCapture"/> class and starts capturing.
    /// </summary>
    /// <param name="onPacket">Called on the capture thread for every 20 ms of sound.</param>
    /// <param name="logger">Logger.</param>
    public PcSoundCapture(Action<PcmPacket> onPacket, ILogger logger)
    {
        _onPacket = onPacket;
        _logger = logger;
        _thread = new Thread(Run) { IsBackground = true, Name = "Fenpo PC sound", Priority = ThreadPriority.AboveNormal };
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

    // Speakers that were unplugged end one round; the next one opens whatever is the default then.
    private void Run()
    {
        var packets = new PcmPackets();
        var failed = false;

        while (!_stop.IsSet)
        {
            try
            {
                CaptureDefault(packets);
                failed = false;
            }
            catch (Exception exception) when (exception is COMException or InvalidCastException)
            {
                if (!failed)
                {
                    _logger.LogInformation("The PC's sound cannot be taken for now (0x{Result:X8})", exception.HResult);
                }

                failed = true;
                _stop.Wait(TimeSpan.FromSeconds(1));
            }
        }
    }

    private void CaptureDefault(PcmPackets packets)
    {
        var client = Speakers.Open<IAudioClient>(out var id);
        var format = new WaveFormat { Tag = 1, Channels = PcmPackets.Channels, Rate = PcmPackets.Rate, BytesPerSecond = PcmPackets.Rate * 4, BlockAlign = 4, Bits = 16 };
        Marshal.ThrowExceptionForHR(client.Initialize(0, _loopback | _convert | _convertWell, 1_000_000, 0, ref format, 0));
        var iid = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref iid, out var service));
        var capture = (IAudioCaptureClient)service;
        Marshal.ThrowExceptionForHR(client.Start());
        var sinceCheck = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            while (!_stop.Wait(_pause))
            {
                Take(capture, packets);

                if (sinceCheck.Elapsed > _deviceCheck)
                {
                    sinceCheck.Restart();

                    if (Speakers.DefaultId() != id)
                    {
                        _logger.LogInformation("The PC plays on other speakers now");
                        return;
                    }
                }
            }
        }
        finally
        {
            client.Stop();
            Marshal.ReleaseComObject(capture);
            Marshal.ReleaseComObject(client);
        }
    }

    private unsafe void Take(IAudioCaptureClient capture, PcmPackets packets)
    {
        while (true)
        {
            Marshal.ThrowExceptionForHR(capture.GetNextPacketSize(out var waiting));

            if (waiting == 0)
            {
                return;
            }

            Marshal.ThrowExceptionForHR(capture.GetBuffer(out var data, out var frames, out var flags, 0, 0));
            var length = (int)frames * 4;

            foreach (var packet in packets.Add((flags & _silent) != 0 ? new byte[length] : new ReadOnlySpan<byte>((void*)data, length)))
            {
                _onPacket(packet);
            }

            Marshal.ThrowExceptionForHR(capture.ReleaseBuffer(frames));
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort Tag;
        public ushort Channels;
        public uint Rate;
        public uint BytesPerSecond;
        public ushort BlockAlign;
        public ushort Bits;
        public ushort Extra;
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int shareMode, uint flags, long duration, long period, ref WaveFormat format, nint session);

        [PreserveSig]
        int GetBufferSize(out uint frames);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint frames);

        [PreserveSig]
        int IsFormatSupported(int shareMode, ref WaveFormat format, nint closest);

        [PreserveSig]
        int GetMixFormat(out nint format);

        [PreserveSig]
        int GetDevicePeriod(out long normal, out long least);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(nint handle);

        [PreserveSig]
        int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out nint data, out uint frames, out uint flags, nint devicePosition, nint counterPosition);

        [PreserveSig]
        int ReleaseBuffer(uint frames);

        [PreserveSig]
        int GetNextPacketSize(out uint frames);
    }
}
