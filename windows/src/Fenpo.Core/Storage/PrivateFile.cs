using System.Text.Json;

namespace Fenpo.Core.Storage;

/// <summary>
/// A list or table of personal things (messages, calls, notifications) in a file only this Windows user can read.
/// </summary>
/// <typeparam name="T">What the file holds.</typeparam>
/// <param name="path">Full path.</param>
/// <param name="protect">Encrypts for this user.</param>
/// <param name="unprotect">Decrypts.</param>
/// <param name="plainPath">The unencrypted file an earlier version left; taken over once and deleted.</param>
public sealed class PrivateFile<T>(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect, string? plainPath = null)
    where T : class
{
    private readonly string _path = path;
    private readonly Func<byte[], byte[]> _protect = protect;
    private readonly Func<byte[], byte[]> _unprotect = unprotect;
    private readonly string? _plainPath = plainPath;

    /// <summary>
    /// Reads the file.
    /// </summary>
    /// <returns>The content; null when there is none or it cannot be read.</returns>
    public T? Read()
    {
        var (value, state) = SafeFile.Read(_path, content => JsonSerializer.Deserialize<T>(_unprotect(content)));

        // One that cannot be opened now may be fine: nothing is replaced.
        if (_plainPath is null || state == StoredFileState.Unreadable || !File.Exists(_plainPath))
        {
            return value;
        }

        if (value is null)
        {
            value = SafeFile.Read(_plainPath, content => JsonSerializer.Deserialize<T>(content), useCopy: false).Value;

            if (value is null)
            {
                return null;
            }

            Write(value);
        }

        File.Delete(_plainPath);
        return value;
    }

    /// <summary>
    /// Writes the file.
    /// </summary>
    /// <param name="value">New content.</param>
    public void Write(T value) => SafeFile.Write(_path, _protect(JsonSerializer.SerializeToUtf8Bytes(value)));

    /// <summary>
    /// Deletes the file and its copy.
    /// </summary>
    public void Delete() => SafeFile.Delete(_path);
}
