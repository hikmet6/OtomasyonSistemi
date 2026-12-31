using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Catalog.Writing;

/// <summary>
/// Writes stock cards (Stok Kartı): the one place the card rules live (validation, barcodes, alternative codes, units,
/// location levels, the internal code from the category counter, the row-version check). Reading stays in the endpoints.
/// </summary>
internal sealed class ProductWriter(
    CatalogDbContext db,
    ICompanyDirectory company,
    IBranchDirectory branches,
    IPartyDirectory parties,
    BaseCodeWriter baseCodes,
    ProductEquivalence equivalence,
    ICatalogChangeFeed feed,
    IStockUsage stockUsage,
    EquivalenceSnapshots snapshots,
    Search.ICatalogSearchIndex searchIndex,
    ILiveSignals live)
{
    /// <summary>Why a card with stock keeps its units and tracking (issue 10, hand-over note 1).</summary>
    public const string StockLockedMessage = "Bu kartın stok hareketi var; birim ve takip tipi değiştirilemez.";

    private const string StaleMessage = "Kart siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    /// <summary>The field a lost race to open the same base code is reported under; the save then takes the winner's row.</summary>
    private const string BaseCodeRace = "baseCodeRace";

    /// <summary>The base code this save opens because the full code points to one the category does not have yet (S3).</summary>
    private BaseCode? opened;

    /// <summary>Set while an import checks or writes cards (<see cref="ValidateManyAsync"/>, <see cref="WriteManyAsync"/>).</summary>
    private BulkState? bulk;

    /// <param name="canSetPrice">Whether the caller may see (and so set) the list price; otherwise the price fields are kept.</param>
    public async Task<WriteResult<Product>> CreateAsync(SaveProductRequest request, bool canSetPrice, CancellationToken cancellationToken)
    {
        var product = new Product { Id = Guid.CreateVersion7() };
        if (await ApplyAsync(request, product, canSetPrice, cancellationToken) is { } problem)
        {
            return problem;
        }

        product.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        product.RowVersion = ProductRules.NewRowVersion();
        var prefix = await db.Categories.AsNoTracking().Where(c => c.Id == product.CategoryId).Select(c => c.CodePrefix).SingleAsync(cancellationToken);
        product.InternalCode = ProductRules.InternalCodeFor(prefix, await db.NextNumberAsync(product.CategoryId, cancellationToken));
        db.Products.Add(product);
        return await SaveCardAsync(product, cancellationToken) is { } saveProblem ? saveProblem : await SavedAsync(product);
    }

    /// <param name="canSetPrice">Whether the caller may see (and so set) the list price; otherwise the price fields are kept.</param>
    public async Task<WriteResult<Product>> UpdateAsync(Guid id, SaveProductRequest request, bool canSetPrice, CancellationToken cancellationToken)
    {
        var product = await WithChildren(db.Products).SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (product is null)
        {
            return WriteError.NotFound;
        }

        if (RowVersions.IsStale(request.RowVersion, product.RowVersion))
        {
            return WriteError.Conflict(StaleMessage);
        }

        if (await StockLockAsync(product, request, cancellationToken) is { } locked)
        {
            return locked;
        }

        if (await ApplyAsync(request, product, canSetPrice, cancellationToken) is { } problem)
        {
            return problem;
        }

        // Even when only a barcode or a level changed, the card itself counts as changed (who and when).
        db.Entry(product).State = EntityState.Modified;
        product.RowVersion = ProductRules.NewRowVersion();

        try
        {
            if (await SaveCardAsync(product, cancellationToken) is { } saveProblem)
            {
                return saveProblem;
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return WriteError.Conflict(StaleMessage);
        }

        return await SavedAsync(product);
    }

    /// <summary>
    /// Checks cards the way <see cref="WriteManyAsync"/> would write them and writes nothing: no counter number, no base code
    /// or brand opened, no event (issue 13's dry run). <see cref="OpenedBaseCodes"/> then lists the base codes the write
    /// would open. <paramref name="pendingBrandIds"/> are brands the caller will open before writing.
    /// </summary>
    public async Task<IReadOnlyList<BulkCardResult>> ValidateManyAsync(
        IReadOnlyList<BulkCard> cards, bool canSetPrice, IReadOnlySet<Guid>? pendingBrandIds, CancellationToken cancellationToken)
    {
        await BeginBulkAsync(pendingBrandIds, writing: false, cancellationToken);
        var results = new List<BulkCardResult>();
        var existing = await LoadExistingAsync(cards, cancellationToken);
        await LoadLookupsAsync(cards, cancellationToken);
        foreach (var card in cards)
        {
            var product = card.ExistingId is { } id ? existing.GetValueOrDefault(id) : new Product { Id = Guid.CreateVersion7() };
            results.Add(product is null ? new BulkCardResult(WriteError.NotFound)
                : new BulkCardResult(await CheckAsync(card, product, canSetPrice, cancellationToken)));
        }

        db.ChangeTracker.Clear();
        return results;
    }

    /// <summary>
    /// Writes new and changed cards in one save (issue 13): each card goes through the same checks as one from the screen;
    /// new cards take their internal codes in one block per category (<see cref="CatalogDbContext.NextNumbersAsync"/>).
    /// A new card whose (brand, full code) another card took since the dry run comes back as existing and is not written.
    /// Any refused card refuses the whole call (the caller checked them first); the base codes the cards point to are
    /// opened with them. The caller calls <see cref="BulkFinishedAsync"/> once at the end, not per call.
    /// </summary>
    public async Task<IReadOnlyList<BulkCardResult>> WriteManyAsync(IReadOnlyList<BulkCard> cards, bool canSetPrice, CancellationToken cancellationToken)
    {
        await BeginBulkAsync(bulk?.PendingBrands, writing: true, cancellationToken);
        bulk!.Barcodes.Clear();
        var openedBefore = bulk.Opened.Count;
        var taken = await FindByKeysAsync(
            cards.Where(c => c.ExistingId is null).Select(c => (c.Request.BrandId, CodeNormalizer.Normalize(c.Request.Designation))), cancellationToken);
        var existing = await LoadExistingAsync(cards, cancellationToken);
        await LoadLookupsAsync(cards, cancellationToken);
        var results = new List<BulkCardResult>();
        var created = new List<Product>();
        foreach (var card in cards)
        {
            if (card.ExistingId is null && taken.ContainsKey((card.Request.BrandId, CodeNormalizer.Normalize(card.Request.Designation))))
            {
                results.Add(new BulkCardResult(null, Exists: true));
                continue;
            }

            var product = card.ExistingId is { } id ? existing.GetValueOrDefault(id) : new Product { Id = Guid.CreateVersion7() };
            if (product is null)
            {
                results.Add(new BulkCardResult(WriteError.NotFound));
                continue;
            }

            var problem = await CheckAsync(card, product, canSetPrice, cancellationToken);
            results.Add(new BulkCardResult(problem, Product: product));
            if (problem is not null)
            {
                continue;
            }

            if (card.ExistingId is null)
            {
                created.Add(product);
            }
            else
            {
                db.Entry(product).State = EntityState.Modified;
            }

            // An import update is last-writer-wins: no row-version check, but a new version for the screens holding the card.
            product.RowVersion = ProductRules.NewRowVersion();
        }

        if (results.Any(r => r.Error is not null))
        {
            db.ChangeTracker.Clear();
            bulk.ForgetOpenedAfter(openedBefore);
            return results;
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        foreach (var group in created.GroupBy(p => p.CategoryId))
        {
            var numbers = await db.NextNumbersAsync(group.Key, group.Count(), cancellationToken);
            var prefix = bulk.Categories[group.Key];
            foreach (var (product, number) in group.Zip(numbers))
            {
                product.CompanyId = companyId;
                product.InternalCode = ProductRules.InternalCodeFor(prefix, number);
                db.Products.Add(product);
            }
        }

        WriteError? saveProblem;
        try
        {
            saveProblem = await SaveAsync(cancellationToken);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        if (saveProblem is not null)
        {
            bulk.ForgetOpenedAfter(openedBefore);
        }

        return saveProblem is null ? results : [.. results.Select(r => r.Exists ? r : new BulkCardResult(saveProblem))];
    }

    /// <summary>
    /// Min/maks only (the min/maks template; issue 13 fix round, engine M-3): each card's location levels become the given
    /// ones and nothing else of the card is read again or changed: no base code derivation, no barcode, brand or key
    /// check. Checks and writes nothing when <paramref name="write"/> is false; any refused card refuses the call. The
    /// write is last-writer-wins with a new row version, as an import update.
    /// </summary>
    public async Task<IReadOnlyList<WriteError?>> LevelsManyAsync(
        IReadOnlyList<(Guid ProductId, IReadOnlyList<LocationLevel> Levels)> cards, bool write, CancellationToken cancellationToken)
    {
        await BeginBulkAsync(null, writing: write, cancellationToken);
        var ids = cards.Select(c => c.ProductId).Distinct().ToList();
        var query = db.Products.Include(p => p.LocationLevels).Where(p => ids.Contains(p.Id));
        var products = await (write ? query : query.AsNoTracking()).ToDictionaryAsync(p => p.Id, cancellationToken);
        var results = new List<WriteError?>();
        foreach (var (productId, requested) in cards)
        {
            if (!products.TryGetValue(productId, out var product))
            {
                results.Add(WriteError.NotFound);
                continue;
            }

            var (levels, problem) = await LevelsAsync(requested, cancellationToken);
            if (problem is not null)
            {
                results.Add(WriteError.Invalid("locationLevels", problem));
                continue;
            }

            results.Add(null);
            if (write)
            {
                ReplaceLevels(product, levels);
                product.RowVersion = ProductRules.NewRowVersion();
            }
        }

        try
        {
            if (!write || results.Any(r => r is not null))
            {
                return results;
            }

            var saveProblem = await SaveAsync(cancellationToken);
            return saveProblem is null ? results : [.. results.Select(_ => saveProblem)];
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>New cards only: <see cref="WriteManyAsync"/> without updates.</summary>
    public Task<IReadOnlyList<BulkCardResult>> CreateManyAsync(IReadOnlyList<SaveProductRequest> requests, bool canSetPrice, CancellationToken cancellationToken) =>
        WriteManyAsync([.. requests.Select(r => new BulkCard(r))], canSetPrice, cancellationToken);

    /// <summary>The base codes the checked or written cards opened (or would open), as written, in order.</summary>
    public IReadOnlyList<OpenedBaseCode> OpenedBaseCodes => bulk?.Opened ?? [];

    /// <summary>
    /// The cards already there for the (brand, normalized full code) keys: one query per brand and up to 1000 codes, never
    /// one per row. There is no unique index on the key (issue 13: it would break the existing data and the screen).
    /// </summary>
    public async Task<Dictionary<(Guid BrandId, string Normalized), Guid>> FindByKeysAsync(
        IEnumerable<(Guid BrandId, string Normalized)> keys, CancellationToken cancellationToken)
    {
        var found = new Dictionary<(Guid, string), Guid>();
        foreach (var brand in keys.Distinct().GroupBy(k => k.BrandId))
        {
            foreach (var chunk in brand.Select(k => k.Normalized).Chunk(1000))
            {
                var rows = await db.Products.AsNoTracking().Where(p => p.BrandId == brand.Key && chunk.Contains(p.NormalizedDesignation))
                    .Select(p => new { p.NormalizedDesignation, p.Id }).ToListAsync(cancellationToken);
                foreach (var row in rows)
                {
                    found.TryAdd((brand.Key, row.NormalizedDesignation), row.Id);
                }
            }
        }

        return found;
    }

    /// <summary>
    /// After a bulk write: the search index is rebuilt once (ADR 0008), not refreshed per card or per part, and the open
    /// screens hear it once (issue 17): a bulk write does not go through the change feed card by card.
    /// </summary>
    public async Task BulkFinishedAsync(CancellationToken cancellationToken)
    {
        await searchIndex.RebuildAsync(cancellationToken);
        live.Publish(LiveSignal.Everything(LiveTopic.Catalog));
        bulk = null;
    }

    private async Task<WriteError?> CheckAsync(BulkCard card, Product product, bool canSetPrice, CancellationToken cancellationToken)
    {
        if (card.ExistingId is not null && await StockLockAsync(product, card.Request, cancellationToken) is { } locked)
        {
            return locked;
        }

        return await ApplyAsync(card.Request, product, canSetPrice, cancellationToken);
    }

    private async Task<Dictionary<Guid, Product>> LoadExistingAsync(IReadOnlyList<BulkCard> cards, CancellationToken cancellationToken)
    {
        var ids = cards.Where(c => c.ExistingId is not null).Select(c => c.ExistingId!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        return await WithChildren(db.Products).Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
    }

    /// <summary>
    /// The barcodes and suppliers the cards of one call name, read in a few queries (1000 values each) instead of one per
    /// card: who holds each barcode now, and each named supplier (issue 13 fix round, engine I-4).
    /// </summary>
    private async Task LoadLookupsAsync(IReadOnlyList<BulkCard> cards, CancellationToken cancellationToken)
    {
        var batch = bulk!;
        batch.TakenBarcodes.Clear();
        var barcodes = cards.SelectMany(c => c.Request.Barcodes ?? []).Select(b => b?.Trim() ?? string.Empty)
            .Where(b => b.Length is > 0 and <= ProductRules.BarcodeLength).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var chunk in barcodes.Chunk(1000))
        {
            var rows = await db.Set<ProductBarcode>().AsNoTracking().Where(b => chunk.Contains(b.Barcode))
                .Select(b => new { b.Barcode, b.ProductId }).ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                batch.TakenBarcodes.TryAdd(row.Barcode, row.ProductId);
            }
        }

        batch.ChosenBaseCodes.Clear();
        var chosen = cards.Select(c => c.Request.BaseCodeId).OfType<Guid>().Distinct().ToList();
        foreach (var chunk in chosen.Chunk(1000))
        {
            foreach (var row in await db.BaseCodes.AsNoTracking().Where(b => chunk.Contains(b.Id)).Select(b => new { b.Id, b.CategoryId }).ToListAsync(cancellationToken))
            {
                batch.ChosenBaseCodes[row.Id] = row.CategoryId;
            }
        }

        var suppliers = cards.Select(c => c.Request.PreferredSupplierId).OfType<Guid>().Where(id => !batch.Suppliers.ContainsKey(id)).Distinct().ToList();
        if (suppliers.Count > 0)
        {
            foreach (var (id, supplier) in await parties.FindManyAsync(suppliers, cancellationToken))
            {
                batch.Suppliers[id] = supplier;
            }
        }
    }

    /// <summary>
    /// Loads the small reference tables once per import, so a card costs no query for its category, brand or unit. A dry
    /// run's state (base codes it would open) is dropped before writing: the write reads the tables again. Within one phase
    /// the tables are not read again: a brand, unit or supplier deactivated while a long write runs is still accepted for
    /// its later parts (the same as a screen save that started before the change).
    /// </summary>
    private async Task BeginBulkAsync(IReadOnlySet<Guid>? pendingBrandIds, bool writing, CancellationToken cancellationToken)
    {
        if (bulk is not null && bulk.Writing != writing)
        {
            bulk = null;
        }

        if (bulk is not null)
        {
            bulk.PendingBrands = pendingBrandIds ?? bulk.PendingBrands;
            return;
        }

        var brands = await db.Brands.AsNoTracking().Select(b => new { b.Id, b.IsActive }).ToListAsync(cancellationToken);
        bulk = new BulkState
        {
            Categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.CodePrefix, cancellationToken),
            AllBrands = [.. brands.Select(b => b.Id)],
            ActiveBrands = [.. brands.Where(b => b.IsActive).Select(b => b.Id)],
            Units = [.. await db.Units.AsNoTracking().Select(u => u.Id).ToListAsync(cancellationToken)],
            PendingBrands = pendingBrandIds ?? new HashSet<Guid>(),
            Writing = writing,
        };
    }

    /// <summary>The parse with one dictionary for the whole import, read again only when a card names a category or brand it lacks.</summary>
    private async Task<(DesignationParse Parse, long Version)> BulkParseAsync(string designation, Guid categoryId, Guid brandId, CancellationToken cancellationToken)
    {
        var batch = bulk!;
        if (batch.Dictionary is not { } dictionary || dictionary.Category(categoryId) is null
            || (!dictionary.BrandNames.ContainsKey(brandId) && !batch.PendingBrands.Contains(brandId)))
        {
            dictionary = await snapshots.GetAsync(db, categoryId, batch.PendingBrands.Contains(brandId) ? null : brandId, cancellationToken);
            batch.Dictionary = dictionary;
        }

        return (DesignationParser.Parse(designation, categoryId, brandId, dictionary), dictionary.Version);
    }

    /// <summary>The category's base codes, read once per import; those opened by the import are added as they open.</summary>
    private async Task<Guid?> BulkBaseCodeAsync(Guid categoryId, string canonical, CancellationToken cancellationToken)
    {
        var batch = bulk!;
        if (!batch.BaseCodes.TryGetValue(categoryId, out var codes))
        {
            codes = await db.BaseCodes.AsNoTracking().Where(b => b.CategoryId == categoryId).ToDictionaryAsync(b => b.CanonicalCode, b => b.Id, StringComparer.Ordinal, cancellationToken);
            batch.BaseCodes[categoryId] = codes;
        }

        return codes.TryGetValue(canonical, out var id) ? id : null;
    }

    private async Task<bool> BranchExistsAsync(Guid branchId, CancellationToken cancellationToken)
    {
        if (bulk is not { } batch)
        {
            return await branches.ExistsAsync(branchId, cancellationToken);
        }

        if (!batch.Branches.TryGetValue(branchId, out var exists))
        {
            exists = await branches.ExistsAsync(branchId, cancellationToken);
            batch.Branches[branchId] = exists;
        }

        return exists;
    }

    /// <summary>What an import keeps for the length of the request: the reference tables and what it has seen so far.</summary>
    private sealed class BulkState
    {
        public required Dictionary<Guid, string> Categories { get; init; }

        public required HashSet<Guid> AllBrands { get; init; }

        public required HashSet<Guid> ActiveBrands { get; init; }

        public required HashSet<Guid> Units { get; init; }

        public required IReadOnlySet<Guid> PendingBrands { get; set; }

        public Dictionary<Guid, Dictionary<string, Guid>> BaseCodes { get; } = [];

        public List<OpenedBaseCode> Opened { get; } = [];

        public Dictionary<string, Guid> Barcodes { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Who holds each barcode of the current call in the database (read per call: another card may take one meanwhile).</summary>
        public Dictionary<string, Guid> TakenBarcodes { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The suppliers named so far, read once per phase of the import.</summary>
        public Dictionary<Guid, PartyReference> Suppliers { get; } = [];

        /// <summary>The category of each base code the cards of the current call name (an update carries its card's base code).</summary>
        public Dictionary<Guid, Guid> ChosenBaseCodes { get; } = [];

        public Dictionary<Guid, bool> Branches { get; } = [];

        public EquivalenceDictionary? Dictionary { get; set; }

        public bool Writing { get; init; }

        /// <summary>Forgets the base codes opened since <paramref name="count"/>: their save did not happen.</summary>
        public void ForgetOpenedAfter(int count)
        {
            foreach (var lost in Opened.Skip(count))
            {
                BaseCodes[lost.CategoryId].Remove(lost.CanonicalCode);
            }

            Opened.RemoveRange(count, Opened.Count - count);
        }
    }

    /// <summary>
    /// Once a card has stock or movements its balances are in its base unit: the base unit, the factors of its additional
    /// units and its tracking type stay as they are, and no additional unit is removed. A new additional unit may be added.
    /// Stock is asked only when the save changes one of these.
    /// </summary>
    private async Task<WriteError?> StockLockAsync(Product product, SaveProductRequest request, CancellationToken cancellationToken)
    {
        var requested = (request.Units ?? []).GroupBy(u => u.UnitId).ToDictionary(g => g.Key, g => g.First().Factor);
        string? field = null;
        if (request.UnitId != product.UnitId)
        {
            field = "unitId";
        }
        else if (request.TrackingType != product.TrackingType)
        {
            field = "trackingType";
        }
        else if (product.Units.Any(u => !requested.TryGetValue(u.UnitId, out var factor) || factor != u.Factor))
        {
            field = "units";
        }

        if (field is null || !await stockUsage.HasStockOrMovementsAsync(product.Id, cancellationToken))
        {
            return null;
        }

        return WriteError.Invalid(field, StockLockedMessage);
    }

    /// <summary>The cards with their barcodes, alternative codes, units and location levels.</summary>
    public static IQueryable<Product> WithChildren(IQueryable<Product> products) =>
        products.Include(p => p.Barcodes).Include(p => p.AltCodes).Include(p => p.Units).Include(p => p.LocationLevels).Include(p => p.Affixes)
            .AsSplitQuery();

    /// <summary>Only a barcode taken by another card and a clash of the generated internal code are reported as validation errors.</summary>
    private Task<WriteError?> SaveAsync(CancellationToken cancellationToken) =>
        WriterSaves.SaveUniqueAsync(
            db, cancellationToken,
            new ApiProblems.UniqueIndex("IX_ProductBarcode_Barcode", "barcodes", "Bu barkod başka bir kartta kayıtlı."),
            new ApiProblems.UniqueIndex("IX_Products_CompanyId_InternalCode", "internalCode", "İç kod başka bir kartla çakıştı; tekrar deneyin."),
            new ApiProblems.UniqueIndex("IX_BaseCodes_CompanyId_CategoryId_CanonicalCode", BaseCodeRace, "Ana kod aynı anda başka bir kartla açıldı; tekrar deneyin."));

    /// <summary>
    /// Saves the card. When another card opened the same base code first, the base code this save opened is dropped and
    /// the card takes the other one.
    /// </summary>
    private async Task<WriteError?> SaveCardAsync(Product product, CancellationToken cancellationToken)
    {
        var problem = await SaveAsync(cancellationToken);
        if (problem?.Field == BaseCodeRace && opened is { } lost)
        {
            if (lost.Belt is { } belt)
            {
                db.Entry(belt).State = EntityState.Detached;
            }

            db.Entry(lost).State = EntityState.Detached;
            opened = null;
            product.BaseCodeId = await db.BaseCodes.AsNoTracking()
                .Where(b => b.CategoryId == lost.CategoryId && b.CanonicalCode == lost.CanonicalCode).Select(b => (Guid?)b.Id).SingleAsync(cancellationToken);
            problem = await SaveAsync(cancellationToken);
        }

        return problem;
    }

    /// <summary>Tells the feed after the save (the search index reads the card again before the request answers).</summary>
    private async Task<WriteResult<Product>> SavedAsync(Product product)
    {
        await feed.ProductSavedAsync(product.Id);
        return product;
    }

    /// <summary>Checks the request and, when it is fine, copies it onto the card; otherwise returns the error.</summary>
    private async Task<WriteError?> ApplyAsync(SaveProductRequest request, Product product, bool canSetPrice, CancellationToken cancellationToken)
    {
        var designation = DefinitionRules.Text(request.Designation, ProductRules.DesignationLength);
        var normalized = CodeNormalizer.Normalize(designation);
        if (designation is null || normalized.Length == 0)
        {
            return WriteError.Invalid("designation", $"Tam kod gerekli ve en fazla {ProductRules.DesignationLength} karakter olabilir.");
        }

        var name = string.IsNullOrWhiteSpace(request.Name) ? designation : DefinitionRules.Text(request.Name, ProductRules.NameLength);
        if (name is null)
        {
            return WriteError.Invalid("name", $"Ad en fazla {ProductRules.NameLength} karakter olabilir.");
        }

        if (DefinitionRules.IsOnlyMarks(name))
        {
            return WriteError.Invalid("name", DefinitionRules.OnlyMarksMessage);
        }

        if (!Enum.IsDefined(request.TrackingType))
        {
            return WriteError.Invalid("trackingType", "Takip tipi Yok, Lot ya da Seri olmalı.");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > ProductRules.NoteLength)
        {
            return WriteError.Invalid("note", $"Not en fazla {ProductRules.NoteLength} karakter olabilir.");
        }

        var categoryId = request.CategoryId;
        if (request.BaseCodeId is { } baseCodeId)
        {
            var baseCategory = bulk is { } chosenBases && chosenBases.ChosenBaseCodes.TryGetValue(baseCodeId, out var chosenBase)
                ? chosenBase
                : await db.BaseCodes.AsNoTracking().Where(b => b.Id == baseCodeId).Select(b => (Guid?)b.CategoryId).SingleOrDefaultAsync(cancellationToken);
            if (baseCategory is null)
            {
                return WriteError.Invalid("baseCodeId", "Ana kod bulunamadı.");
            }

            if (categoryId is not null && categoryId != baseCategory)
            {
                return WriteError.Invalid("baseCodeId", "Ana kod seçilen kategoriye ait değil.");
            }

            categoryId = baseCategory;
        }

        if (categoryId is not { } category
            || !(bulk is { } known ? known.Categories.ContainsKey(category) : await db.Categories.AnyAsync(c => c.Id == category, cancellationToken)))
        {
            return WriteError.Invalid("categoryId", "Kategori seçin.");
        }

        var brandAllowed = bulk is { } batchBrands
            ? batchBrands.ActiveBrands.Contains(request.BrandId) || batchBrands.PendingBrands.Contains(request.BrandId)
                || (request.BrandId == product.BrandId && batchBrands.AllBrands.Contains(request.BrandId))
            : await db.Brands.AnyAsync(b => b.Id == request.BrandId && (b.IsActive || b.Id == product.BrandId), cancellationToken);
        if (!brandAllowed)
        {
            return WriteError.Invalid("brandId", "Marka bulunamadı ya da pasif.");
        }

        if (!(bulk is { } batchUnits ? batchUnits.Units.Contains(request.UnitId) : await db.Units.AnyAsync(u => u.Id == request.UnitId, cancellationToken)))
        {
            return WriteError.Invalid("unitId", "Birim bulunamadı.");
        }

        var derived = await DeriveBaseCodeAsync(designation, category, request.BrandId, request.BaseCodeId, cancellationToken);
        if (derived.Problem is { } baseCodeProblem)
        {
            return baseCodeProblem;
        }

        decimal? price = product.ListPrice;
        var currency = product.Currency;
        if (canSetPrice)
        {
            currency = string.IsNullOrWhiteSpace(request.Currency) ? null : request.Currency.Trim().ToUpperInvariant();
            price = request.ListPrice;
            if ((price is null) != (currency is null))
            {
                return WriteError.Invalid("listPrice", "Liste fiyatı ve para birimi birlikte girilmeli.");
            }

            if (price is < 0 or > ProductRules.MaxNumber)
            {
                return WriteError.Invalid("listPrice", "Liste fiyatı sıfır ya da daha büyük bir sayı olmalı.");
            }

            if (currency is not null && !Currencies.All.Contains(currency))
            {
                return WriteError.Invalid("currency", $"Para birimi {string.Join(", ", Currencies.All)} olmalı.");
            }
        }

        if (request.PreferredSupplierId is { } supplierId && supplierId != product.PreferredSupplierId
            && (bulk is { } batchSuppliers ? batchSuppliers.Suppliers.GetValueOrDefault(supplierId) : await parties.FindAsync(supplierId, cancellationToken))
                is not { IsSupplier: true, IsActive: true })
        {
            return WriteError.Invalid("preferredSupplierId", "Tercih edilen tedarikçi, tedarikçi olarak işaretli, aktif bir cari olmalı.");
        }

        var barcodes = await BarcodesAsync(request.Barcodes, product.Id, cancellationToken);
        if (barcodes.Problem is not null)
        {
            return WriteError.Invalid("barcodes", barcodes.Problem);
        }

        var altCodes = AltCodesOf(request.AltCodes, out var altProblem);
        if (altProblem is not null)
        {
            return WriteError.Invalid("altCodes", altProblem);
        }

        var units = await UnitsAsync(request.Units, request.UnitId, cancellationToken);
        if (units.Problem is not null)
        {
            return WriteError.Invalid("units", units.Problem);
        }

        var levels = await LevelsAsync(request.LocationLevels, cancellationToken);
        if (levels.Problem is not null)
        {
            return WriteError.Invalid("locationLevels", levels.Problem);
        }

        product.CategoryId = category;
        product.BaseCodeId = derived.BaseCodeId;
        product.BrandId = request.BrandId;
        product.Designation = designation;
        product.NormalizedDesignation = normalized;
        product.Name = name;
        product.UnitId = request.UnitId;
        product.TrackingType = request.TrackingType;
        product.PreferredSupplierId = request.PreferredSupplierId;
        product.ListPrice = price;
        product.Currency = currency;
        product.Note = note;
        product.IsActive = request.IsActive;

        ReplaceBarcodes(product, barcodes.Value);
        ReplaceAltCodes(product, altCodes);
        ReplaceUnits(product, units.Value);
        ReplaceLevels(product, levels.Value);
        ProductEquivalence.Apply(product, derived.Parse, derived.Version, db);
        return null;
    }

    /// <summary>
    /// The base code the full code points to (issue 07, note 2): the one of the card's category with the canonical code
    /// read from the full code, opened when the category does not have it yet (S3). A chosen base code must be that one.
    /// When no base code can be read (no digits, an unreadable belt code, an unknown text in front of it, a category
    /// kept by hand) the chosen one is kept, or none.
    /// </summary>
    private async Task<Derivation> DeriveBaseCodeAsync(
        string designation, Guid categoryId, Guid brandId, Guid? chosenId, CancellationToken cancellationToken)
    {
        var (parse, version) = bulk is null
            ? await equivalence.ReadAsync(designation, categoryId, brandId, cancellationToken)
            : await BulkParseAsync(designation, categoryId, brandId, cancellationToken);
        if (parse is not { BaseCode: { } canonical, BaseCodeDerivable: true })
        {
            return new(chosenId, parse, version, null);
        }

        var written = parse.BeltCode ?? canonical;
        var existing = bulk is null
            ? await db.BaseCodes.AsNoTracking()
                .Where(b => b.CategoryId == categoryId && b.CanonicalCode == canonical).Select(b => (Guid?)b.Id).SingleOrDefaultAsync(cancellationToken)
            : await BulkBaseCodeAsync(categoryId, canonical, cancellationToken);
        if (chosenId is { } chosen && chosen != existing)
        {
            var chosenCode = await db.BaseCodes.AsNoTracking().Where(b => b.Id == chosen).Select(b => b.Code).SingleAsync(cancellationToken);
            return new(null, parse, version, WriteError.Invalid("baseCodeId", $"Tam kod {written} ana kodunu gösteriyor; seçilen ana kod {chosenCode}."));
        }

        if (existing is not null)
        {
            return new(existing, parse, version, null);
        }

        var added = await baseCodes.AddAsync(new SaveBaseCodeRequest(written, categoryId), cancellationToken);
        if (added.Error is { } error)
        {
            return new(null, parse, version, WriteError.Invalid("designation", $"Tam koddan okunan ana kod açılamadı: {error.Message}"));
        }

        opened = added.Value;
        if (bulk is { } batch)
        {
            batch.BaseCodes[categoryId][canonical] = added.Value!.Id;
            batch.Opened.Add(new OpenedBaseCode(categoryId, written, canonical));
        }

        return new(added.Value!.Id, parse, version, null);
    }

    private sealed record Derivation(Guid? BaseCodeId, DesignationParse Parse, long Version, WriteError? Problem);

    private async Task<(List<string> Value, string? Problem)> BarcodesAsync(
        IReadOnlyList<string>? requested, Guid productId, CancellationToken cancellationToken)
    {
        var barcodes = new List<string>();
        foreach (var text in requested ?? [])
        {
            var barcode = text?.Trim() ?? string.Empty;
            if (barcode.Length == 0)
            {
                continue;
            }

            if (barcode.Length > ProductRules.BarcodeLength)
            {
                return ([], $"Barkod en fazla {ProductRules.BarcodeLength} karakter olabilir.");
            }

            if (barcodes.Contains(barcode, StringComparer.OrdinalIgnoreCase))
            {
                return ([], $"\"{barcode}\" barkodu birden çok kez yazılmış.");
            }

            barcodes.Add(barcode);
        }

        if (barcodes.Count > ProductRules.MaxBarcodes)
        {
            return ([], $"Bir kartta en çok {ProductRules.MaxBarcodes} barkod olabilir.");
        }

        if (barcodes.Count == 0)
        {
            return (barcodes, null);
        }

        if (bulk is { } batch)
        {
            if (barcodes.FirstOrDefault(b => batch.Barcodes.TryGetValue(b, out var owner) && owner != productId) is { } twice)
            {
                return ([], $"\"{twice}\" barkodu dosyada başka bir kartta da yazılı.");
            }

            foreach (var barcode in barcodes)
            {
                batch.Barcodes[barcode] = productId;
            }
        }

        var taken = bulk is { } loaded
            ? barcodes.FirstOrDefault(b => loaded.TakenBarcodes.TryGetValue(b, out var owner) && owner != productId)
            : await db.Set<ProductBarcode>().Where(b => barcodes.Contains(b.Barcode) && b.ProductId != productId)
                .Select(b => b.Barcode).FirstOrDefaultAsync(cancellationToken);
        return taken is null ? (barcodes, null) : ([], $"\"{taken}\" barkodu başka bir kartta kayıtlı.");
    }

    private static List<(string Code, string Normalized, AltCodeKind Kind)> AltCodesOf(IReadOnlyList<AltCode>? requested, out string? problem)
    {
        problem = null;
        var codes = new List<(string, string, AltCodeKind)>();
        foreach (var alt in requested ?? [])
        {
            var code = DefinitionRules.Text(alt.Code, ProductRules.AltCodeLength);
            var normalized = CodeNormalizer.Normalize(code);
            if (code is null || normalized.Length == 0)
            {
                problem = $"Alternatif kod gerekli ve en fazla {ProductRules.AltCodeLength} karakter olabilir.";
                return [];
            }

            if (!Enum.IsDefined(alt.Kind))
            {
                problem = "Alternatif kod türü OEM, Eski kod, Tedarikçi kodu, İnç gösterimi ya da Diğer olmalı.";
                return [];
            }

            if (!codes.Any(c => c.Item2 == normalized && c.Item3 == alt.Kind))
            {
                codes.Add((code, normalized, alt.Kind));
            }
        }

        if (codes.Count > ProductRules.MaxAltCodes)
        {
            problem = $"Bir kartta en çok {ProductRules.MaxAltCodes} alternatif kod olabilir.";
            return [];
        }

        return codes;
    }

    private async Task<(List<ProductUnit> Value, string? Problem)> UnitsAsync(
        IReadOnlyList<ProductUnit>? requested, Guid baseUnitId, CancellationToken cancellationToken)
    {
        var units = requested ?? [];
        if (units.Count > ProductRules.MaxUnits)
        {
            return ([], $"Bir kartta en çok {ProductRules.MaxUnits} ek birim olabilir.");
        }

        foreach (var unit in units)
        {
            if (unit.UnitId == baseUnitId)
            {
                return ([], "Temel birim ek birim olarak yazılamaz.");
            }

            if (unit.Factor is <= 0 or > ProductRules.MaxFactor)
            {
                return ([], "Birim katsayısı sıfırdan büyük bir sayı olmalı.");
            }
        }

        if (units.Select(u => u.UnitId).Distinct().Count() != units.Count)
        {
            return ([], "Aynı birim birden çok kez yazılmış.");
        }

        var ids = units.Select(u => u.UnitId).ToList();
        if (ids.Count > 0
            && (bulk is { } batch ? !ids.All(batch.Units.Contains) : await db.Units.CountAsync(u => ids.Contains(u.Id), cancellationToken) != ids.Count))
        {
            return ([], "Ek birimlerden biri bulunamadı.");
        }

        return ([.. units], null);
    }

    private async Task<(List<LocationLevel> Value, string? Problem)> LevelsAsync(
        IReadOnlyList<LocationLevel>? requested, CancellationToken cancellationToken)
    {
        var levels = new List<LocationLevel>();
        foreach (var level in requested ?? [])
        {
            if (level.Min is null && level.Max is null)
            {
                continue;
            }

            if (level.Min is < 0 or > ProductRules.MaxNumber || level.Max is < 0 or > ProductRules.MaxNumber)
            {
                return ([], "Min ve maks sıfır ya da daha büyük bir sayı olmalı.");
            }

            if (level.Min > level.Max)
            {
                return ([], "Min değeri maks değerinden büyük olamaz.");
            }

            if (levels.Any(l => l.BranchId == level.BranchId))
            {
                return ([], "Bir lokasyon için birden çok min/maks yazılmış.");
            }

            if (!await BranchExistsAsync(level.BranchId, cancellationToken))
            {
                return ([], "Lokasyon bulunamadı.");
            }

            levels.Add(level);
        }

        return (levels, null);
    }

    // The children are matched by what identifies them (barcode, unit, location), so unchanged rows are
    // neither deleted nor inserted again; the barcode's unique index would otherwise trip over its own old row.
    private void ReplaceBarcodes(Product product, List<string> barcodes)
    {
        foreach (var old in product.Barcodes.Where(o => !barcodes.Contains(o.Barcode, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            product.Barcodes.Remove(old);
            db.Remove(old);
        }

        foreach (var barcode in barcodes.Where(b => !product.Barcodes.Any(o => string.Equals(o.Barcode, b, StringComparison.OrdinalIgnoreCase))))
        {
            product.Barcodes.Add(new ProductBarcode { Id = Guid.CreateVersion7(), ProductId = product.Id, Barcode = barcode });
        }
    }

    private void ReplaceAltCodes(Product product, List<(string Code, string Normalized, AltCodeKind Kind)> codes)
    {
        foreach (var old in product.AltCodes.Where(o => !codes.Any(c => c.Normalized == o.NormalizedCode && c.Kind == o.Kind)).ToList())
        {
            product.AltCodes.Remove(old);
            db.Remove(old);
        }

        foreach (var (code, normalized, kind) in codes)
        {
            var existing = product.AltCodes.SingleOrDefault(o => o.NormalizedCode == normalized && o.Kind == kind);
            if (existing is null)
            {
                product.AltCodes.Add(new ProductAltCode { Id = Guid.CreateVersion7(), ProductId = product.Id, Code = code, NormalizedCode = normalized, Kind = kind });
            }
            else
            {
                existing.Code = code;
            }
        }
    }

    private void ReplaceUnits(Product product, List<ProductUnit> units)
    {
        foreach (var old in product.Units.Where(o => units.All(u => u.UnitId != o.UnitId)).ToList())
        {
            product.Units.Remove(old);
            db.Remove(old);
        }

        foreach (var unit in units)
        {
            var existing = product.Units.SingleOrDefault(o => o.UnitId == unit.UnitId);
            if (existing is null)
            {
                product.Units.Add(new ProductUnitLink { ProductId = product.Id, UnitId = unit.UnitId, Factor = unit.Factor });
            }
            else
            {
                existing.Factor = unit.Factor;
            }
        }
    }

    private void ReplaceLevels(Product product, List<LocationLevel> levels)
    {
        foreach (var old in product.LocationLevels.Where(o => levels.All(l => l.BranchId != o.BranchId)).ToList())
        {
            product.LocationLevels.Remove(old);
            db.Remove(old);
        }

        foreach (var level in levels)
        {
            var existing = product.LocationLevels.SingleOrDefault(o => o.BranchId == level.BranchId);
            if (existing is null)
            {
                product.LocationLevels.Add(new ProductLocationLevel { ProductId = product.Id, BranchId = level.BranchId, Min = level.Min, Max = level.Max });
            }
            else
            {
                existing.Min = level.Min;
                existing.Max = level.Max;
            }
        }
    }
}

/// <summary>A card for <see cref="ProductWriter.WriteManyAsync"/>: a new one, or the changes of the card <paramref name="ExistingId"/>.</summary>
internal sealed record BulkCard(SaveProductRequest Request, Guid? ExistingId = null);

/// <summary>A card's result in a bulk call: refused with the error, already there (a new card another one took first), or fine.</summary>
internal sealed record BulkCardResult(WriteError? Error, bool Exists = false, Product? Product = null);

/// <summary>A base code an import opens because a card's full code points to it (issue 07, S3).</summary>
internal sealed record OpenedBaseCode(Guid CategoryId, string Code, string CanonicalCode);
