using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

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
    IStockUsage stockUsage)
{
    /// <summary>Why a card with stock keeps its units and tracking (issue 10, hand-over note 1).</summary>
    public const string StockLockedMessage = "Bu kartın stok hareketi var; birim ve takip tipi değiştirilemez.";

    private const string StaleMessage = "Kart siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    /// <summary>The field a lost race to open the same base code is reported under; the save then takes the winner's row.</summary>
    private const string BaseCodeRace = "baseCodeRace";

    /// <summary>The base code this save opens because the full code points to one the category does not have yet (S3).</summary>
    private BaseCode? opened;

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
        if (request.RowVersion is { } version)
        {
            db.Entry(product).Property(p => p.RowVersion).OriginalValue = version;
        }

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
            var baseCategory = await db.BaseCodes.AsNoTracking().Where(b => b.Id == baseCodeId).Select(b => (Guid?)b.CategoryId).SingleOrDefaultAsync(cancellationToken);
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

        if (categoryId is not { } category || !await db.Categories.AnyAsync(c => c.Id == category, cancellationToken))
        {
            return WriteError.Invalid("categoryId", "Kategori seçin.");
        }

        if (!await db.Brands.AnyAsync(b => b.Id == request.BrandId && (b.IsActive || b.Id == product.BrandId), cancellationToken))
        {
            return WriteError.Invalid("brandId", "Marka bulunamadı ya da pasif.");
        }

        if (!await db.Units.AnyAsync(u => u.Id == request.UnitId, cancellationToken))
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
            && await parties.FindAsync(supplierId, cancellationToken) is not { IsSupplier: true, IsActive: true })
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
        var (parse, version) = await equivalence.ReadAsync(designation, categoryId, brandId, cancellationToken);
        if (parse is not { BaseCode: { } canonical, BaseCodeDerivable: true })
        {
            return new(chosenId, parse, version, null);
        }

        var written = parse.BeltCode ?? canonical;
        var existing = await db.BaseCodes.AsNoTracking()
            .Where(b => b.CategoryId == categoryId && b.CanonicalCode == canonical).Select(b => (Guid?)b.Id).SingleOrDefaultAsync(cancellationToken);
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

        var taken = await db.Set<ProductBarcode>().Where(b => barcodes.Contains(b.Barcode) && b.ProductId != productId)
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
        if (await db.Units.CountAsync(u => ids.Contains(u.Id), cancellationToken) != ids.Count)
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

            if (!await branches.ExistsAsync(level.BranchId, cancellationToken))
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
