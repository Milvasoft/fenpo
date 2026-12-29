using TransferFile = Fenpo.Protocol.V1.FileInfo;

namespace Fenpo.Core.Transfers;

/// <summary>
/// The bytes of a file transfer on its data connection: every file in offer order, exactly its announced size, no
/// separators (protocol/fenpo/v1/transfer.proto).
/// </summary>
public static class TransferStreams
{
    private const int _bufferSize = 128 * 1024;

    /// <summary>
    /// Writes the files in order.
    /// </summary>
    /// <param name="target">Data connection.</param>
    /// <param name="paths">Files, in offer order; each must still have the size announced in the offer.</param>
    /// <param name="progress">Called with the bytes of the whole transfer that are out.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="offset">Bytes the receiver already has, counted over all files; writing starts after them.</param>
    /// <returns>A task that completes when every byte is written and flushed.</returns>
    /// <exception cref="InvalidDataException">A file changed size since the offer.</exception>
    public static async Task SendAsync(Stream target, IReadOnlyList<(string Path, ulong Size)> paths, Action<ulong> progress, CancellationToken cancellationToken = default, ulong offset = 0)
    {
        var buffer = new byte[_bufferSize];
        ulong done = 0;

        foreach (var (path, size) in paths)
        {
            await using var source = Open(path);

            if ((ulong)source.Length != size)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} changed size since the offer");
            }

            // A file the receiver has in full is skipped, but still has to be the one that was offered.
            var skip = Math.Min(size, offset - Math.Min(offset, done));
            source.Position = (long)skip;
            done += skip;
            var left = size - skip;

            while (left > 0)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min((ulong)buffer.Length, left)), cancellationToken);

                if (read == 0)
                {
                    throw new InvalidDataException($"{Path.GetFileName(path)} ended early");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                left -= (ulong)read;
                done += (ulong)read;
                progress(done);
            }
        }

        await target.FlushAsync(cancellationToken);
    }

    // An IOException means the connection broke and is worth another try; a file that cannot be read is not.
    private static FileStream Open(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, _bufferSize, useAsync: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} cannot be read: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Reads the files into a folder. Each file is written under a temporary name and renamed when complete and its
    /// SHA-256 (if given) matches; on failure nothing partial is left behind.
    /// </summary>
    /// <param name="source">Data connection.</param>
    /// <param name="files">Files from the offer.</param>
    /// <param name="folder">Incoming folder; created when missing.</param>
    /// <param name="progress">Called with the bytes read so far.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paths of the saved files, in offer order.</returns>
    /// <exception cref="EndOfStreamException">The connection closed before every byte arrived.</exception>
    /// <exception cref="InvalidDataException">A file's SHA-256 does not match.</exception>
    public static async Task<IReadOnlyList<string>> ReceiveAsync(Stream source, IReadOnlyList<TransferFile> files, string folder, Action<ulong> progress, CancellationToken cancellationToken = default)
    {
        using var batch = new IncomingBatch(files, folder);

        try
        {
            await batch.ReceiveAsync(source, progress, cancellationToken);
            return [.. batch.Saved];
        }
        catch
        {
            batch.Discard();
            throw;
        }
    }
}
