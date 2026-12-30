using System.Runtime.InteropServices;

namespace Fenpo.App.Helpers;

/// <summary>
/// The speakers Windows plays on now. In one place: .NET keeps one type for a COM class, so a second declaration of it
/// cannot be used next to the first.
/// </summary>
internal static class Speakers
{
    /// <summary>
    /// Opens a part of the default speakers.
    /// </summary>
    /// <typeparam name="T">COM interface, e.g. the volume.</typeparam>
    /// <param name="id">Windows' id of the speakers.</param>
    /// <returns>The part.</returns>
    /// <exception cref="COMException">There are no speakers.</exception>
    public static T Open<T>(out string id)
    {
        return Part<T>(Default(out id));
    }

    /// <summary>
    /// Opens a part of certain speakers.
    /// </summary>
    /// <typeparam name="T">COM interface, e.g. the volume.</typeparam>
    /// <param name="id">Windows' id of the speakers.</param>
    /// <returns>The part.</returns>
    /// <exception cref="COMException">They are gone.</exception>
    public static T Open<T>(string id)
    {
        Marshal.ThrowExceptionForHR(Enumerator().GetDevice(id, out var device));
        return Part<T>(device);
    }

    /// <summary>
    /// Gets Windows' id of the default speakers.
    /// </summary>
    /// <returns>The id.</returns>
    /// <exception cref="COMException">There are no speakers.</exception>
    public static string DefaultId()
    {
        Default(out var id);
        return id;
    }

    private static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumerator();

    private static T Part<T>(IMMDevice device)
    {
        var iid = typeof(T).GUID;
        Marshal.ThrowExceptionForHR(device.Activate(ref iid, 1, 0, out var activated));
        return (T)activated;
    }

    private static IMMDevice Default(out string id)
    {
        Marshal.ThrowExceptionForHR(Enumerator().GetDefaultAudioEndpoint(0, 1, out var device)); // eRender, eMultimedia
        Marshal.ThrowExceptionForHR(device.GetId(out id));
        return device;
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out nint devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object activated);

        [PreserveSig]
        int OpenPropertyStore(int access, out nint properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
}
