using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Bookly.Infrastructure.Bookings;

public sealed class LinkOptions
{
    /// <summary>Signs customer links. Changing it breaks every link already sent.</summary>
    public string Secret { get; set; } = "";
}

/// <summary>
/// The secret part of a customer's "change or cancel" link: the booking id plus an HMAC of it. Nothing is
/// stored, so every email (confirmation, reminder, new time) can carry a working link, and a copy of the
/// database alone can't produce one.
/// </summary>
public sealed class ManageTokens
{
    private const int IdBytes = 16;
    private const int MacBytes = 16;
    private readonly byte[] _key;

    public ManageTokens(IOptions<LinkOptions> options)
    {
        var secret = options.Value.Secret;
        if (secret.Length < 32)
            throw new InvalidOperationException("Links:Secret must be at least 32 characters.");
        _key = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
    }

    public string For(Guid bookingId)
    {
        Span<byte> buffer = stackalloc byte[IdBytes + MacBytes];
        bookingId.TryWriteBytes(buffer[..IdBytes]);
        Mac(buffer[..IdBytes], buffer[IdBytes..]);
        return Base64Url.EncodeToString(buffer);
    }

    public bool TryRead(string? token, out Guid bookingId)
    {
        bookingId = Guid.Empty;
        if (token is null || token.Length != 43) return false;

        Span<byte> buffer = stackalloc byte[IdBytes + MacBytes];
        if (!Base64Url.TryDecodeFromChars(token, buffer, out var written) || written != buffer.Length) return false;

        Span<byte> expected = stackalloc byte[MacBytes];
        Mac(buffer[..IdBytes], expected);
        if (!CryptographicOperations.FixedTimeEquals(expected, buffer[IdBytes..])) return false;

        bookingId = new Guid(buffer[..IdBytes]);
        return true;
    }

    private void Mac(ReadOnlySpan<byte> id, Span<byte> destination)
    {
        Span<byte> full = stackalloc byte[32];
        HMACSHA256.HashData(_key, id, full);
        full[..MacBytes].CopyTo(destination);
    }
}
