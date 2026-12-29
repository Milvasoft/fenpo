using System.Security.Cryptography;
using Fenpo.Core.Storage;
using Windows.Storage;

namespace Fenpo.App.Services;

/// <summary>
/// Files with messages, calls and notifications: encrypted for this Windows user, so another account or a copy of the
/// disk shows nothing of them.
/// </summary>
public sealed class PrivateStorage
{
    private static readonly byte[] _entropy = "Fenpo.Private"u8.ToArray();

    /// <summary>
    /// Opens a file.
    /// </summary>
    /// <typeparam name="T">What it holds.</typeparam>
    /// <param name="name">Name without extension; an unencrypted "name.json" from an earlier version is taken over.</param>
    /// <returns>The file.</returns>
    public PrivateFile<T> Open<T>(string name)
        where T : class
    {
        var folder = ApplicationData.Current.LocalFolder.Path;
        return new PrivateFile<T>(
            Path.Combine(folder, name + ".dat"),
            content => ProtectedData.Protect(content, _entropy, DataProtectionScope.CurrentUser),
            content => ProtectedData.Unprotect(content, _entropy, DataProtectionScope.CurrentUser),
            Path.Combine(folder, name + ".json"));
    }
}
