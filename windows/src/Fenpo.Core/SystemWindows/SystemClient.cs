namespace Fenpo.Core.SystemWindows;

/// <summary>
/// Decides who may use the system helper. Whoever may can press Yes on Windows' question for administrator rights, so
/// only the Fenpo that was installed with it gets in: from its own package, out of the folder no program of the user can
/// write to.
/// </summary>
public static class SystemClient
{
    private const string _program = "Fenpo.exe";

    /// <summary>
    /// Says whether a program is that Fenpo.
    /// </summary>
    /// <param name="expectedFamily">Package family the helper was installed for.</param>
    /// <param name="family">Package family of the program; null without a package.</param>
    /// <param name="packageFolder">Folder of its package.</param>
    /// <param name="programPath">The program's file.</param>
    /// <param name="protectedFolder">The folder of installed packages, e.g. <c>C:\Program Files\WindowsApps</c>.</param>
    /// <returns>True when it may.</returns>
    public static bool IsFenpo(string expectedFamily, string? family, string? packageFolder, string? programPath, string protectedFolder)
    {
        if (expectedFamily.Length == 0 || !string.Equals(family, expectedFamily, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(packageFolder) || string.IsNullOrEmpty(programPath))
        {
            return false;
        }

        var folder = Path.GetFullPath(packageFolder);
        return string.Equals(Path.GetDirectoryName(folder), Path.GetFullPath(protectedFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetFullPath(programPath), Path.Combine(folder, _program), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Says whether the folder of a package belongs to a family, whatever the version.
    /// </summary>
    /// <param name="folderName">E.g. <c>Name_1.0.0.0_x64__publisher</c>.</param>
    /// <param name="family">E.g. <c>Name_publisher</c>.</param>
    /// <returns>True when it does.</returns>
    public static bool IsPackageOf(string folderName, string family)
    {
        var at = family.LastIndexOf('_');
        return at > 0 && folderName.StartsWith(family[..(at + 1)], StringComparison.OrdinalIgnoreCase) && folderName.EndsWith($"__{family[(at + 1)..]}", StringComparison.OrdinalIgnoreCase);
    }
}
