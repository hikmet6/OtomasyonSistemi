using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Parties.Persistence;

/// <summary>A party card (Cari): a customer, a supplier or both.</summary>
internal sealed class Party : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>Given automatically, like <c>C-000001</c>; never changes.</summary>
    public string Code { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public PartyKind Kind { get; set; }

    /// <summary>A VKN (10 digits) or a TCKN (11 digits), already checked.</summary>
    public string? TaxNumber { get; set; }

    public string? TaxOffice { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Address { get; set; }

    public bool IsCustomer { get; set; }

    public bool IsSupplier { get; set; }

    /// <summary>A passive card stays in the history but is not offered for new work.</summary>
    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
