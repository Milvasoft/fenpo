using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Fenpo.App.Helpers;

/// <summary>
/// The pictures Windows has for files: a preview of what is in one, or the icon of its type.
/// </summary>
public static class FilePictures
{
    private const uint _size = 512;
    private const int _longestExtension = 12;

    private static byte[]? _blank;

    /// <summary>
    /// Gets the preview File Explorer would show for a file, or the icon of its type; Fenpo's logo where Windows only has
    /// an empty page.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="folder">A folder of Fenpo's own for empty files.</param>
    /// <returns>An encoded picture, and whether it shows what is in the file.</returns>
    public static async Task<(byte[] Picture, bool IsPreview)> OfAsync(string path, string folder)
    {
        var (picture, isPreview) = await AskAsync(path);

        if (isPreview)
        {
            return (picture, true);
        }

        _blank ??= (await AskAsync(await EmptyAsync(folder, string.Empty))).Picture;
        return picture.Length == 0 || picture.AsSpan().SequenceEqual(_blank)
            ? (await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "Throw", "Logo.png")), false)
            : (picture, false);
    }

    /// <summary>
    /// Gets the icon of a file that is not here yet. Windows only tells it for a file, so an empty one stands in.
    /// </summary>
    /// <param name="name">The file's name, as another device gave it.</param>
    /// <param name="folder">A folder of Fenpo's own for empty files.</param>
    /// <returns>An encoded picture.</returns>
    public static async Task<byte[]> OfTypeAsync(string name, string folder)
    {
        var extension = Path.GetExtension(name);
        var isPlain = extension.Length is >= 2 and <= _longestExtension && extension.Skip(1).All(char.IsAsciiLetterOrDigit);
        return (await OfAsync(await EmptyAsync(folder, isPlain ? extension.ToLowerInvariant() : string.Empty), folder)).Picture;
    }

    private static async Task<string> EmptyAsync(string folder, string extension)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "file" + extension);

        if (!File.Exists(path))
        {
            await File.WriteAllBytesAsync(path, []);
        }

        return path;
    }

    private static async Task<(byte[] Picture, bool IsPreview)> AskAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, _size, ThumbnailOptions.UseCurrentScale);

        if (thumbnail is null || thumbnail.Size == 0)
        {
            return ([], false);
        }

        var picture = new byte[thumbnail.Size];
        await thumbnail.AsStreamForRead().ReadExactlyAsync(picture);
        return (picture, thumbnail.Type == ThumbnailType.Image);
    }
}
