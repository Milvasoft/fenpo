using System.Runtime.InteropServices;

namespace Fenpo.App.Helpers;

/// <summary>
/// How sound is written: WAVEFORMATEX.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SoundFormat
{
    public ushort Tag;
    public ushort Channels;
    public uint Rate;
    public uint BytesPerSecond;
    public ushort BlockAlign;
    public ushort Bits;
    public ushort Extra;
}

/// <summary>
/// A connection to speakers or a microphone.
/// </summary>
[ComImport]
[Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    [PreserveSig]
    int Initialize(int shareMode, uint flags, long duration, long period, ref SoundFormat format, nint session);

    [PreserveSig]
    int GetBufferSize(out uint frames);

    [PreserveSig]
    int GetStreamLatency(out long latency);

    [PreserveSig]
    int GetCurrentPadding(out uint frames);

    [PreserveSig]
    int IsFormatSupported(int shareMode, ref SoundFormat format, nint closest);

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
