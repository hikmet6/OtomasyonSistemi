using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Persistence;

/// <summary>The discounts of a customer or candidate (Müşteri İskontosu). One row per party, made by the first save; its version guards the exceptions too.</summary>
internal sealed class CustomerDiscount : IAuditable
{
    /// <summary>The party card, by id only: it belongs to the Parties module.</summary>
    public Guid PartyId { get; set; }

    public decimal? GeneralPercent { get; set; }

    public List<CustomerDiscountRule> Exceptions { get; } = [];

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>An exception: of one brand or of one category, by id only: both belong to the Catalog module.</summary>
internal sealed class CustomerDiscountRule
{
    public Guid Id { get; set; }

    public Guid PartyId { get; set; }

    public Guid? BrandId { get; set; }

    public Guid? CategoryId { get; set; }

    public decimal Percent { get; set; }
}
