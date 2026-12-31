using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>What every form of the module asks for in the same way: its key, and the id made from it.</summary>
internal static class FormRules
{
    public const string KeyRequiredMessage = "İşlem anahtarı gerekli.";

    /// <summary>
    /// The key a form sends so that sending it again changes nothing: required, at most <see cref="MovementRules.KeyLength"/>
    /// characters. The stock engine checks on its own (<see cref="MovementRules"/>): it takes a movement without a key.
    /// </summary>
    public static OperationProblem? CheckKey(string? key) =>
        string.IsNullOrWhiteSpace(key) ? OperationProblem.Invalid("idempotencyKey", KeyRequiredMessage)
        : key.Length > MovementRules.KeyLength ? OperationProblem.Invalid("idempotencyKey", $"İşlem anahtarı en çok {MovementRules.KeyLength} karakter olabilir.")
        : null;

    /// <summary>
    /// The id of what a form opens, made from its key, so the primary key refuses the same form a second time. These ids are
    /// stored: neither the format nor a prefix may ever change (ADR 0009), or a form sent again would open a second document.
    /// </summary>
    public static Guid IdOf(string prefix, Guid companyId, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{prefix}:{companyId:D}:{key}")).AsSpan(0, 16));
}
