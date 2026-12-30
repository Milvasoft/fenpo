using System.Buffers.Binary;
using System.Security.Cryptography;
using Fenpo.Core.Channel;
using Fenpo.Protocol.V1;
using Google.Protobuf;

namespace Fenpo.Core.Media;

/// <summary>
/// Seals the datagrams of one media connection (protocol/README.md, "Pictures as datagrams"):
/// <c>number (8) || ciphertext || tag (16)</c>. Its key must never be given to a second one of the same side.
/// </summary>
/// <param name="key">Key from <see cref="MediaDatagrams"/>.</param>
/// <param name="self">This side.</param>
public sealed class DatagramSeal(ReadOnlySpan<byte> key, BleSender self) : IDisposable
{
    /// <summary>Key length.</summary>
    public const int KeyLength = 32;

    private const int _numberLength = 8;
    private const int _tagLength = 16;

    private static readonly byte[] _associatedData = "fenpo-media-v1"u8.ToArray();

    private readonly AesGcm _aes = new(key.Length == KeyLength ? key : throw new ArgumentException("The key must be 32 bytes", nameof(key)), _tagLength);
    private readonly BleSender _self = self;
    private readonly BleSender _other = self == BleSender.Pc ? BleSender.Phone : BleSender.Pc;
    private ulong _last;

    /// <summary>
    /// Gets the number of the last datagram sealed here.
    /// </summary>
    public ulong Last => _last;

    /// <summary>
    /// Seals a message under the next number.
    /// </summary>
    /// <param name="message">Message.</param>
    /// <returns>The datagram.</returns>
    public byte[] Seal(MediaDatagram message)
    {
        var plain = message.ToByteArray();
        var output = new byte[_numberLength + plain.Length + _tagLength];
        BinaryPrimitives.WriteUInt64BigEndian(output, ++_last);
        Span<byte> nonce = stackalloc byte[BleSeal.NonceLength];
        Nonce(nonce, _self, output);
        _aes.Encrypt(nonce, plain, output.AsSpan(_numberLength, plain.Length), output.AsSpan(_numberLength + plain.Length), _associatedData);
        return output;
    }

    /// <summary>
    /// Opens a datagram of the other side.
    /// </summary>
    /// <param name="datagram">What came.</param>
    /// <param name="number">Its number.</param>
    /// <returns>The message, or null when it is not one of the other side's.</returns>
    public MediaDatagram? Open(ReadOnlySpan<byte> datagram, out ulong number)
    {
        number = 0;

        if (datagram.Length < _numberLength + _tagLength)
        {
            return null;
        }

        var plain = new byte[datagram.Length - _numberLength - _tagLength];
        Span<byte> nonce = stackalloc byte[BleSeal.NonceLength];
        Nonce(nonce, _other, datagram);

        try
        {
            _aes.Decrypt(nonce, datagram.Slice(_numberLength, plain.Length), datagram[^_tagLength..], plain, _associatedData);
            var message = MediaDatagram.Parser.ParseFrom(plain);
            number = BinaryPrimitives.ReadUInt64BigEndian(datagram);
            return message;
        }
        catch (Exception exception) when (exception is CryptographicException or InvalidProtocolBufferException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _aes.Dispose();

    private static void Nonce(Span<byte> nonce, BleSender sender, ReadOnlySpan<byte> datagram)
    {
        nonce.Clear();
        nonce[0] = (byte)sender;
        datagram[.._numberLength].CopyTo(nonce[4..]);
    }
}
