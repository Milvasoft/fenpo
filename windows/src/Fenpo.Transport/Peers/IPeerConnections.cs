using System.Net;
using System.Net.Security;
using Fenpo.Protocol.V1;

namespace Fenpo.Transport.Peers;

/// <summary>
/// Takes the connections of the user's other PCs from the <see cref="ControlServer"/>.
/// </summary>
public interface IPeerConnections
{
    /// <summary>
    /// Gets a value indicating whether a certificate is one of a paired PC.
    /// </summary>
    /// <param name="fingerprint">SHA-256 of the certificate, lower-case hex.</param>
    /// <returns>True for a paired PC.</returns>
    bool Knows(string fingerprint);

    /// <summary>
    /// Serves a connection until it ends.
    /// </summary>
    /// <param name="stream">Connection past its TLS handshake.</param>
    /// <param name="first">Its first message.</param>
    /// <param name="fingerprint">SHA-256 of the other side's certificate, lower-case hex.</param>
    /// <param name="address">Address of the other side, when known.</param>
    /// <param name="cancellationToken">Cancelled when the server stops.</param>
    /// <returns>A task that ends with the connection.</returns>
    Task HandleAsync(SslStream stream, Envelope first, string fingerprint, IPAddress? address, CancellationToken cancellationToken);
}
