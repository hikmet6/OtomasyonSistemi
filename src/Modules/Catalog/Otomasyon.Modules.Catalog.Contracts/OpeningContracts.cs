namespace Otomasyon.Modules.Catalog.Contracts;

/// <summary>
/// A card an opening stock row names (issue 14): every (Marka, Tam kod) is one Stok Kartı. <paramref name="Category"/> and
/// <paramref name="Unit"/> open a new card; for a card that exists the unit must be one the card uses and the category is
/// only information. Texts are as written in the file (names are matched folded, a category also by its code prefix and
/// a unit by its symbol). <paramref name="BaseCode"/> is the file's Ana kod, only checked against the full code.
/// </summary>
public sealed record OpeningCardRequest(string Brand, string Category, string Designation, string Unit, string? BaseCode = null);

/// <summary>
/// What an opening row's card is, without writing anything. A card that exists comes back as <see cref="Existing"/>
/// (never changed by the opening); a new one is opened at the write with the row's category and unit, tracking Yok,
/// name = full code, active. <see cref="CardKey"/> is the same for every request naming one card (a new card has no id
/// yet). <see cref="UnitId"/> is the row's unit and <see cref="UnitFactor"/> how many base units one of it is (1 for
/// the base unit). <see cref="DerivedBaseCode"/> is the base code read from the full code (normalized; null when none
/// can be read); <see cref="UndefinedAffixes"/> the affixes of the code the dictionary does not know (they will be in
/// Tanımsız Ekler). <see cref="Problem"/> refuses the row, with the request field it is about in <see cref="Field"/>
/// (the caller names its own column for it). <see cref="BaseCodeDiffers"/>: the request's Ana kod is not the base
/// code read from the full code (a warning, issue 14 K5; the card takes the one read). <see cref="NewBaseCode"/>: the base
/// code a new card would open (its category has no such base code yet); the caller counts it only for rows it will write.
/// </summary>
public sealed record OpeningCardPlan(
    string CardKey,
    ProductInfo? Existing,
    Guid? UnitId,
    decimal? UnitFactor,
    bool BaseUnitAllowsFraction,
    bool TracksStorageCondition,
    string? DerivedBaseCode,
    IReadOnlyList<string> UndefinedAffixes,
    string? Problem = null,
    OpeningCardField? Field = null,
    bool BaseCodeDiffers = false,
    OpeningBaseCode? NewBaseCode = null)
{
    public bool IsNew => Existing is null && Problem is null;

    public static OpeningCardPlan Refused(OpeningCardField field, string problem) =>
        new(string.Empty, null, null, null, false, false, null, [], problem, field);
}

/// <summary>
/// The field of an <see cref="OpeningCardRequest"/> a refusal is about. Language-free, so the catalog does not decide the
/// caller's column headers (review 14, platform M4): the opening stock template maps each to its own column.
/// </summary>
public enum OpeningCardField
{
    Brand = 1,
    Category = 2,
    Designation = 3,
    Unit = 4,
}

/// <summary>The card of an opening row after <see cref="IOpeningCards.OpenAsync"/>: its id, or why it could not be opened.</summary>
public sealed record OpeningCardResult(Guid? ProductId, string? Problem = null, OpeningCardField? Field = null);

/// <summary>
/// The catalog's side of an opening stock import (issue 14, ADR 0012): finding and opening the cards an opening file
/// names, so Inventory never reaches into the catalog's tables (ADR 0001). The only way the catalog opens cards for
/// another module. One instance per import (scoped): new brands keep one id for the whole file, and a new card named in
/// several parts is opened once, with the category and unit of the row that named it first.
/// </summary>
/// <remarks>
/// Checks no permission: <see cref="OpenAsync"/> opens brands and cards without <c>Catalog.Products.*</c>. The caller has
/// authorized the user for what it does (today only the opening stock import, behind <c>Inventory.OpeningStock.Import</c>);
/// a new caller must gate it the same way. One instance per import scope.
/// </remarks>
public interface IOpeningCards
{
    /// <summary>
    /// One plan per request, in order; writes nothing (no card, counter number, brand, base code, event or index). An
    /// unknown brand is a new brand (S2, listed in <see cref="NewBrands"/>); an unknown category or unit is a problem,
    /// never opened.
    /// </summary>
    Task<IReadOnlyList<OpeningCardPlan>> PlanAsync(IReadOnlyList<OpeningCardRequest> requests, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens the brands of the file (on the first call) and the cards of these requests that do not exist yet, in one save,
    /// and gives each request its card. A card that exists is never touched; one another user opened meanwhile is found.
    /// When any card is refused, no card of the call is written and every request answers a problem.
    /// </summary>
    Task<IReadOnlyList<OpeningCardResult>> OpenAsync(IReadOnlyList<OpeningCardRequest> requests, CancellationToken cancellationToken = default);

    /// <summary>After the last <see cref="OpenAsync"/>: the search index is rebuilt once (ADR 0008).</summary>
    Task FinishedAsync(CancellationToken cancellationToken = default);

    /// <summary>The brands the planned requests name that do not exist yet, as first written.</summary>
    IReadOnlyList<string> NewBrands { get; }

    /// <summary>How many cards <see cref="OpenAsync"/> opened (a card another user opened meanwhile is not counted).</summary>
    int OpenedCards { get; }
}

/// <summary>A base code a new card of an opening would open: its category and the code as written (browser check B1).</summary>
public sealed record OpeningBaseCode(Guid CategoryId, string Code);
