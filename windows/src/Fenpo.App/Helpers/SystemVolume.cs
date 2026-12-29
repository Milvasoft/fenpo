using System.Runtime.InteropServices;

namespace Fenpo.App.Helpers;

/// <summary>
/// The master volume of the default playback device (Core Audio, IAudioEndpointVolume), for the phone's volume
/// buttons on "Playing on the PC".
/// </summary>
internal static class SystemVolume
{
    /// <summary>
    /// Gets the volume from 0 to 100, or null when there is no playback device.
    /// </summary>
    /// <returns>Percent.</returns>
    public static uint? Get()
    {
        try
        {
            var endpoint = Endpoint();
            Marshal.ThrowExceptionForHR(endpoint.GetMasterVolumeLevelScalar(out var level));
            return (uint)Math.Round(level * 100);
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sets the volume.
    /// </summary>
    /// <param name="percent">0 to 100.</param>
    /// <returns>True when set.</returns>
    public static bool Set(uint percent)
    {
        try
        {
            var endpoint = Endpoint();
            var context = Guid.Empty;
            return endpoint.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref context) >= 0;
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            return false;
        }
    }

    /// <summary>
    /// Gets whether the speakers are muted.
    /// </summary>
    /// <returns>True or false; null when there is no speaker.</returns>
    public static bool? IsMuted()
    {
        try
        {
            Marshal.ThrowExceptionForHR(Endpoint().GetMute(out var muted));
            return muted != 0;
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>
    /// Mutes the speakers in use when they are not muted yet.
    /// </summary>
    /// <returns>Their id for <see cref="Unmute"/>; null when nothing was changed.</returns>
    public static string? Mute()
    {
        try
        {
            var context = Guid.Empty;
            var speakers = Speakers.Open<IAudioEndpointVolume>(out var id);
            return speakers.GetMute(out var muted) >= 0 && muted == 0 && speakers.SetMute(1, ref context) >= 0 ? id : null;
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>
    /// Turns speakers on again, also when others are in use by now.
    /// </summary>
    /// <param name="id">What <see cref="Mute"/> returned.</param>
    public static void Unmute(string id)
    {
        try
        {
            var context = Guid.Empty;
            Speakers.Open<IAudioEndpointVolume>(id).SetMute(0, ref context);
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            // Unplugged: Windows forgets nothing, but nobody hears them either.
        }
    }

    private static IAudioEndpointVolume Endpoint() => Speakers.Open<IAudioEndpointVolume>(out _);

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeNotify(IntPtr notify);

        [PreserveSig]
        int UnregisterControlChangeNotify(IntPtr notify);

        [PreserveSig]
        int GetChannelCount(out uint count);

        [PreserveSig]
        int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);

        [PreserveSig]
        int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);

        [PreserveSig]
        int GetMasterVolumeLevel(out float levelDb);

        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float level);

        [PreserveSig]
        int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);

        [PreserveSig]
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);

        [PreserveSig]
        int GetChannelVolumeLevel(uint channel, out float levelDb);

        [PreserveSig]
        int GetChannelVolumeLevelScalar(uint channel, out float level);

        [PreserveSig]
        int SetMute(int mute, ref Guid eventContext);

        [PreserveSig]
        int GetMute(out int mute);
    }
}
