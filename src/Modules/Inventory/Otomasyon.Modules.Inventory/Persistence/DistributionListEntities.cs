namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A distribution list (Dağıtım listesi, T2-09, K7): the orders one location sends out together. It writes no stock and holds no
/// goods; what became of its orders is read from their slips. <see cref="Id"/> is made from the form's key. Nothing outside its
/// own three tables refers to it, so a closed list may be deleted, its rows with it (issue 14).
/// </summary>
internal sealed class DistributionList
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>DL-000001</c>; unique in the company, from the <c>DistributionListCodes</c> sequence, never given twice.</summary>
    public string Code { get; set; } = string.Empty;

    public Guid BranchId { get; set; }

    /// <summary>The digest of the form that made it: its key with another body is a conflict.</summary>
    public byte[] RequestHash { get; set; } = [];

    /// <summary>
    /// The slips of its orders written after this, up to <see cref="ClosedAt"/> with it, are the list's. Written under the locks of
    /// its orders and never before a slip one of them had already (<c>DistributionListService</c>), so not by the auditing.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public Guid? ClosedBy { get; set; }
}

/// <summary>An order of a list, at its place in it.</summary>
internal sealed class DistributionListOrder
{
    public Guid ListId { get; set; }

    public Guid OrderId { get; set; }

    public int Position { get; set; }

    /// <summary>Until the list is closed; the index over it keeps an order on one open list.</summary>
    public bool IsOpen { get; set; } = true;
}

/// <summary>What of a product of the order lay ready when the list was made, in base units.</summary>
internal sealed class DistributionListLine
{
    public Guid ListId { get; set; }

    public Guid OrderId { get; set; }

    public Guid ProductId { get; set; }

    public decimal Quantity { get; set; }
}
