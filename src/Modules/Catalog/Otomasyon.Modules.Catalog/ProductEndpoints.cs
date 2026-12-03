using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog;

/// <summary>Field limits and rules of a stock card.</summary>
internal static class ProductRules
{
    public const int InternalCodeLength = 20;
    public const int DesignationLength = 100;
    public const int NameLength = 200;
    public const int NoteLength = 500;
    public const int BarcodeLength = 50;
    public const int AltCodeLength = 60;
    public const int MaxBarcodes = 20;
    public const int MaxAltCodes = 50;
    public const int MaxUnits = 10;
    public const int ListCount = 200;

    /// <summary>The largest price or quantity that fits the columns (precision 18, scale 4).</summary>
    public const decimal MaxNumber = 99_999_999_999_999m;

    /// <summary>The largest unit factor that fits the column (precision 18, scale 6).</summary>
    public const decimal MaxFactor = 999_999_999_999m;

    public static string InternalCodeFor(string prefix, int number) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{prefix}-{number:D6}");
}

/// <summary>Stock cards (Stok Kartı) with their barcodes, alternative codes, units and per-location levels.</summary>
internal static class ProductEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var products = api.MapGroup("/products");
        var view = PermissionPolicy.For(CatalogPermissions.ProductsView);
        products.MapGet("/", SearchAsync).RequireAuthorization(view);
        products.MapGet("/{id:guid}", GetAsync).RequireAuthorization(view);

        var manage = products.MapGroup("").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsManage));
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
    }

    /// <summary>
    /// Lists cards, passive ones included (each carries <c>isActive</c>). <c>q</c> matches the normalized full code,
    /// the internal code, the name (by its folded search key), an alternative code, a barcode, or (for a belt code such as
    /// <c>SPC 5244 Li</c>) the belt base code it reads into; a size query (<c>17x1350</c>) finds only the cards of the belts of that
    /// size. The other parameters filter by category, brand and base code.
    /// </summary>
    private static async Task<IResult> SearchAsync(
        string? q, Guid? categoryId, Guid? brandId, Guid? baseCodeId,
        ClaimsPrincipal user, IAuthorizationService authorization, CatalogDbContext db, BeltSearch beltSearch, CancellationToken cancellationToken)
    {
        IQueryable<Product> query = WithChildren(db.Products.AsNoTracking());
        if (categoryId is { } category)
        {
            query = query.Where(p => p.CategoryId == category);
        }

        if (brandId is { } brand)
        {
            query = query.Where(p => p.BrandId == brand);
        }

        if (baseCodeId is { } baseCode)
        {
            query = query.Where(p => p.BaseCodeId == baseCode);
        }

        var text = q?.Trim() ?? string.Empty;
        var belt = await beltSearch.FindAsync(text, cancellationToken);
        if (belt is { IsSizeQuery: true })
        {
            // A size query is no code text: every spelling of it (17x1350, 17*1350, 17×1350) gives the same cards.
            var sizeIds = belt.BaseCodeIds;
            query = query.Where(p => p.BaseCodeId != null && sizeIds.Contains(p.BaseCodeId.Value));
        }
        else if (text.Length > 0)
        {
            var normalized = CodeNormalizer.Normalize(text);
            var upper = text.ToUpperInvariant();
            var folded = SearchText.Fold(text);
            if (folded.Length == 0)
            {
                // Only marks or invisible characters: nothing to look for, rather than every card.
                return Results.Ok(Array.Empty<ProductSummary>());
            }

            var hasCode = normalized.Length > 0;
            var hasBelt = belt is not null;
            var beltIds = belt?.BaseCodeIds ?? db.BeltSpecs.Where(_ => false).Select(s => s.BaseCodeId);

            // A size no V profile has (100*300) is text, found in every spelling of its separator and its blanks.
            var size = BeltSearch.SizeText(text) ?? string.Empty;
            var sizeCode = CodeNormalizer.Normalize(size);
            var hasSize = size.Length > 0;
            query = query.Where(p =>
                (hasCode && p.NormalizedDesignation.Contains(normalized))
                || p.InternalCode.Contains(upper)
                || p.NameSearchKey.Contains(folded)
                || p.Barcodes.Any(b => b.Barcode == text)
                || (hasCode && p.AltCodes.Any(a => a.NormalizedCode.Contains(normalized)))
                || (hasBelt && p.BaseCodeId != null && beltIds.Contains(p.BaseCodeId.Value))
                || (hasSize && p.NameSearchKey.Replace(" ", "").Replace("*", "X").Replace("×", "X").Contains(size))
                || (hasSize && p.NormalizedDesignation.Replace("*", "X").Replace("×", "X").Contains(sizeCode)));
        }

        var found = await query.OrderBy(p => p.Designation).ThenBy(p => p.InternalCode).Take(ProductRules.ListCount).ToListAsync(cancellationToken);
        var showPrice = await CanSeePriceAsync(user, authorization);
        return Results.Ok(found.Select(p => ToSummary(p, showPrice)).ToList());
    }

    private static async Task<IResult> GetAsync(
        Guid id, ClaimsPrincipal user, IAuthorizationService authorization, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var product = await WithChildren(db.Products.AsNoTracking()).SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        return product is null ? Results.NotFound() : Results.Ok(ToSummary(product, await CanSeePriceAsync(user, authorization)));
    }

    private static async Task<IResult> CreateAsync(
        SaveProductRequest request, ClaimsPrincipal user, IAuthorizationService authorization, CatalogDbContext db,
        ICompanyDirectory company, IBranchDirectory branches, IPartyDirectory parties, CancellationToken cancellationToken)
    {
        var showPrice = await CanSeePriceAsync(user, authorization);
        var product = new Product { Id = Guid.CreateVersion7() };
        var context = new Context(db, branches, parties, showPrice);
        if (await ApplyAsync(request, product, context, cancellationToken) is { } problem)
        {
            return problem;
        }

        product.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        var prefix = await db.Categories.AsNoTracking().Where(c => c.Id == product.CategoryId).Select(c => c.CodePrefix).SingleAsync(cancellationToken);
        product.InternalCode = ProductRules.InternalCodeFor(prefix, await db.NextNumberAsync(product.CategoryId, cancellationToken));
        db.Products.Add(product);
        return await SaveAsync(db, cancellationToken)
            ?? Results.Created($"/api/products/{product.Id}", ToSummary(product, showPrice));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, SaveProductRequest request, ClaimsPrincipal user, IAuthorizationService authorization, CatalogDbContext db,
        IBranchDirectory branches, IPartyDirectory parties, CancellationToken cancellationToken)
    {
        var product = await WithChildren(db.Products).SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (product is null)
        {
            return Results.NotFound();
        }

        var showPrice = await CanSeePriceAsync(user, authorization);
        if (await ApplyAsync(request, product, new Context(db, branches, parties, showPrice), cancellationToken) is { } problem)
        {
            return problem;
        }

        // Even when only a barcode or a level changed, the card itself counts as changed (who and when).
        db.Entry(product).State = EntityState.Modified;
        if (request.RowVersion is { } version)
        {
            db.Entry(product).Property(p => p.RowVersion).OriginalValue = version;
        }

        try
        {
            return await SaveAsync(db, cancellationToken) ?? Results.Ok(ToSummary(product, showPrice));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: StaleMessage);
        }
    }

    private const string StaleMessage = "Kart siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    /// <summary>Only a barcode taken by another card and a clash of the generated internal code are reported as validation errors.</summary>
    private static Task<IResult?> SaveAsync(CatalogDbContext db, CancellationToken cancellationToken) =>
        ApiProblems.SaveUniqueAsync(
            db, cancellationToken,
            new ApiProblems.UniqueIndex("IX_ProductBarcode_Barcode", "barcodes", "Bu barkod başka bir kartta kayıtlı."),
            new ApiProblems.UniqueIndex("IX_Products_CompanyId_InternalCode", "internalCode", "İç kod başka bir kartla çakıştı; tekrar deneyin."));

    private sealed record Context(CatalogDbContext Db, IBranchDirectory Branches, IPartyDirectory Parties, bool ShowPrice);

    /// <summary>Checks the request and, when it is fine, copies it onto the card; otherwise returns the 400.</summary>
    private static async Task<IResult?> ApplyAsync(SaveProductRequest request, Product product, Context context, CancellationToken cancellationToken)
    {
        var db = context.Db;
        var designation = DefinitionRules.Text(request.Designation, ProductRules.DesignationLength);
        var normalized = CodeNormalizer.Normalize(designation);
        if (designation is null || normalized.Length == 0)
        {
            return ApiProblems.Validation("designation", $"Tam kod gerekli ve en fazla {ProductRules.DesignationLength} karakter olabilir.");
        }

        var name = string.IsNullOrWhiteSpace(request.Name) ? designation : DefinitionRules.Text(request.Name, ProductRules.NameLength);
        if (name is null)
        {
            return ApiProblems.Validation("name", $"Ad en fazla {ProductRules.NameLength} karakter olabilir.");
        }

        if (DefinitionRules.IsOnlyMarks(name))
        {
            return ApiProblems.Validation("name", DefinitionRules.OnlyMarksMessage);
        }

        if (!Enum.IsDefined(request.TrackingType))
        {
            return ApiProblems.Validation("trackingType", "Takip tipi Yok, Lot ya da Seri olmalı.");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > ProductRules.NoteLength)
        {
            return ApiProblems.Validation("note", $"Not en fazla {ProductRules.NoteLength} karakter olabilir.");
        }

        var categoryId = request.CategoryId;
        if (request.BaseCodeId is { } baseCodeId)
        {
            var baseCategory = await db.BaseCodes.AsNoTracking().Where(b => b.Id == baseCodeId).Select(b => (Guid?)b.CategoryId).SingleOrDefaultAsync(cancellationToken);
            if (baseCategory is null)
            {
                return ApiProblems.Validation("baseCodeId", "Ana kod bulunamadı.");
            }

            if (categoryId is not null && categoryId != baseCategory)
            {
                return ApiProblems.Validation("baseCodeId", "Ana kod seçilen kategoriye ait değil.");
            }

            categoryId = baseCategory;
        }

        if (categoryId is not { } category || !await db.Categories.AnyAsync(c => c.Id == category, cancellationToken))
        {
            return ApiProblems.Validation("categoryId", "Kategori seçin.");
        }

        if (!await db.Brands.AnyAsync(b => b.Id == request.BrandId && (b.IsActive || b.Id == product.BrandId), cancellationToken))
        {
            return ApiProblems.Validation("brandId", "Marka bulunamadı ya da pasif.");
        }

        if (!await db.Units.AnyAsync(u => u.Id == request.UnitId, cancellationToken))
        {
            return ApiProblems.Validation("unitId", "Birim bulunamadı.");
        }

        decimal? price = product.ListPrice;
        var currency = product.Currency;
        if (context.ShowPrice)
        {
            currency = string.IsNullOrWhiteSpace(request.Currency) ? null : request.Currency.Trim().ToUpperInvariant();
            price = request.ListPrice;
            if ((price is null) != (currency is null))
            {
                return ApiProblems.Validation("listPrice", "Liste fiyatı ve para birimi birlikte girilmeli.");
            }

            if (price is < 0 or > ProductRules.MaxNumber)
            {
                return ApiProblems.Validation("listPrice", "Liste fiyatı sıfır ya da daha büyük bir sayı olmalı.");
            }

            if (currency is not null && !Currencies.All.Contains(currency))
            {
                return ApiProblems.Validation("currency", $"Para birimi {string.Join(", ", Currencies.All)} olmalı.");
            }
        }

        if (request.PreferredSupplierId is { } supplierId && supplierId != product.PreferredSupplierId
            && await context.Parties.FindAsync(supplierId, cancellationToken) is not { IsSupplier: true, IsActive: true })
        {
            return ApiProblems.Validation("preferredSupplierId", "Tercih edilen tedarikçi, tedarikçi olarak işaretli, aktif bir cari olmalı.");
        }

        var barcodes = await BarcodesAsync(request.Barcodes, product.Id, db, cancellationToken);
        if (barcodes.Problem is not null)
        {
            return ApiProblems.Validation("barcodes", barcodes.Problem);
        }

        var altCodes = AltCodesOf(request.AltCodes, out var altProblem);
        if (altProblem is not null)
        {
            return ApiProblems.Validation("altCodes", altProblem);
        }

        var units = await UnitsAsync(request.Units, request.UnitId, db, cancellationToken);
        if (units.Problem is not null)
        {
            return ApiProblems.Validation("units", units.Problem);
        }

        var levels = await LevelsAsync(request.LocationLevels, context.Branches, cancellationToken);
        if (levels.Problem is not null)
        {
            return ApiProblems.Validation("locationLevels", levels.Problem);
        }

        product.CategoryId = category;
        product.BaseCodeId = request.BaseCodeId;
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

        ReplaceBarcodes(product, barcodes.Value, db);
        ReplaceAltCodes(product, altCodes, db);
        ReplaceUnits(product, units.Value, db);
        ReplaceLevels(product, levels.Value, db);
        return null;
    }

    private static async Task<(List<string> Value, string? Problem)> BarcodesAsync(
        IReadOnlyList<string>? requested, Guid productId, CatalogDbContext db, CancellationToken cancellationToken)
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

    private static async Task<(List<ProductUnit> Value, string? Problem)> UnitsAsync(
        IReadOnlyList<ProductUnit>? requested, Guid baseUnitId, CatalogDbContext db, CancellationToken cancellationToken)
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

    private static async Task<(List<LocationLevel> Value, string? Problem)> LevelsAsync(
        IReadOnlyList<LocationLevel>? requested, IBranchDirectory branches, CancellationToken cancellationToken)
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
    private static void ReplaceBarcodes(Product product, List<string> barcodes, CatalogDbContext db)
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

    private static void ReplaceAltCodes(Product product, List<(string Code, string Normalized, AltCodeKind Kind)> codes, CatalogDbContext db)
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

    private static void ReplaceUnits(Product product, List<ProductUnit> units, CatalogDbContext db)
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

    private static void ReplaceLevels(Product product, List<LocationLevel> levels, CatalogDbContext db)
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

    private static IQueryable<Product> WithChildren(IQueryable<Product> products) =>
        products.Include(p => p.Barcodes).Include(p => p.AltCodes).Include(p => p.Units).Include(p => p.LocationLevels).AsSplitQuery();

    /// <summary>Whether the caller may see list prices; without the permission the price fields come back null.</summary>
    private static async Task<bool> CanSeePriceAsync(ClaimsPrincipal user, IAuthorizationService authorization) =>
        (await authorization.AuthorizeAsync(user, PermissionPolicy.For(CatalogPermissions.PriceView))).Succeeded;

    private static ProductSummary ToSummary(Product p, bool showPrice) =>
        new(p.Id, p.InternalCode, p.CategoryId, p.BaseCodeId, p.BrandId, p.Designation, p.NormalizedDesignation, p.Name, p.UnitId,
            p.TrackingType, p.PreferredSupplierId, showPrice ? p.ListPrice : null, showPrice ? p.Currency : null, p.Note, p.IsActive,
            [.. p.Barcodes.Select(b => b.Barcode).Order(StringComparer.Ordinal)],
            [.. p.AltCodes.OrderBy(a => a.Kind).ThenBy(a => a.Code, StringComparer.Ordinal).Select(a => new AltCode(a.Code, a.Kind))],
            [.. p.Units.OrderBy(u => u.UnitId).Select(u => new ProductUnit(u.UnitId, u.Factor))],
            [.. p.LocationLevels.OrderBy(l => l.BranchId).Select(l => new LocationLevel(l.BranchId, l.Min, l.Max))],
            p.CreatedAt, p.UpdatedAt, p.RowVersion);
}
