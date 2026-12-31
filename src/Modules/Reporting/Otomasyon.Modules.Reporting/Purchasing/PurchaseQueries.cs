using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Modules.Reporting.Sales;
using Otomasyon.Modules.Reporting.Stock;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Reporting.Purchasing;

/// <summary>
/// The filters of Alım Önerisi: they choose rows and change no number of theirs. Without <see cref="All"/> only what should be
/// bought is listed. There is no location: goods are bought for the whole business.
/// </summary>
internal sealed record PurchaseFilter(string? Text, Guid? CategoryId, bool All, PurchaseSort Sort)
{
    public static PurchaseFilter Read(ReportQuery query)
    {
        var text = query.Text("text");
        return text is { Length: < ReportLimits.MinTextLength }
            ? throw ReportRefusedException.Invalid("text", StockFilter.ShortTextMessage)
            : new PurchaseFilter(text, query.Id("categoryId"), query.Flag("all") ?? false, query.Enum<PurchaseSort>("sort") ?? PurchaseSort.Suggestion);
    }
}

/// <summary>
/// Alım Önerisi (T2-12): how fast the cards of a bucket of equivalents sell, what the business has of them, and what to buy
/// (<see cref="PurchaseRules"/>). The figures are those of every location, whatever the reader may see: the endpoint has a
/// permission of its own (R8). Sales, cards and stock are read in one snapshot, the stock by the Inventory module in this
/// module's transaction; buckets are the catalog's rule, so adding up, choosing, ordering and paging happen here. No money.
/// </summary>
internal sealed class PurchaseQueries(
    ReportingDbContext db,
    SnapshotReads<ReportingDbContext> snapshot,
    ReportAccess access,
    ReportDay day,
    SaleQueries sales,
    IPurchaseStock stock,
    IProductCatalog catalog)
{
    private const int NameChunk = 1000;

    /// <summary>With more than one card in so many listed, one read of all names is quicker than many of a chunk each (measured with 50,000 cards).</summary>
    private const int NameShare = 4;

    /// <summary>What puts a card in a row, for every card there is.</summary>
    private sealed record Card(
        Guid ProductId, bool IsActive, Guid CategoryId, Guid BaseUnitId, ParseStatus ParseStatus, string? EquivalenceKey, Guid? RootCategoryId, Guid? GroupId)
    {
        public EquivalenceBucket Bucket { get; } = EquivalenceBucket.Of(ProductId, GroupId, ParseStatus, EquivalenceKey, RootCategoryId);
    }

    /// <summary>What a card is shown and found by.</summary>
    private sealed record CardNames(
        Guid ProductId, string InternalCode, string Designation, string NormalizedDesignation, string? BrandName, Guid CategoryId, string? BaseUnitName,
        bool AllowsFraction, string? RootCategoryName);

    /// <summary>What was sold of a card in the three periods, and what the business has of it.</summary>
    private sealed class Figures
    {
        public decimal Sales30 { get; set; }

        public decimal Sales90 { get; set; }

        public decimal Sales365 { get; set; }

        public decimal Waiting { get; set; }

        public PurchaseStockParts Stock { get; set; } = NoStock;

        public bool Any => Sales365 != 0 || Waiting != 0 || Stock != NoStock;
    }

    /// <summary>All that one snapshot is read for.</summary>
    private sealed record Facts(
        DateOnly? FirstSale,
        IReadOnlyDictionary<Guid, Figures> Figures,
        IReadOnlyList<Card> Cards,
        IReadOnlyDictionary<Guid, CardNames> Names,
        IReadOnlyDictionary<Guid, (Guid? ParentId, int? Own)> Categories,
        IReadOnlySet<Guid>? Wanted);

    private static readonly PurchaseStockParts NoStock = new(0, 0, 0, 0, 0, 0);

    /// <summary>A page of the list.</summary>
    public async Task<PurchaseSuggestionList> ListAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = PurchaseFilter.Read(query);
        var (skip, take) = query.Page();
        var (rows, dataDays) = await RowsAsync(filter, cancellationToken);
        return new PurchaseSuggestionList([.. rows.Skip(skip).Take(take)], rows.Count, dataDays);
    }

    /// <summary>Every row in the order asked for; the label, the unit and the ids settle what is equal, so pages never overlap.</summary>
    public async Task<(IReadOnlyList<PurchaseSuggestionRow> Rows, PurchaseDataDays DataDays)> RowsAsync(PurchaseFilter filter, CancellationToken cancellationToken)
    {
        var branchIds = (await access.BranchesAsync(cancellationToken)).Select(b => b.Id).ToList();
        var facts = await snapshot.ReadAsync(() => ReadAsync(filter, branchIds, cancellationToken), cancellationToken);
        var groupNames = await catalog.GetEquivalenceGroupNamesAsync([.. facts.Cards.Select(c => c.GroupId).OfType<Guid>().Distinct()], cancellationToken);
        var dataDays = new PurchaseDataDays(Days(30), Days(90), Days(365));

        var means = Meaning(filter.Text);
        var listed = facts.Cards
            .GroupBy(c => c.Bucket)
            .Select(bucket => bucket.GroupBy(c => c.BaseUnitId).Select(unit => Row(bucket.Key, [.. unit], facts, dataDays, groupNames)).OfType<PurchaseSuggestionRow>().ToList())
            // A bucket is chosen by any card that is listed under it, and then whole: all its rows with all their cards.
            .Where(rows => rows.Any(r => r.Cards.Select(c => facts.Names[c.ProductId]).Any(c => (facts.Wanted is null || facts.Wanted.Contains(c.CategoryId)) && means(r.Label, c))))
            .SelectMany(rows => rows)
            .Where(r => filter.All || r.Suggestion > 0);
        var ordered = filter.Sort switch
        {
            PurchaseSort.Speed => listed.OrderByDescending(r => r.Monthly90).ThenBy(r => r.Label, SaleQueries.Names),
            PurchaseSort.Code => listed.OrderBy(r => r.Label, SaleQueries.Names),
            _ => listed.OrderByDescending(r => r.Suggestion).ThenBy(r => r.Label, SaleQueries.Names),
        };
        return (
            [.. ordered.ThenBy(r => r.BaseUnit, SaleQueries.Names).ThenBy(r => r.BucketKey, StringComparer.Ordinal).ThenBy(r => r.BaseUnitId)],
            dataDays);

        int Days(int period) => PurchaseRules.DataDays(period, facts.FirstSale, day.Today);
    }

    /// <summary>
    /// The reads, in the snapshot. The cards kept are those of buckets with any figure: a card without one may still be the
    /// active one, or the one that says how many months to keep. The names are kept only of the cards that are listed.
    /// </summary>
    private async Task<Facts> ReadAsync(PurchaseFilter filter, IReadOnlyCollection<Guid> branchIds, CancellationToken cancellationToken)
    {
        var figures = new Dictionary<Guid, Figures>();
        Figures Of(Guid productId) => figures.TryGetValue(productId, out var known) ? known : figures[productId] = new Figures();

        var firstSale = await sales.FirstSaleAtAsync(branchIds, cancellationToken);
        foreach (var sold in await SoldAsync(30))
        {
            Of(sold.ProductId).Sales30 = sold.Quantity;
        }

        foreach (var sold in await SoldAsync(90))
        {
            Of(sold.ProductId).Sales90 = sold.Quantity;
        }

        foreach (var sold in await SoldAsync(365))
        {
            Of(sold.ProductId).Sales365 = sold.Quantity;
        }

        foreach (var held in await stock.ReadAsync(db.Database.CurrentTransaction!.GetDbTransaction(), cancellationToken))
        {
            var product = Of(held.ProductId);
            product.Waiting = held.Waiting;
            product.Stock = new PurchaseStockParts(held.Shelf, held.Allocated, held.OnTheWay, held.Outgoing, held.PutBack, 0);
        }

        foreach (var pending in await db.PendingReceipts.GroupBy(p => p.ProductId).Select(g => new { ProductId = g.Key, Quantity = g.Sum(p => p.Quantity) }).ToListAsync(cancellationToken))
        {
            var product = Of(pending.ProductId);
            product.Stock = product.Stock with { InControl = pending.Quantity };
        }

        var cards = await db.Cards
            .Select(c => new Card(c.ProductId, c.IsActive, c.CategoryId, c.BaseUnitId, c.ParseStatus, c.EquivalenceKey, c.EquivalenceRootCategoryId, c.EquivalenceGroupId))
            .ToListAsync(cancellationToken);
        var listed = cards.Where(c => figures.TryGetValue(c.ProductId, out var own) && own.Any).ToList();
        var buckets = listed.Select(c => c.Bucket).ToHashSet();

        // Where only passive cards have a figure, the active ones are the cards to buy: they are listed too, with nothing.
        var replaced = listed.GroupBy(c => (c.Bucket, c.BaseUnitId)).Where(row => !row.Any(c => c.IsActive)).Select(row => row.Key).ToHashSet();
        foreach (var card in cards.Where(c => c.IsActive && replaced.Contains((c.Bucket, c.BaseUnitId))))
        {
            listed.Add(card);
            Of(card.ProductId);
        }

        var names = new Dictionary<Guid, CardNames>(listed.Count);
        IEnumerable<IQueryable<CardRecord>> reads = listed.Count > cards.Count / NameShare
            ? [db.Cards]
            : listed.Select(c => c.ProductId).Chunk(NameChunk).Select(ids => db.Cards.Where(c => ids.Contains(c.ProductId)));
        var known = listed.Select(c => c.ProductId).ToHashSet();
        foreach (var read in reads)
        {
            foreach (var card in await read
                .Select(c => new CardNames(
                    c.ProductId, c.InternalCode, c.Designation, c.NormalizedDesignation, c.BrandName, c.CategoryId, c.BaseUnitName, c.AllowsFraction,
                    c.EquivalenceRootCategoryName))
                .ToListAsync(cancellationToken))
            {
                if (known.Contains(card.ProductId))
                {
                    names[card.ProductId] = card;
                }
            }
        }

        var categories = await db.Categories.ToDictionaryAsync(c => c.Id, c => (c.ParentId, c.TargetMonths), cancellationToken);
        var wanted = filter.CategoryId is { } root
            ? await db.CategoryTree.Where(t => t.RootId == root).Select(t => t.DescendantId).ToHashSetAsync(cancellationToken)
            : null;
        return new Facts(
            firstSale is { } first ? IstanbulTime.DayOf(first) : null, figures, [.. cards.Where(c => buckets.Contains(c.Bucket))], names, categories, wanted);

        // The last so many Istanbul days, today included.
        Task<IReadOnlyList<ProductDemand>> SoldAsync(int period) => sales.DemandAsync(
            IstanbulTime.StartOf(day.Today.AddDays(1 - period)), IstanbulTime.StartOf(day.Today.AddDays(1)), branchIds, cancellationToken);
    }

    /// <summary>
    /// The row of a bucket's cards in one unit; null when none of them is active, for nobody would buy them, and when there is
    /// nothing to say of them. The cards with nothing count for the target months only; when no card with a figure is
    /// active, the active ones are listed too, last: one of them is the card to buy.
    /// </summary>
    private static PurchaseSuggestionRow? Row(
        EquivalenceBucket bucket, IReadOnlyList<Card> cards, Facts facts, PurchaseDataDays dataDays, IReadOnlyDictionary<Guid, string> groupNames)
    {
        if (!cards.Any(c => c.IsActive))
        {
            return null;
        }

        var listed = cards.Where(c => facts.Names.ContainsKey(c.ProductId))
            .OrderByDescending(c => facts.Figures[c.ProductId].Any).ThenByDescending(c => facts.Figures[c.ProductId].Sales90)
            .ThenBy(c => facts.Names[c.ProductId].InternalCode, StringComparer.Ordinal).ThenBy(c => c.ProductId)
            .Select(c =>
            {
                var (names, figures) = (facts.Names[c.ProductId], facts.Figures[c.ProductId]);
                return new PurchaseCard(
                    c.ProductId, names.InternalCode, names.Designation, names.BrandName, c.IsActive, figures.Sales30, figures.Sales90, figures.Sales365, figures.Waiting,
                    figures.Stock);
            })
            .ToList();
        var stock = new PurchaseStockParts(
            listed.Sum(c => c.Stock.Shelf), listed.Sum(c => c.Stock.Allocated), listed.Sum(c => c.Stock.OnTheWay), listed.Sum(c => c.Stock.Outgoing),
            listed.Sum(c => c.Stock.PutBack), listed.Sum(c => c.Stock.InControl));
        var waiting = listed.Sum(c => c.Waiting);
        if (!listed.Any(c => c.Sales365 > 0) && stock.OnHand <= 0 && waiting <= 0)
        {
            return null;
        }

        var sold90 = listed.Sum(c => c.Sales90);
        var target = PurchaseRules.TargetMonths(cards.Select(c => (c.CategoryId, c.IsActive)), facts.Categories);
        var (any, first) = (cards[0], facts.Names[listed[0].ProductId]);
        return new PurchaseSuggestionRow(
            bucket.Id, SaleQueries.Kind(bucket.Kind), SaleQueries.Label(bucket.Kind, any.GroupId, any.EquivalenceKey, first.Designation, groupNames),
            bucket.Kind == EquivalenceBucketKind.Key ? first.RootCategoryName : null, any.BaseUnitId, first.BaseUnitName ?? string.Empty,
            PurchaseRules.Monthly(listed.Sum(c => c.Sales30), dataDays.Last30), PurchaseRules.Monthly(sold90, dataDays.Last90),
            PurchaseRules.Monthly(listed.Sum(c => c.Sales365), dataDays.Last365), target, waiting, stock,
            PurchaseRules.Suggestion(sold90, dataDays.Last90, target, waiting, stock.OnHand, first.AllowsFraction), listed);
    }

    /// <summary>
    /// Whether the text means a card of the row with this label: by the label, which may be a group's name, by its code as Eşdeğer
    /// Grup Satışı reads one, or by its brand. Names are compared without case and Turkish letters.
    /// </summary>
    private static Func<string, CardNames, bool> Meaning(string? text)
    {
        if (text is null)
        {
            return (_, _) => true;
        }

        var (code, normalized, name) = (CodeNormalizer.UpperTrimmed(text), CodeNormalizer.Normalize(text), SearchText.Fold(text));
        return (label, card) => Named(label) || Named(card.BrandName)
            || card.InternalCode.Contains(code, StringComparison.OrdinalIgnoreCase)
            || (normalized.Length > 0 && card.NormalizedDesignation.Contains(normalized, StringComparison.OrdinalIgnoreCase));

        bool Named(string? of) => name.Length > 0 && SearchText.Fold(of).Contains(name, StringComparison.Ordinal);
    }
}
