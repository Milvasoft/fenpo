using System.Security.Cryptography;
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
    private bool _unknown;

    /// <summary>
    /// Reads the file.
    /// </summary>
    /// <returns>The content; null when there is none or it cannot be read.</returns>
    public T? Read()
    {
        var (value, state) = SafeFile.Read(_path, content => JsonSerializer.Deserialize<T>(_unprotect(content)));

        // One that cannot be opened now may be fine: nothing is replaced until it could be read.
        _unknown = state == StoredFileState.Unreadable && value is null;

        return _plainPath is null || state == StoredFileState.Unreadable || !File.Exists(_plainPath) ? value : TakeOver(value, _plainPath);
    }

    /// <summary>
    /// Writes the file.
    /// </summary>
    /// <param name="value">New content.</param>
    /// <exception cref="IOException">Also when an existing file could not be opened: what it holds would be lost.</exception>
    public void Write(T value)
    {
        if (_unknown)
        {
            throw new IOException("The file from before could not be opened, so it is not replaced.");
        }

        SafeFile.Write(_path, _protect(JsonSerializer.SerializeToUtf8Bytes(value)));
    }

    /// <summary>
    /// Deletes the file and its copy.
    /// </summary>
    public void Delete()
    {
        SafeFile.Delete(_path);
        _unknown = false;
    }

    // The unencrypted file goes only once its content is in the encrypted one; until then the next start tries again.
    private T? TakeOver(T? value, string plainPath)
    {
        try
        {
            if (value is null)
            {
                byte[] content = [];
                (value, var state) = SafeFile.Read(
                    plainPath,
                    read =>
                    {
                        content = read;
                        return JsonSerializer.Deserialize<T>(read);
                    },
                    useCopy: false);

                if (state == StoredFileState.Unreadable)
                {
                    _unknown = true;
                    return null;
                }

                if (value is null)
                {
                    // Damaged: set aside like any other, but not readable for everyone.
                    SafeFile.Write(_path + ".damaged", _protect(content), keepCopy: false);
                }
                else
                {
                    Write(value);
                }
            }

            SafeFile.Delete(plainPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // Held by another program for now.
        }

        return value;
    }
}
