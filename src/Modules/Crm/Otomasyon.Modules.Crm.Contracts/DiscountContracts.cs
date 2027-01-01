using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>Where the discount of a quote's line comes from. The numbers are stored.</summary>
public enum DiscountSource
{
    /// <summary>Nobody gave one: there is no rule for the card, or no list price.</summary>
    None = 0,

    /// <summary>The user typed the percent or the net price; filling in leaves it alone.</summary>
    Manual = 1,

    /// <summary>The customer's general percent.</summary>
    General = 2,

    /// <summary>The customer's exception for the card's brand.</summary>
    Brand = 3,

    /// <summary>The customer's exception for the card's category or the nearest one above it.</summary>
    Category = 4,
}

/// <summary>An exception of a customer: of exactly one brand or one category, which goes with everything below it.</summary>
/// <param name="Name">What the brand or the category is called today; null when the catalog has it no more.</param>
/// <param name="Percent">0 is an answer too: no discount here.</param>
public sealed record CustomerDiscountException(Guid? BrandId, Guid? CategoryId, string? Name, decimal Percent);

/// <summary>
/// The discounts of a customer or candidate (Müşteri İskontosu). The most specific one counts: the exception of the brand, then that
/// of the category or the nearest one above it, then the general percent.
/// </summary>
/// <param name="GeneralPercent">Null when there is none.</param>
/// <param name="ChangedAt">Null while nobody has written any.</param>
/// <param name="RowVersion">There before the first save too: of two people who open an empty form the second is refused.</param>
public sealed record CustomerDiscountsInfo(
    decimal? GeneralPercent, IReadOnlyList<CustomerDiscountException> Exceptions, DateTimeOffset? ChangedAt, string? ChangedByName, byte[]? RowVersion)
{
    private readonly ListValue<CustomerDiscountException> exceptions = new(Exceptions);
    private readonly VersionBytes version = new(RowVersion);

    public IReadOnlyList<CustomerDiscountException> Exceptions { get => exceptions.Items; init => exceptions = new(value); }

    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

public sealed record SaveCustomerDiscountException(Guid? BrandId, Guid? CategoryId, decimal Percent);

/// <summary>Replaces the discounts of a customer as a whole; refused with 409 when they changed since <see cref="RowVersion"/> was read.</summary>
public sealed record SaveCustomerDiscountsRequest(
    decimal? GeneralPercent = null, IReadOnlyList<SaveCustomerDiscountException>? Exceptions = null, byte[]? RowVersion = null);

/// <summary>Asks for the discounts of a customer on these cards, at most <see cref="QuoteLimits.Lines"/>.</summary>
public sealed record QuoteDiscountsRequest(Guid PartyId, IReadOnlyList<Guid>? ProductIds);

/// <summary>What a card starts with on a quote of the customer.</summary>
/// <param name="SourceText">"Marka: SKF": kept on the line as it was then.</param>
public sealed record QuoteCardDiscount(Guid ProductId, decimal Percent, DiscountSource Source, string SourceText);

public static class DiscountLimits
{
    /// <summary>The most exceptions of one customer.</summary>
    public const int Exceptions = 200;

    /// <summary>The longest text that says where the discount of a line comes from.</summary>
    public const int SourceText = 150;
}
