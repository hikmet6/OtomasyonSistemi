using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace Otomasyon.Modules.Identity.Desktop;

/// <summary>The token of a desktop session: 256 random bits, so its hash needs no salt and nobody finds one by trying.</summary>
internal static class DesktopSessionToken
{
    private const int Bytes = 32;

    private const string Scheme = "Bearer";

    private static readonly int HeaderLength = Scheme.Length + 1 + Base64Url.GetEncodedLength(Bytes);

    public static (string Token, byte[] Hash) New()
    {
        var secret = RandomNumberGenerator.GetBytes(Bytes);
        return (Base64Url.EncodeToString(secret), SHA256.HashData(secret));
    }

    /// <summary>Whether the request carries a bearer token in its header, of whatever form and however many.</summary>
    public static bool IsIn(HttpRequest request)
    {
        foreach (var value in request.Headers.Authorization)
        {
            if (value is not null && value.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
                && (value.Length == Scheme.Length || char.IsWhiteSpace(value[Scheme.Length])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The hash of the token in the request's header; null unless there is exactly one and it has the form of a token, so the database
    /// is not asked about anything else. Never from the address, which ends up in logs.
    /// </summary>
    public static byte[]? HashOf(HttpRequest request)
    {
        if (request.Headers.Authorization is not [{ } value] || value.Length != HeaderLength || !IsIn(request))
        {
            return null;
        }

        Span<byte> secret = stackalloc byte[Bytes];
        return Base64Url.DecodeFromChars(value.AsSpan(Scheme.Length + 1), secret, out _, out var written) == OperationStatus.Done && written == Bytes
            ? SHA256.HashData(secret)
            : null;
    }
}
