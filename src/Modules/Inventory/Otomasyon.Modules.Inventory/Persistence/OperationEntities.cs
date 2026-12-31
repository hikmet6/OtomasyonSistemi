using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A reason (Gerekçe) offered by a stock form of its <see cref="Scope"/>. The movement records its name as text, so a
/// later rename or retirement never changes the ledger. Never deleted.
/// </summary>
internal sealed class StockReason : IAuditable
{
    private string name = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>Setting the name also sets <see cref="SearchKey"/>, unique per company and scope regardless of case and Turkish letters.</summary>
    public string Name
    {
        get => name;
        set
        {
            name = value;
            SearchKey = Operations.StockReasonRules.Key(value);
        }
    }

    public string SearchKey { get; private set; } = string.Empty;

    public StockReasonScope Scope { get; set; }

    /// <summary>The form asks for a note with it ("Diğer").</summary>
    public bool RequiresNote { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Moves with every edit of the row; the edit window sends back the one it opened.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
