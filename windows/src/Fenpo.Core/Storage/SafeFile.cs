using System.Text;

namespace Fenpo.Core.Storage;

/// <summary>
/// How reading a stored file went.
/// </summary>
public enum StoredFileState
{
    /// <summary>There is no file yet.</summary>
    Missing,

    /// <summary>The file is whole.</summary>
    Good,

    /// <summary>The file was damaged and the copy from before the last change was used.</summary>
    Restored,

    /// <summary>The file is damaged and so is its copy, or there is none.</summary>
    Damaged,

    /// <summary>The file could not be opened, for example because another program holds it; what it says is unknown.</summary>
    Unreadable,
}

/// <summary>
/// Small files Fenpo cannot lose: written beside the file, flushed to the disk and then put in its place, with the file
/// from before kept as a copy. A crash or a power cut leaves the old or the new content, never half of it.
/// </summary>
public static class SafeFile
{
    private const string _temporary = ".tmp";
    private const string _copy = ".bak";
    private const string _damaged = ".damaged";
    private const int _attempts = 5;
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(60);

    /// <summary>
    /// Writes a file.
    /// </summary>
    /// <param name="path">Full path.</param>
    /// <param name="content">New content.</param>
    /// <param name="keepCopy">False for files whose older content must never be used again (nonce counters).</param>
    public static void Write(string path, byte[] content, bool keepCopy = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + _temporary;

        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(content);
            file.Flush(flushToDisk: true);
        }

        if (keepCopy && File.Exists(path))
        {
            File.Replace(temporary, path, path + _copy, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temporary, path, overwrite: true);
        }
    }

    /// <summary>
    /// Writes a text file.
    /// </summary>
    /// <param name="path">Full path.</param>
    /// <param name="content">New content.</param>
    /// <param name="keepCopy">See <see cref="Write(string, byte[], bool)"/>.</param>
    public static void Write(string path, string content, bool keepCopy = true) => Write(path, Encoding.UTF8.GetBytes(content), keepCopy);

    /// <summary>
    /// Reads a file, or its copy when the file is damaged or gone. A damaged file is set aside under another name before
    /// it is written over, so nothing in it is lost for good.
    /// </summary>
    /// <typeparam name="T">What the file holds.</typeparam>
    /// <param name="path">Full path.</param>
    /// <param name="parse">Reads the content; null or an exception means that it is damaged.</param>
    /// <param name="useCopy">False for files whose older content must never be used again.</param>
    /// <returns>The content, or null, and how reading went.</returns>
    public static (T? Value, StoredFileState State) Read<T>(string path, Func<byte[], T?> parse, bool useCopy = true)
        where T : class
    {
        var state = StoredFileState.Missing;

        if (File.Exists(path))
        {
            var content = TryReadAll(path);

            if (content is not null && TryParse(content, parse) is { } value)
            {
                return (value, StoredFileState.Good);
            }

            state = content is null ? StoredFileState.Unreadable : StoredFileState.Damaged;
        }

        if (state == StoredFileState.Damaged)
        {
            TryCopy(path, path + _damaged);
        }

        if (useCopy && File.Exists(path + _copy) && TryReadAll(path + _copy) is { } copied && TryParse(copied, parse) is { } copy)
        {
            // Back in its place, or the next change would keep the damaged file as the copy.
            if (state != StoredFileState.Unreadable)
            {
                TryCopy(path + _copy, path);
            }

            return (copy, StoredFileState.Restored);
        }

        return (null, state);
    }

    /// <summary>
    /// Deletes a file with its copies.
    /// </summary>
    /// <param name="path">Full path.</param>
    public static void Delete(string path)
    {
        foreach (var file in new[] { path, path + _copy, path + _temporary, path + _damaged })
        {
            File.Delete(file);
        }
    }

    // Virus scanners and backups hold a file for a moment.
    private static byte[]? TryReadAll(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == _attempts)
                {
                    return null;
                }

                Thread.Sleep(_pause);
            }
        }
    }

    private static T? TryParse<T>(byte[] content, Func<byte[], T?> parse)
        where T : class
    {
        try
        {
            return parse(content);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Whatever the content did to the reader: it is not what was written.
            return null;
        }
    }

    private static void TryCopy(string from, string to)
    {
        try
        {
            File.Copy(from, to, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What was read is used all the same.
        }
    }
}
