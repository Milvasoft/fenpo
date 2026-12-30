using System.Text.Json;

namespace Fenpo.App.Services;

/// <summary>
/// The last time Fenpo started itself again because its window hung. A file of its own: the settings' lock may be held
/// by the very thread that hangs.
/// </summary>
/// <param name="At">When.</param>
/// <param name="WasOpen">Whether the window was open; otherwise Fenpo comes back in the tray.</param>
/// <param name="Said">Whether the user was told after the restart.</param>
public sealed record HangRecord(DateTimeOffset At, bool WasOpen, bool Said = false)
{
    // A start long after is not the one the record was written for (Windows may have been shut down in between).
    private static readonly TimeSpan _fresh = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Reads the record.
    /// </summary>
    /// <param name="path">File.</param>
    /// <returns>The record, or null when there is none or it cannot be read.</returns>
    public static HangRecord? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<HangRecord>(File.ReadAllBytes(path)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the record.
    /// </summary>
    /// <param name="path">File.</param>
    /// <returns>False when it could not be written.</returns>
    public bool Write(string path)
    {
        try
        {
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(this));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether this start is the one after the hang and nobody was told yet.
    /// </summary>
    /// <param name="now">Now.</param>
    /// <returns>True once.</returns>
    public bool IsNews(DateTimeOffset now) => !Said && now >= At && now - At < _fresh;
}
