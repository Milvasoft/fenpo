using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;
using Windows.Storage.Streams;

namespace Fenpo.App.Helpers;

/// <summary>
/// Draws QR codes: dark on white in both themes, so every camera reads them.
/// </summary>
internal static class QrCode
{
    /// <summary>
    /// Draws a code. Level Q leaves room for the logo in the middle.
    /// </summary>
    /// <param name="text">What the code says.</param>
    /// <returns>The picture.</returns>
    public static async Task<ImageSource> DrawAsync(string text)
    {
        using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.Q);
        var png = new PngByteQRCode(data).GetGraphic(12, [0x1B, 0x1F, 0x3B, 0xFF], [0xFF, 0xFF, 0xFF, 0xFF], drawQuietZones: false);
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.AsBuffer());
        stream.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        return image;
    }
}
