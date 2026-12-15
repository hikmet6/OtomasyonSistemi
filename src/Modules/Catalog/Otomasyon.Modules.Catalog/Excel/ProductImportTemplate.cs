using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>
/// The "Ürün kartları" Excel template (issue 13). Natural key (Marka, Tam kod); in a belt category the full code is read
/// as a belt code, so <c>SPC 5300 Lw</c> and <c>SPC5300</c> are one card. <c>İç kod</c>, when written, finds the card
/// instead. Cards go through <see cref="ProductWriter"/>'s bulk path, the screen's rules. An unknown brand is opened at
/// the write (S2) and listed in the dry run; category, unit and supplier are never opened. An update writes the filled
/// cells only (list cells add, never remove) and is last-writer-wins.
/// </summary>
internal sealed class ProductImportTemplate(
    CatalogDbContext db, ProductWriter writer, BeltProfileSource profiles, IPartyDirectory parties, ICompanyDirectory company) : IImportTemplate
{
    public const string BrandColumn = "Marka";
    public const string CategoryColumn = "Kategori";
    public const string DesignationColumn = "Tam kod";
    public const string NameColumn = "Ad";
    public const string UnitColumn = "Birim";
    public const string TrackingColumn = "Takip tipi";
    public const string BarcodesColumn = "Barkodlar";
    public const string AltCodesColumn = "Alternatif kodlar";
    public const string SupplierColumn = "Tercih edilen tedarikçi";
    public const string PriceColumn = "Liste fiyatı";
    public const string CurrencyColumn = "Para birimi";
    public const string NoteColumn = "Not";
    public const string ActiveColumn = "Aktif";
    public const string InternalCodeColumn = "İç kod";

    public const string PriceIgnored = "Liste fiyatı ve para birimi sütunları yok sayıldı: fiyat görme izniniz yok.";
    public const string LastWriterWins = "Güncelleme son yazan kazanır: deneme ile yazma arasında ekrandan yapılan değişikliğin üstüne yazılır.";

    public static readonly IReadOnlyList<ExcelColumn> AllColumns =
    [
        new(BrandColumn, Required: true, IsKey: true, Description: "Marka adı. Tanımlı değilse yazımda açılır (deneme listeler).", Example: "SKF"),
        new(CategoryColumn, Required: true, Description: "Kategori adı ya da kod öneki; yeni kartta zorunlu. Tanımlı olmalı.", Example: "Rulman"),
        new(DesignationColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Tam kod (ör. 6204 2RS C3). Kayış kategorisinde kayış kodu (SPC 5300 Lw).", Example: "6204 2RS C3"),
        new(NameColumn, Description: "Ad; boşsa yeni kartta tam kod.", Example: "Sabit bilyalı rulman"),
        new(UnitColumn, Required: true, Description: "Birim adı ya da kısaltması; yeni kartta zorunlu. Tanımlı olmalı.", Example: "Adet"),
        new(TrackingColumn, Description: "Yok, Lot ya da Seri (boşsa Yok).", Example: "Yok"),
        new(BarcodesColumn, Description: "Barkodlar, ; ile. Güncellemede eklenir, silinmez.", Example: "8690000000001"),
        new(AltCodesColumn, Description: "Alternatif kodlar, ; ile (türü Diğer). Güncellemede eklenir, silinmez.", Example: "6204-2RSH"),
        new(SupplierColumn, ExcelColumnKind.Code, Description: "Tedarikçi carinin kodu (ör. C-000012).", Example: ""),
        new(PriceColumn, ExcelColumnKind.Number, Description: "Liste fiyatı; para birimiyle birlikte. Yalnız fiyat görme izniyle yazılır.", Example: "125,50"),
        new(CurrencyColumn, Description: "TRY, USD ya da EUR.", Example: "TRY"),
        new(NoteColumn, Description: "Not.", Example: ""),
        new(ActiveColumn, ExcelColumnKind.Boolean, Description: "Evet / Hayır (boşsa yeni kartta Evet).", Example: "Evet"),
        new(InternalCodeColumn, ExcelColumnKind.Code, Description: "Yalnız güncellemede: doluysa kart iç koduyla bulunur. Yeni kartta boş bırakın; iç kodu sistem verir.", Example: ""),
    ];

    private CatalogNames? names;
    private IReadOnlyList<BeltProfileInfo>? beltProfiles;
    private bool? canSetPrice;
    private bool brandsOpened;
    private BeltCache? belts;

    /// <summary>Brands the file names that do not exist: folded name → (name as first written, the id the cards use).</summary>
    private readonly Dictionary<string, (string Name, Guid Id)> newBrands = new(StringComparer.Ordinal);

    public string Key => "urun-kartlari";

    public string Title => "Ürün kartları";

    public IReadOnlyList<ExcelColumn> Columns => AllColumns;

    public string ImportPermission => CatalogPermissions.ProductsImport;

    public string? ExportPermission => CatalogPermissions.ProductsExport;

    public string? ExportKey => "urun-kartlari";

    public IReadOnlyList<string> GuideNotes { get; } =
    [
        "Bir kart (Marka, Tam kod) ile bulunur; İç kod doluysa onunla. Dosyada her kart bir kez yazılır.",
        "Tanımlı olmayan marka yazımda açılır; kategori, birim ve tedarikçi açılmaz, önce tanımlanmalı.",
        "Güncellemede boş hücre değere dokunmaz; Excel'den değer silinmez (silmek ekrandan).",
        "Kod hücreleri metin biçimindedir; Excel'in sayıya çevirdiği kodun baştaki sıfırı kaybolmuş olabilir.",
    ];

    public async Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var plans = await PlanAsync(part, context, writing: false, cancellationToken);
        var cards = plans.Where(p => p.Card is not null).ToList();
        var results = await writer.ValidateManyAsync(
            [.. cards.Select(p => p.Card!)], canSetPrice!.Value, newBrands.Values.Select(b => b.Id).ToHashSet(), cancellationToken);
        var byPlan = cards.Zip(results).ToDictionary(x => x.First, x => x.Second);
        return [.. plans.Select(plan => plan.Outcome ?? Outcome(plan, byPlan[plan]))];
    }

    public Task ValidatedAsync(ImportContext context, CancellationToken cancellationToken)
    {
        if (newBrands.Count > 0)
        {
            context.AddNote($"{newBrands.Count} yeni marka açılacak: {List(newBrands.Values.Select(b => b.Name))}.");
        }

        var opened = writer.OpenedBaseCodes;
        if (opened.Count > 0)
        {
            context.AddNote($"{opened.Count} yeni ana kod açılacak (tam koddan okunan): {List(opened.Select(o => o.Code))}.");
        }

        if (context.Updates)
        {
            context.AddNote(LastWriterWins);
        }

        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        if (!brandsOpened)
        {
            await OpenBrandsAsync(cancellationToken);
        }

        var plans = await PlanAsync(part, context, writing: true, cancellationToken);
        if (plans.Any(p => p.Outcome is { IsInvalid: true }))
        {
            // Something changed since the check (a supplier renamed, a card taken): the part writes nothing, as the
            // contract says, and the engine stops with these rows (fix round, engine M-1).
            return [.. plans.Select(p => p.Outcome ?? ImportOutcome.Unchanged)];
        }

        var cards = plans.Where(p => p.Card is not null).ToList();
        var results = await writer.WriteManyAsync([.. cards.Select(p => p.Card!)], canSetPrice!.Value, cancellationToken);
        var byPlan = cards.Zip(results).ToDictionary(x => x.First, x => x.Second);
        return [.. plans.Select(plan => plan.Outcome ?? (byPlan[plan].Exists ? ImportOutcome.Unchanged : Outcome(plan, byPlan[plan])))];
    }

    public Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken) =>
        writer.BulkFinishedAsync(cancellationToken);

    private static ImportOutcome Outcome(RowPlan plan, BulkCardResult result) =>
        result.Error is { } error ? ImportOutcome.Invalid(ColumnOf(error.Field), error.Message ?? "Kart bulunamadı.")
        : plan.Card!.ExistingId is null ? ImportOutcome.Create
        : plan.Unchanged ? ImportOutcome.Unchanged
        : ImportOutcome.Update;

    private sealed record RowPlan(ExcelRow Row, BulkCard? Card, ImportOutcome? Outcome, bool Unchanged = false);

    private async Task<List<RowPlan>> PlanAsync(IReadOnlyList<ExcelRow> part, ImportContext context, bool writing, CancellationToken cancellationToken)
    {
        names ??= await CatalogNames.LoadAsync(db, cancellationToken);
        beltProfiles ??= await profiles.GetAsync(cancellationToken);
        canSetPrice ??= await context.Permissions.HasAsync(CatalogPermissions.PriceView, cancellationToken);
        if (!canSetPrice.Value && part.Any(r => r.Has(PriceColumn) || r.Has(CurrencyColumn)))
        {
            context.AddWarning(PriceIgnored);
        }

        // Brands first: an unknown one is a new brand (S2), the same id for every row that names it.
        var rows = part.Select(row => (Row: row, Brand: BrandOf(row))).ToList();
        var byInternalCode = await CardsByInternalCodeAsync(rows.Where(r => r.Row.Has(InternalCodeColumn)).Select(r => ExcelValue.Upper(r.Row[InternalCodeColumn])), cancellationToken);
        var keys = rows.Where(r => !r.Row.Has(InternalCodeColumn) && r.Brand.Id is not null)
            .Select(r => (r.Brand.Id!.Value, KeyDesignation(r.Row))).ToList();
        var byKey = await writer.FindByKeysAsync(keys.Where(k => k.Item2.Belt is null).Select(k => (k.Value, k.Item2.Key)), cancellationToken);
        var beltKeys = await BeltCardsAsync(keys.Where(k => k.Item2.Belt is not null).Select(k => k.Value).Distinct().ToList(), writing, cancellationToken);
        var foundIds = byInternalCode.Values.Concat(byKey.Values).Concat(beltKeys.Values).Distinct().ToList();
        var cards = await ProductWriter.WithChildren(db.Products.AsNoTracking()).Where(p => foundIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        var suppliers = await parties.FindByCodesAsync(
            [.. part.Where(r => r.Has(SupplierColumn)).Select(r => ExcelValue.Upper(r[SupplierColumn]))], cancellationToken);

        var plans = new List<RowPlan>();
        foreach (var (row, brand) in rows)
        {
            var issues = new List<ExcelCellIssue>();
            if (brand.Problem is { } brandProblem)
            {
                issues.Add(new(BrandColumn, brandProblem));
            }

            Product? existing = null;
            string? claim = null;
            if (row.Has(InternalCodeColumn))
            {
                var code = ExcelValue.Upper(row[InternalCodeColumn]);
                claim = "IC|" + code;
                if (byInternalCode.TryGetValue(code, out var id))
                {
                    existing = cards[id];
                }
                else
                {
                    issues.Add(new(InternalCodeColumn, $"Kart bulunamadı: '{row[InternalCodeColumn]}'. Yeni kart için İç kod sütununu boş bırakın; kodu sistem verir."));
                }
            }
            else if (!row.Has(DesignationColumn))
            {
                issues.Add(new(DesignationColumn, "Tam kod gerekli."));
            }
            else if (brand.Id is { } brandId)
            {
                var key = KeyDesignation(row);
                claim = $"BK|{brandId}|{key.Belt ?? key.Key}";
                if ((key.Belt is { } belt ? beltKeys.TryGetValue((brandId, belt), out var found) : byKey.TryGetValue((brandId, key.Key), out found))
                    && cards.TryGetValue(found, out var card))
                {
                    existing = card;
                }
            }

            // One card is one row, whether a row names it by İç kod or by (Marka, Tam kod) (fix round, engine M-2).
            if ((claim is not null && !context.TryClaim(claim, row.Number, out var firstRow))
                || (existing is not null && !context.TryClaim($"ID|{existing.Id}", row.Number, out firstRow)))
            {
                issues.Add(new(row.Has(InternalCodeColumn) ? InternalCodeColumn : DesignationColumn, ImportContext.SameAs(firstRow)));
            }

            if (issues.Count > 0)
            {
                plans.Add(new RowPlan(row, null, ImportOutcome.Invalid(issues)));
                continue;
            }

            if (existing is not null && !context.Updates)
            {
                plans.Add(new RowPlan(row, null, ImportOutcome.Unchanged));
                continue;
            }

            var start = existing is null ? null : RequestOf(existing);
            var request = Read(row, start, brand.Id, suppliers, issues);
            plans.Add(issues.Count > 0
                ? new RowPlan(row, null, ImportOutcome.Invalid(issues))
                : new RowPlan(row, new BulkCard(request!, existing?.Id), null, start is not null && Same(start, request!)));
        }

        return plans;
    }

    /// <summary>The request a row asks for: a new card from its cells, or the card with its filled cells written over.</summary>
    private SaveProductRequest? Read(
        ExcelRow row, SaveProductRequest? start, Guid? brandId, IReadOnlyDictionary<string, PartyReference> suppliers, List<ExcelCellIssue> issues)
    {
        Guid? categoryId = start?.CategoryId;
        if (row.Has(CategoryColumn))
        {
            var (category, problem) = names!.Category(row[CategoryColumn]);
            if (problem is not null)
            {
                issues.Add(new(CategoryColumn, problem));
            }

            categoryId = category?.Id;
        }
        else if (start is null)
        {
            issues.Add(new(CategoryColumn, "Yeni kartta kategori gerekli."));
        }

        Guid? unitId = start?.UnitId;
        if (row.Has(UnitColumn))
        {
            var (unit, problem) = names!.Unit(row[UnitColumn]);
            if (problem is not null)
            {
                issues.Add(new(UnitColumn, problem));
            }

            unitId = unit?.Id;
        }
        else if (start is null)
        {
            issues.Add(new(UnitColumn, "Yeni kartta birim gerekli."));
        }

        var tracking = start?.TrackingType ?? TrackingType.None;
        if (row.Has(TrackingColumn))
        {
            TrackingType? read = SearchText.Fold(row[TrackingColumn]) switch
            {
                "YOK" => TrackingType.None,
                "LOT" => TrackingType.Lot,
                "SERI" => TrackingType.Serial,
                _ => null,
            };
            if (read is null)
            {
                issues.Add(new(TrackingColumn, $"Takip tipi Yok, Lot ya da Seri olmalı: '{row[TrackingColumn]}'."));
            }
            else
            {
                tracking = read.Value;
            }
        }

        var supplierId = start?.PreferredSupplierId;
        if (row.Has(SupplierColumn))
        {
            if (suppliers.TryGetValue(ExcelValue.Upper(row[SupplierColumn]), out var supplier))
            {
                supplierId = supplier.Id;
            }
            else
            {
                issues.Add(new(SupplierColumn, $"Cari bulunamadı: '{row[SupplierColumn]}' (Cariler'de bu kodla bir tedarikçi yok; cari açılmaz)."));
            }
        }

        var price = start?.ListPrice;
        var currency = start?.Currency;
        if (canSetPrice!.Value)
        {
            if (row.Has(PriceColumn))
            {
                if (ExcelValue.TryDecimal(row, PriceColumn, out var value, out var error))
                {
                    price = value;
                }
                else
                {
                    issues.Add(new(PriceColumn, error));
                }
            }

            if (row.Has(CurrencyColumn))
            {
                currency = row[CurrencyColumn].Trim().ToUpperInvariant();
            }
        }

        var active = start?.IsActive ?? true;
        if (row.Has(ActiveColumn))
        {
            if (ExcelValue.TryBoolean(row[ActiveColumn], out var value, out var error))
            {
                active = value;
            }
            else
            {
                issues.Add(new(ActiveColumn, error));
            }
        }

        if (issues.Count > 0)
        {
            return null;
        }

        var barcodes = (start?.Barcodes ?? []).ToList();
        foreach (var barcode in ExcelValue.List(row[BarcodesColumn]).Where(b => !barcodes.Contains(b, StringComparer.OrdinalIgnoreCase)))
        {
            barcodes.Add(barcode);
        }

        var altCodes = (start?.AltCodes ?? []).ToList();
        foreach (var code in ExcelValue.List(row[AltCodesColumn]))
        {
            if (!altCodes.Any(a => CodeNormalizer.Normalize(a.Code) == CodeNormalizer.Normalize(code)))
            {
                altCodes.Add(new AltCode(code, AltCodeKind.Other));
            }
        }

        // Found by the key, the card keeps its full code (the key is not a field to rewrite); found by İç kod, a filled
        // Tam kod renames it.
        var designation = start is null || row.Has(InternalCodeColumn) && row.Has(DesignationColumn) ? row[DesignationColumn] : start.Designation;
        return new SaveProductRequest(
            categoryId, categoryId == start?.CategoryId ? start?.BaseCodeId : null, brandId ?? start!.BrandId, designation, row.Has(NameColumn) ? row[NameColumn] : start?.Name, unitId!.Value,
            tracking, supplierId, price, currency, row.Has(NoteColumn) ? row[NoteColumn] : start?.Note, active,
            barcodes, altCodes, start?.Units, start?.LocationLevels);
    }

    /// <summary>The brand of a row: found, new (S2: an id now, opened at the write), blank (only with İç kod) or refused.</summary>
    private (Guid? Id, string? Problem) BrandOf(ExcelRow row)
    {
        if (!row.Has(BrandColumn))
        {
            return row.Has(InternalCodeColumn) ? (null, null) : (null, "Marka gerekli.");
        }

        var (brand, problem) = names!.Brand(row[BrandColumn]);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (brand is not null)
        {
            return (brand.Id, null);
        }

        var name = DefinitionRules.Text(row[BrandColumn], DefinitionRules.NameLength);
        if (name is null || DefinitionRules.IsOnlyMarks(name))
        {
            return (null, $"Marka adı en fazla {DefinitionRules.NameLength} karakter olabilir ve harf ya da rakam içermeli.");
        }

        var key = SearchText.Fold(name);
        if (!newBrands.TryGetValue(key, out var pending))
        {
            newBrands[key] = pending = (name, Guid.CreateVersion7());
        }

        return (pending.Id, null);
    }

    /// <summary>The key's full code: the belt code in a belt category (SPC 5300 Lw = SPC5300), otherwise the normalized code.</summary>
    private (string Key, string? Belt) KeyDesignation(ExcelRow row)
    {
        var normalized = CodeNormalizer.Normalize(row[DesignationColumn]);
        if (row.Has(CategoryColumn) && names!.Category(row[CategoryColumn]).Category is { Scheme: CodeScheme.Belt }
            && BeltCodeParser.Parse(row[DesignationColumn], beltProfiles!) is ParsedBeltCode belt)
        {
            return (normalized, belt.CanonicalCode);
        }

        return (normalized, null);
    }

    /// <summary>
    /// The belt-category cards of these brands by (brand, belt canonical code). Each brand's cards are read and parsed once
    /// per phase, not once per part (issue 13 fix round, engine M-6). While writing, each part first reads again only the
    /// belt cards created or changed since the newest one seen, so a card opened on the screen meanwhile, and the cards
    /// the earlier parts wrote, are found just before the part is written.
    /// </summary>
    private async Task<Dictionary<(Guid, string), Guid>> BeltCardsAsync(IReadOnlyList<Guid> brandIds, bool writing, CancellationToken cancellationToken)
    {
        if (belts?.Writing != writing)
        {
            belts = new BeltCache(writing);
        }

        if (brandIds.Count == 0)
        {
            return belts.Keys;
        }

        var beltCategories = names!.CategoriesById.Values.Where(c => c.Scheme == CodeScheme.Belt).Select(c => c.Id).ToList();
        var newBrands = brandIds.Where(b => !belts.Brands.Contains(b)).ToList();
        if (newBrands.Count > 0)
        {
            belts.Add(await BeltRowsAsync(db.Products.Where(p => newBrands.Contains(p.BrandId) && beltCategories.Contains(p.CategoryId)), cancellationToken));
            belts.Brands.UnionWith(newBrands);
        }

        if (writing && belts.Brands.Count > newBrands.Count)
        {
            var since = belts.Newest;
            var known = belts.Brands.Except(newBrands).ToList();
            belts.Add(await BeltRowsAsync(
                db.Products.Where(p => known.Contains(p.BrandId) && beltCategories.Contains(p.CategoryId)
                    && (p.CreatedAt >= since || p.UpdatedAt >= since)), cancellationToken));
        }

        return belts.Keys;
    }

    private async Task<List<BeltRow>> BeltRowsAsync(IQueryable<Product> query, CancellationToken cancellationToken)
    {
        var rows = await query.AsNoTracking()
            .Select(p => new { p.Id, p.BrandId, p.Designation, p.CreatedAt, p.UpdatedAt }).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new BeltRow(
            r.Id, r.BrandId, (BeltCodeParser.Parse(r.Designation, beltProfiles!) as ParsedBeltCode)?.CanonicalCode,
            r.UpdatedAt is { } updated && updated > r.CreatedAt ? updated : r.CreatedAt))];
    }

    private sealed record BeltRow(Guid Id, Guid BrandId, string? Key, DateTimeOffset Changed);

    /// <summary>The belt keys of one phase: (brand, canonical code) → card, the brands read, and the newest change seen.</summary>
    private sealed class BeltCache(bool writing)
    {
        private readonly Dictionary<Guid, (Guid, string)> keyById = [];

        public bool Writing { get; } = writing;

        public Dictionary<(Guid, string), Guid> Keys { get; } = [];

        public HashSet<Guid> Brands { get; } = [];

        public DateTimeOffset Newest { get; private set; } = DateTimeOffset.MinValue;

        public void Add(IEnumerable<BeltRow> rows)
        {
            foreach (var row in rows)
            {
                // A card renamed since it was read leaves its old key.
                if (keyById.Remove(row.Id, out var old) && Keys.TryGetValue(old, out var holder) && holder == row.Id)
                {
                    Keys.Remove(old);
                }

                if (row.Key is { } key && Keys.TryAdd((row.BrandId, key), row.Id))
                {
                    keyById[row.Id] = (row.BrandId, key);
                }

                Newest = row.Changed > Newest ? row.Changed : Newest;
            }
        }
    }

    private async Task<Dictionary<string, Guid>> CardsByInternalCodeAsync(IEnumerable<string> codes, CancellationToken cancellationToken)
    {
        var list = codes.Distinct().ToList();
        if (list.Count == 0)
        {
            return [];
        }

        return await db.Products.AsNoTracking().Where(p => list.Contains(p.InternalCode))
            .ToDictionaryAsync(p => p.InternalCode, p => p.Id, StringComparer.Ordinal, cancellationToken);
    }

    /// <summary>S2: the brands the file names that do not exist are opened once, before the first card is written.</summary>
    private async Task OpenBrandsAsync(CancellationToken cancellationToken)
    {
        brandsOpened = true;
        if (newBrands.Count == 0)
        {
            return;
        }

        var keys = newBrands.Keys.ToList();
        var there = await db.Brands.AsNoTracking().Where(b => keys.Contains(b.NameSearchKey)).ToDictionaryAsync(b => b.NameSearchKey, b => b.Id, cancellationToken);
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        foreach (var (key, (name, id)) in newBrands.ToList())
        {
            if (there.TryGetValue(key, out var existing))
            {
                newBrands[key] = (name, existing);
                continue;
            }

            db.Brands.Add(new Brand { Id = id, CompanyId = companyId, Name = name, IsActive = true });
        }

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        names = await CatalogNames.LoadAsync(db, cancellationToken);
    }

    public static SaveProductRequest RequestOf(Product p) => new(
        p.CategoryId, p.BaseCodeId, p.BrandId, p.Designation, p.Name, p.UnitId, p.TrackingType, p.PreferredSupplierId, p.ListPrice, p.Currency,
        p.Note, p.IsActive, [.. p.Barcodes.Select(b => b.Barcode)], [.. p.AltCodes.Select(a => new AltCode(a.Code, a.Kind))],
        [.. p.Units.Select(u => new ProductUnit(u.UnitId, u.Factor))], [.. p.LocationLevels.Select(l => new LocationLevel(l.BranchId, l.Min, l.Max))]);

    private static bool Same(SaveProductRequest a, SaveProductRequest b) =>
        a.CategoryId == b.CategoryId && a.BrandId == b.BrandId && a.Designation == b.Designation && (a.Name ?? a.Designation) == (b.Name ?? b.Designation)
        && a.UnitId == b.UnitId && a.TrackingType == b.TrackingType && a.PreferredSupplierId == b.PreferredSupplierId && a.ListPrice == b.ListPrice
        && a.Currency == b.Currency && (a.Note ?? string.Empty) == (b.Note ?? string.Empty) && a.IsActive == b.IsActive
        && (a.Barcodes ?? []).Count == (b.Barcodes ?? []).Count && (a.AltCodes ?? []).Count == (b.AltCodes ?? []).Count;

    private static string ColumnOf(string? field) => field switch
    {
        "brandId" => BrandColumn,
        "categoryId" => CategoryColumn,
        "name" => NameColumn,
        "unitId" or "units" => UnitColumn,
        "trackingType" => TrackingColumn,
        "barcodes" => BarcodesColumn,
        "altCodes" => AltCodesColumn,
        "preferredSupplierId" => SupplierColumn,
        "listPrice" => PriceColumn,
        "currency" => CurrencyColumn,
        "note" => NoteColumn,
        _ => DesignationColumn,
    };

    private static string List(IEnumerable<string> items)
    {
        var all = items.ToList();
        return all.Count <= 20 ? string.Join(", ", all) : string.Join(", ", all.Take(20)) + $" ve {all.Count - 20} tane daha";
    }
}
