using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Parties.Persistence;

/// <summary>A party card (Cari): a customer or a candidate (Aday), a supplier, or both.</summary>
internal sealed class Party : IAuditable
{
    private string title = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>Given automatically, like <c>C-000001</c>; never changes.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// Setting the title also sets <see cref="TitleSearchKey"/>. A bulk update (ExecuteUpdate or raw SQL) bypasses this
    /// setter and must set the search key too.
    /// </summary>
    public string Title
    {
        get => title;
        set
        {
            title = value;
            TitleSearchKey = SearchText.Fold(value, PartyRules.TitleLength);
        }
    }

    /// <summary>The folded title (<see cref="SearchText.Fold(string?, int)"/>) that name searches compare.</summary>
    public string TitleSearchKey { get; private set; } = string.Empty;

    public PartyKind Kind { get; set; }

    /// <summary>A VKN (10 digits) or a TCKN (11 digits), already checked.</summary>
    public string? TaxNumber { get; set; }

    public string? TaxOffice { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Address { get; set; }

    public bool IsCustomer { get; set; }

    /// <summary>"Aday müşteri": quotes may be written for it, sales and orders not. Never together with <see cref="IsCustomer"/>.</summary>
    public bool IsCandidate { get; set; }

    public bool IsSupplier { get; set; }

    /// <summary>A passive card stays in the history but is not offered for new work.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Moves with every edit of the row; the edit window sends back the one it opened.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
