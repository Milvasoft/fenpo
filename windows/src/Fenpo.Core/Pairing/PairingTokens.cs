using System.Security.Cryptography;

namespace Fenpo.Core.Pairing;

/// <summary>
/// What a phone's pairing token turned out to be.
/// </summary>
public enum PairingTokenCheck
{
    /// <summary>The current token; it is used up now.</summary>
    Valid,

    /// <summary>One of this PC's last tokens that ran out, was replaced or whose screen was closed.</summary>
    Expired,

    /// <summary>One of this PC's last tokens that a phone had used already.</summary>
    Used,

    /// <summary>Unknown: another PC's, an old one, or made up.</summary>
    Foreign,
}

/// <summary>
/// The one-time token in the QR code: 16 random bytes, valid for five minutes and for one pairing. A new token is made
/// after it is used or expires, and the QR code is redrawn.
/// </summary>
public sealed class PairingTokens(TimeProvider? time = null)
{
    /// <summary>
    /// How long a token is valid.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    // Enough to tell a user why the code they just scanned did not work; only in memory, and none of them pairs again.
    private const int _remembered = 8;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Queue<(byte[] Token, PairingTokenCheck End)> _ended = new();
    private byte[] _token = [];
    private DateTimeOffset _expires;

    /// <summary>
    /// Raised after a new token was made.
    /// </summary>
    public event EventHandler? Rotated;

    /// <summary>
    /// Gets the current token, making a new one when the current one expired.
    /// </summary>
    public byte[] Current
    {
        get
        {
            lock (_lock)
            {
                if (_token.Length == 0 || _time.GetUtcNow() >= _expires)
                {
                    RotateUnlocked(PairingTokenCheck.Expired);
                }

                return [.. _token];
            }
        }
    }

    /// <summary>
    /// Gets when the current token expires.
    /// </summary>
    public DateTimeOffset Expires
    {
        get
        {
            lock (_lock)
            {
                return _expires;
            }
        }
    }

    /// <summary>
    /// Uses up the token if it is the current one and still valid, and makes a new one then. Any other token only gets
    /// an explanation.
    /// </summary>
    /// <param name="token">Token from the phone's PairingRequest.</param>
    /// <returns><see cref="PairingTokenCheck.Valid"/> for the valid current token, otherwise what is wrong with it.</returns>
    public PairingTokenCheck Consume(ReadOnlySpan<byte> token)
    {
        lock (_lock)
        {
            if (_token.Length > 0 && CryptographicOperations.FixedTimeEquals(_token, token))
            {
                if (_time.GetUtcNow() >= _expires)
                {
                    return PairingTokenCheck.Expired;
                }

                RotateUnlocked(PairingTokenCheck.Used);
                return PairingTokenCheck.Valid;
            }

            foreach (var (ended, end) in _ended)
            {
                if (CryptographicOperations.FixedTimeEquals(ended, token))
                {
                    return end;
                }
            }

            return PairingTokenCheck.Foreign;
        }
    }

    /// <summary>
    /// Ends the current token, so it no longer pairs anyone. Called when the pairing screen closes: a QR code that was
    /// photographed or shared is then useless (FNP-WIN-02).
    /// </summary>
    public void Invalidate()
    {
        lock (_lock)
        {
            Remember(PairingTokenCheck.Expired);
            _token = [];
            _expires = default;
        }
    }

    /// <summary>
    /// Makes a new token now (for example when the pairing screen opens).
    /// </summary>
    public void Rotate()
    {
        lock (_lock)
        {
            RotateUnlocked(PairingTokenCheck.Expired);
        }
    }

    private void Remember(PairingTokenCheck end)
    {
        if (_token.Length == 0)
        {
            return;
        }

        _ended.Enqueue((_token, end));

        if (_ended.Count > _remembered)
        {
            _ended.Dequeue();
        }
    }

    private void RotateUnlocked(PairingTokenCheck end)
    {
        Remember(end);
        _token = RandomNumberGenerator.GetBytes(16);
        _expires = _time.GetUtcNow() + Lifetime;
        Rotated?.Invoke(this, EventArgs.Empty);
    }
}
