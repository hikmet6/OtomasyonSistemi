using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Which party a form or a movement may name, from what the party directory says of it (null when it knows none).</summary>
internal static class PartyRules
{
    public const string NotCustomerMessage = "Müşteri olarak işaretli bir cari seçin.";

    public const string SupplierMessage = "Tedarikçi, tedarikçi olarak işaretli, aktif bir cari olmalı.";

    /// <summary>Why this party cannot be the customer of a sale or an order; null when it can.</summary>
    public static OperationProblem? CheckCustomer(PartyReference? party, bool acceptsCandidate = false) =>
        party is null ? OperationProblem.Invalid("partyId", "Cari bulunamadı.")
        : !party.IsCustomer && !(acceptsCandidate && party.IsCandidate) ? OperationProblem.Invalid("partyId", NotCustomerMessage)
        : !party.IsActive ? OperationProblem.Invalid("partyId", "Pasif bir cari seçilemez.")
        : null;

    public static bool IsActiveSupplier(PartyReference? party) => party is { IsSupplier: true, IsActive: true };
}
