namespace Otomasyon.Modules.Reporting.Contracts;

/// <summary>"Sıralama" of Alım Önerisi: what to buy most, what sells fastest, or by name.</summary>
public enum PurchaseSort
{
    Suggestion = 0,
    Speed = 1,
    Code = 2,
}

/// <summary>
/// How many days of sales the averages of Alım Önerisi rest on (T2-12): from the first sale to today, both counted, and no more
/// than the period; 0 when nothing was ever sold. An average is divided by 30 days at least.
/// </summary>
public sealed record PurchaseDataDays(int Last30, int Last90, int Last365);

/// <summary>
/// What the business has, over all locations: on shelves and in Gelenler, less what is allocated of it, and what is free
/// under transfers, in the areas of orders (Rafa geri alınacak) and on receipts waiting for their control. Goods a customer
/// still gets and those in Hasarlı are in none.
/// </summary>
public sealed record PurchaseStockParts(decimal Shelf, decimal Allocated, decimal OnTheWay, decimal Outgoing, decimal PutBack, decimal InControl)
{
    public decimal OnHand => Shelf - Allocated + OnTheWay + Outgoing + PutBack + InControl;
}

/// <summary>A card's share of an Alım Önerisi row, in the row's base unit; what was sold of it in the last 30, 90 and 365 days.</summary>
public sealed record PurchaseCard(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BrandName,
    bool IsActive,
    decimal Sales30,
    decimal Sales90,
    decimal Sales365,
    decimal Waiting,
    PurchaseStockParts Stock);

/// <summary>
/// Alım Önerisi (T2-12): the cards that are each other's equivalents, in one base unit; a group whose cards are kept in two
/// units is two rows with the same <see cref="BucketKey"/>. <see cref="Suggestion"/> is the exact monthly average of the last 90
/// days times <see cref="TargetMonths"/>, plus <see cref="Waiting"/>, less what is on hand, rounded up; the monthly figures are
/// rounded to three decimals for reading. <see cref="RootCategoryName"/> tells two rows of one equivalence key apart, as in
/// Eşdeğer Grup Satışı. <see cref="Cards"/> are the cards with any figure, the most sold in 90 days first; when none of
/// those is active, the active cards follow them, with nothing: one of them is the card to buy.
/// </summary>
public sealed record PurchaseSuggestionRow(
    string BucketKey,
    SaleGroupKind Kind,
    string Label,
    string? RootCategoryName,
    Guid BaseUnitId,
    string BaseUnit,
    decimal Monthly30,
    decimal Monthly90,
    decimal Monthly365,
    int TargetMonths,
    decimal Waiting,
    PurchaseStockParts Stock,
    decimal Suggestion,
    IReadOnlyList<PurchaseCard> Cards);

/// <summary>A page of Alım Önerisi; the total is exact.</summary>
public sealed record PurchaseSuggestionList(IReadOnlyList<PurchaseSuggestionRow> Items, int Total, PurchaseDataDays DataDays);
