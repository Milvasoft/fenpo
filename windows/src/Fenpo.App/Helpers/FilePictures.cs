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

    /// <summary>
    /// Gets the preview File Explorer would show for a file, or the icon of its type.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>An encoded picture, and whether it shows what is in the file; empty if Windows has none.</returns>
    public static async Task<(byte[] Picture, bool IsPreview)> OfAsync(string path)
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

    /// <summary>
    /// Gets the icon of a file that is not here yet. Windows only tells it for a file, so an empty one stands in.
    /// </summary>
    /// <param name="name">The file's name, as another device gave it.</param>
    /// <param name="folder">A folder of Fenpo's own for the empty file.</param>
    /// <returns>An encoded picture; empty if Windows has none.</returns>
    public static async Task<byte[]> OfTypeAsync(string name, string folder)
    {
        var extension = Path.GetExtension(name);

        if (extension.Length is < 2 or > _longestExtension || !extension.Skip(1).All(char.IsAsciiLetterOrDigit))
        {
            extension = string.Empty;
        }

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "file" + extension.ToLowerInvariant());

        if (!File.Exists(path))
        {
            await File.WriteAllBytesAsync(path, []);
        }

        return (await OfAsync(path)).Picture;
    }
}
