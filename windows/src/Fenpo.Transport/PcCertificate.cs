using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Fenpo.Core.Storage;

namespace Fenpo.Transport;

/// <summary>
/// The PC's TLS identity: an ECDSA P-256 self-signed certificate made on first run, kept as a PFX protected with DPAPI
/// for the current user. Phones pin its SHA-256 from the QR code (ARCHITECTURE "Eşleşme ve güvenlik").
/// </summary>
public sealed class PcCertificate : IDisposable
{
    private static readonly byte[] _entropy = "fenpo-pc-certificate"u8.ToArray();

    private readonly string _path;
    private readonly byte[] _pfx;

    private PcCertificate(string path, byte[] pfx, StoredFileState state)
    {
        _path = path;
        _pfx = pfx;
        State = state;
        Certificate = Load(pfx);
        Fingerprint = SHA256.HashData(Certificate.RawData);
    }

    /// <summary>
    /// Gets the certificate with its private key.
    /// </summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>
    /// Gets the SHA-256 of the certificate (DER), as in the QR code's <c>fp</c>.
    /// </summary>
    public byte[] Fingerprint { get; }

    /// <summary>
    /// Gets how reading the file went. <see cref="StoredFileState.Damaged"/> and <see cref="StoredFileState.Unreadable"/>
    /// mean that this is a new identity which is not saved yet: phones paired before refuse it, and it is kept once the user pairs a phone with it
    /// (<see cref="Keep"/>).
    /// </summary>
    public StoredFileState State { get; private set; }

    /// <summary>
    /// Loads the certificate, or makes a new one. A new one is saved at once only when there was none; a damaged file
    /// (or one of another user or machine) stays until a phone pairs with the new identity.
    /// </summary>
    /// <param name="path">PFX file (DPAPI protected).</param>
    /// <param name="commonName">Subject name for a new certificate (the PC name).</param>
    /// <returns>The identity.</returns>
    public static PcCertificate LoadOrCreate(string path, string commonName)
    {
        var (stored, state) = SafeFile.Read(path, bytes =>
        {
            var pfx = ProtectedData.Unprotect(bytes, _entropy, DataProtectionScope.CurrentUser);
            using var readable = Load(pfx);
            return pfx;
        });

        if (stored is not null)
        {
            return new PcCertificate(path, stored, state);
        }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={commonName}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2")], critical: false));
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
        var identity = new PcCertificate(path, created.Export(X509ContentType.Pfx), state);

        if (state == StoredFileState.Missing)
        {
            identity.Save();
        }

        return identity;
    }

    /// <summary>
    /// Saves a new identity made because the stored one was damaged. Called when a phone pairs with it: from then on this
    /// is the identity a phone knows.
    /// </summary>
    public void Keep()
    {
        if (State is StoredFileState.Damaged or StoredFileState.Unreadable)
        {
            Save();
            State = StoredFileState.Good;
        }
    }

    private void Save() => SafeFile.Write(_path, ProtectedData.Protect(_pfx, _entropy, DataProtectionScope.CurrentUser));

    /// <inheritdoc/>
    public void Dispose() => Certificate.Dispose();

    // Schannel needs a key it can reach from LSASS, so not EphemeralKeySet (S5).
    private static X509Certificate2 Load(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
}
