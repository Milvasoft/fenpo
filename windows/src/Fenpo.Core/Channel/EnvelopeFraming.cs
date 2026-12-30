using System.Buffers.Binary;
using Fenpo.Protocol.V1;
using Google.Protobuf;

namespace Fenpo.Core.Channel;

/// <summary>
/// Envelopes on the TLS control connection: <c>[uint32 big-endian length][Envelope bytes]</c>.
/// </summary>
public static class EnvelopeFraming
{
    /// <summary>
    /// Largest Envelope accepted (control messages are small; file bodies use their own connections).
    /// </summary>
    public const int MaxLength = 1024 * 1024;

    /// <summary>
    /// Largest frame accepted on a media connection: a key frame of a 4K picture.
    /// </summary>
    public const int MaxMediaLength = 4 * 1024 * 1024;

    /// <summary>
    /// Writes one Envelope.
    /// </summary>
    /// <param name="stream">Stream.</param>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when written and flushed.</returns>
    public static Task WriteAsync(Stream stream, Envelope envelope, CancellationToken cancellationToken = default) => WriteFrameAsync(stream, envelope, cancellationToken);

    /// <summary>
    /// Writes one frame of any kind, e.g. a stream packet on a media connection.
    /// </summary>
    /// <param name="stream">Stream.</param>
    /// <param name="message">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public static Task WriteFrameAsync(Stream stream, IMessage message, CancellationToken cancellationToken = default) => WriteFrameAsync(stream, message.ToByteArray(), cancellationToken);

    /// <summary>
    /// Writes one frame whose bytes are ready.
    /// </summary>
    /// <param name="stream">Stream.</param>
    /// <param name="body">Message as bytes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public static async Task WriteFrameAsync(Stream stream, byte[] body, CancellationToken cancellationToken = default)
    {
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// Reads one Envelope.
    /// </summary>
    /// <param name="stream">Stream.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The message, or null when the peer closed the connection between messages.</returns>
    /// <exception cref="InvalidDataException">The frame is too long or not an Envelope.</exception>
    public static async Task<Envelope?> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (await ReadFrameAsync(stream, cancellationToken) is not { } body)
        {
            return null;
        }

        try
        {
            return Envelope.Parser.ParseFrom(body);
        }
        catch (InvalidProtocolBufferException exception)
        {
            throw new InvalidDataException("Frame is not an Envelope", exception);
        }
    }

    /// <summary>
    /// Reads one frame's bytes without parsing them (a data connection starts with a bare TransferStreamHeader).
    /// </summary>
    /// <param name="stream">Stream.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The frame body, or null when the peer closed the connection between frames.</returns>
    /// <exception cref="InvalidDataException">The frame is too long.</exception>
    public static Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken = default) => ReadFrameAsync(stream, MaxLength, cancellationToken);

    /// <summary>
    /// Reads one frame's bytes without parsing them, up to a length of the caller's.
    /// </summary>
    /// <param name="stream">Stream.</param>
    /// <param name="maxLength">Longest frame accepted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The frame body, or null when the peer closed the connection between frames.</returns>
    /// <exception cref="InvalidDataException">The frame is too long.</exception>
    public static async Task<byte[]?> ReadFrameAsync(Stream stream, int maxLength, CancellationToken cancellationToken = default)
    {
        var prefix = new byte[4];
        var read = 0;

        while (read < 4)
        {
            var count = await stream.ReadAsync(prefix.AsMemory(read), cancellationToken);

            if (count == 0)
            {
                return read == 0 ? null : throw new EndOfStreamException("Connection closed inside a frame header");
            }

            read += count;
        }

        var length = BinaryPrimitives.ReadUInt32BigEndian(prefix);

        if (length > maxLength)
        {
            throw new InvalidDataException($"Frame of {length} bytes is over the {maxLength} byte limit");
        }

        var body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellationToken);
        return body;
    }
}
