using System.Buffers;
using System.Security.Cryptography;
using TransferFile = Fenpo.Protocol.V1.FileInfo;

namespace Fenpo.Core.Transfers;

/// <summary>
/// The files of one offer on their way into a folder. When the connection breaks, what arrived stays and the next
/// connection goes on after it (protocol/README.md, Resuming); <see cref="Discard"/> takes it away again.
/// </summary>
public sealed class IncomingBatch : IDisposable
{
    private const int _bufferSize = 128 * 1024;

    private readonly IReadOnlyList<TransferFile> _files;
    private readonly string _folder;
    private readonly List<string> _saved = [];
    private string? _partial;
    private ulong _inFile;
    private ulong _before;
    private IncrementalHash? _hash;

    /// <summary>
    /// Initializes a new instance of the <see cref="IncomingBatch"/> class.
    /// </summary>
    /// <param name="files">Files from the offer.</param>
    /// <param name="folder">Where they go; created when missing.</param>
    public IncomingBatch(IReadOnlyList<TransferFile> files, string folder)
    {
        _files = files;
        _folder = folder;
    }

    /// <summary>
    /// Gets how many bytes of the whole transfer are here, counted in offer order.
    /// </summary>
    public ulong Kept => _before + _inFile;

    /// <summary>
    /// Gets the files that are complete, in offer order.
    /// </summary>
    public IReadOnlyList<string> Saved => _saved;

    /// <summary>
    /// Says whether a repeated offer is about the same files.
    /// </summary>
    /// <param name="files">Files of the repeated offer.</param>
    /// <returns>False when one was changed, added or taken away.</returns>
    public bool Matches(IReadOnlyList<TransferFile> files) => files.Count == _files.Count && files.Zip(_files).All(p => p.First.Name == p.Second.Name && p.First.Size == p.Second.Size && p.First.Sha256.Equals(p.Second.Sha256));

    /// <summary>
    /// Reads from a data connection that starts at <see cref="Kept"/> until every file is complete.
    /// </summary>
    /// <param name="source">Data connection.</param>
    /// <param name="progress">Called with the bytes of the whole transfer that are here.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes with the last file.</returns>
    /// <exception cref="IOException">The connection broke; the next one can go on.</exception>
    /// <exception cref="InvalidDataException">A file did not check out or could not be written; going on is of no use.</exception>
    public async Task ReceiveAsync(Stream source, Action<ulong> progress, CancellationToken cancellationToken = default)
    {
        try
        {
            Directory.CreateDirectory(_folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A drive that is not there is no broken connection.
            throw new InvalidDataException($"{_folder} cannot be used: {exception.Message}", exception);
        }

        // Not kept with the batch: finished ones stay in memory for a while.
        var buffer = ArrayPool<byte>.Shared.Rent(_bufferSize);

        try
        {
            while (_saved.Count < _files.Count)
            {
                var file = _files[_saved.Count];

                // Its own name, so another transfer of a file with the same name never writes into this one.
                _partial ??= $"{IncomingFileNames.Unique(_folder, IncomingFileNames.Safe(file.Name))}.{Guid.NewGuid().ToString("N")[..8]}.fenpo-part";
                _hash ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await ReceiveFileAsync(source, file, _partial, _hash, buffer, progress, cancellationToken);
                Complete(file, _partial, _hash);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Deletes everything that arrived.
    /// </summary>
    public void Discard()
    {
        foreach (var path in _saved)
        {
            File.Delete(path);
        }

        if (_partial is not null)
        {
            File.Delete(_partial);
        }

        _saved.Clear();
        _partial = null;
        _inFile = 0;
        _before = 0;
        _hash?.Dispose();
        _hash = null;
    }

    /// <inheritdoc/>
    public void Dispose() => _hash?.Dispose();

    private async Task ReceiveFileAsync(Stream source, TransferFile file, string partial, IncrementalHash hash, byte[] buffer, Action<ulong> progress, CancellationToken cancellationToken)
    {
        FileStream target;

        try
        {
            // What came before the interruption must still be there; the hash alone would not notice.
            target = new FileStream(partial, _inFile > 0 ? FileMode.Open : FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, _bufferSize, useAsync: true);

            if (target.Length < (long)_inFile)
            {
                await target.DisposeAsync();
                throw new InvalidDataException($"The first part of {file.Name} was changed");
            }

            target.SetLength((long)_inFile);
            target.Position = (long)_inFile;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"{file.Name} cannot be written: {exception.Message}", exception);
        }

        await using (target)
        {
            while (_inFile < file.Size)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min((ulong)buffer.Length, file.Size - _inFile)), cancellationToken);

                if (read == 0)
                {
                    throw new EndOfStreamException($"The connection closed inside {file.Name}");
                }

                try
                {
                    // Not cancelled in the middle: file, hash and count stay together.
                    await target.WriteAsync(buffer.AsMemory(0, read), CancellationToken.None);
                }
                catch (IOException exception)
                {
                    throw new InvalidDataException($"{file.Name} cannot be written: {exception.Message}", exception);
                }

                hash.AppendData(buffer, 0, read);
                _inFile += (ulong)read;
                progress(Kept);
            }
        }
    }

    private void Complete(TransferFile file, string partial, IncrementalHash hash)
    {
        if (!file.Sha256.IsEmpty && !file.Sha256.Span.SequenceEqual(hash.GetHashAndReset()))
        {
            throw new InvalidDataException($"SHA-256 of {file.Name} does not match");
        }

        // Asked again: another file may have taken the name while this one was coming.
        var path = IncomingFileNames.Unique(_folder, IncomingFileNames.Safe(file.Name));

        try
        {
            File.Move(partial, path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"{file.Name} cannot be saved: {exception.Message}", exception);
        }

        MarkOfTheWeb.Apply(path);
        _saved.Add(path);
        _before += file.Size;
        _inFile = 0;
        _partial = null;
        hash.Dispose();
        _hash = null;
    }
}
