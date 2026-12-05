using System.Security.Cryptography;
using System.Text;

namespace Kopche.Core.Devices;

/// <summary>A pairing offer shown as a QR code (docs/protocol.md §6).</summary>
public sealed record PairingOffer(string Secret, string Uri, DateTimeOffset ExpiresAt);

/// <summary>
/// One-time pairing secrets: 128 bit, valid 5 minutes, single use. Only the newest offer is valid,
/// so closing and reopening the QR window invalidates the old code.
/// </summary>
public sealed class PairingService(TimeProvider? time = null)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private PairingOffer? _current;

    public PairingOffer CreateOffer(string agentId, string agentName, IEnumerable<string> hosts, int port)
    {
        var secret = DeviceRegistry.RandomToken(16);
        var uri = new StringBuilder("kopche://pair?v=1")
            .Append("&a=").Append(Uri.EscapeDataString(agentId))
            .Append("&n=").Append(Uri.EscapeDataString(agentName))
            .Append("&h=").Append(Uri.EscapeDataString(string.Join(",", hosts)))
            .Append("&p=").Append(port)
            .Append("&s=").Append(secret)
            .ToString();
        var offer = new PairingOffer(secret, uri, _time.GetUtcNow() + Lifetime);
        lock (_gate) _current = offer;
        return offer;
    }

    public enum Result { Ok, Invalid, Expired }

    /// <summary>Checks and consumes the secret (a secret works once).</summary>
    public Result TryConsume(string secret)
    {
        lock (_gate)
        {
            var c = _current;
            if (c == null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(c.Secret), Encoding.ASCII.GetBytes(secret)))
                return Result.Invalid;
            _current = null;
            return _time.GetUtcNow() > c.ExpiresAt ? Result.Expired : Result.Ok;
        }
    }

    public void Cancel()
    {
        lock (_gate) _current = null;
    }
}
