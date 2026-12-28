using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>The transfer rules that need no database (T2-06).</summary>
internal static class TransferRules
{
    public const int CodeLength = 20;

    /// <summary>
    /// The transfer id of a form's key: the first 16 bytes of SHA-256("transfer:" + company + ":" + key), so the same form sent
    /// again finds the same transfer.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"transfer:{companyId:D}:{key}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"TR-{number:D6}");
}
