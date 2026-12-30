using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace Fenpo.Core.Peers;

/// <summary>
/// The six digits both PCs show while they are paired (protocol/README.md, Two PCs). They are the same only when nobody
/// stands between the two: each side's certificate goes into them.
/// </summary>
public static class PcPairingCode
{
    /// <summary>
    /// Length of each side's random number.
    /// </summary>
    public const int NonceLength = 32;

    /// <summary>
    /// What the asking PC says about its random number before it knows the other one's.
    /// </summary>
    /// <param name="nonce">Its random number.</param>
    /// <returns>A hash of it.</returns>
    public static byte[] Commit(ReadOnlySpan<byte> nonce) => SHA256.HashData(nonce);

    /// <summary>
    /// Checks a random number against what was said about it before.
    /// </summary>
    /// <param name="nonce">Random number.</param>
    /// <param name="commitment">The hash that came first.</param>
    /// <returns>True when it is that number.</returns>
    public static bool Matches(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> commitment) => nonce.Length == NonceLength && CryptographicOperations.FixedTimeEquals(Commit(nonce), commitment);

    /// <summary>
    /// Computes the digits.
    /// </summary>
    /// <param name="askingCertificate">SHA-256 of the asking PC's certificate.</param>
    /// <param name="otherCertificate">SHA-256 of the other PC's.</param>
    /// <param name="askingNonce">The asking PC's random number.</param>
    /// <param name="otherNonce">The other PC's.</param>
    /// <returns>Six digits.</returns>
    public static string Of(ReadOnlySpan<byte> askingCertificate, ReadOnlySpan<byte> otherCertificate, ReadOnlySpan<byte> askingNonce, ReadOnlySpan<byte> otherNonce)
    {
        var hash = SHA256.HashData([.. "fenpo-pc-pair-v1"u8, .. askingCertificate, .. otherCertificate, .. askingNonce, .. otherNonce]);
        return (BinaryPrimitives.ReadUInt64BigEndian(hash) % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }
}
