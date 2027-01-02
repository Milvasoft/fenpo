using Fenpo.Core.SystemWindows;

namespace Fenpo.SystemWindows;

/// <summary>
/// The installed Fenpo this helper belongs to.
/// </summary>
internal static unsafe class Packages
{
    /// <summary>
    /// Gets the folder Windows keeps installed packages in; no program of the user can write there.
    /// </summary>
    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");

    /// <summary>
    /// Says whether any version of a family is there.
    /// </summary>
    /// <param name="family">Package family.</param>
    /// <returns>True when it is, or when that cannot be told.</returns>
    public static bool IsInstalled(string family)
    {
        try
        {
            return Directory.EnumerateDirectories(Folder).Any(d => SystemClient.IsPackageOf(Path.GetFileName(d), family));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Says whether a process is the Fenpo that may ask.
    /// </summary>
    /// <param name="process">The process.</param>
    /// <param name="family">Package family that may.</param>
    /// <returns>True when it may.</returns>
    public static bool IsFenpo(nint process, string family)
    {
        const int room = 1024;
        var text = stackalloc char[room];
        var length = (uint)room;

        if (Native.GetPackageFamilyName(process, &length, text) != 0)
        {
            return false;
        }

        var itsFamily = new string(text);
        length = room;

        if (Native.GetPackageFullName(process, &length, text) != 0)
        {
            return false;
        }

        var fullName = new string(text);
        length = room;

        if (Native.GetStagedPackagePathByFullName(fullName, &length, text) != 0)
        {
            return false;
        }

        var folder = new string(text);
        length = room;
        return Native.QueryFullProcessImageNameW(process, 0, text, &length) != 0 && SystemClient.IsFenpo(family, itsFamily, folder, new string(text), Folder);
    }

    /// <summary>
    /// Takes the service off the PC; its file goes at the next restart.
    /// </summary>
    public static void RemoveService()
    {
        const uint delete = 0x10000;
        const uint connect = 1;
        var manager = Native.OpenSCManagerW(null, null, connect);

        if (manager != 0)
        {
            var service = Native.OpenServiceW(manager, SystemWire.ServiceName, delete);

            if (service != 0)
            {
                _ = Native.DeleteService(service);
                _ = Native.CloseServiceHandle(service);
            }

            _ = Native.CloseServiceHandle(manager);
        }

        // MOVEFILE_DELAY_UNTIL_REBOOT
        _ = Native.MoveFileExW(Environment.ProcessPath!, null, 4);
    }
}
