namespace Fenpo.App.Helpers;

/// <summary>
/// Notices the end of a connection the PC only writes on.
/// </summary>
internal static class StreamEnd
{
    /// <summary>
    /// Reads until the other side closes, then cancels.
    /// </summary>
    /// <param name="stream">Connection.</param>
    /// <param name="stop">What to cancel.</param>
    /// <returns>A task that ends with the connection or when it was cancelled before.</returns>
    public static async Task WaitAsync(Stream stream, CancellationTokenSource stop)
    {
        var buffer = new byte[256];

        try
        {
            while (await stream.ReadAsync(buffer, stop.Token) > 0)
            {
            }

            await stop.CancelAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
            await stop.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
