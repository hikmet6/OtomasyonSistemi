using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>
/// How an import finds a card by its natural key (Marka, Tam kod), shared by the Ürün kartları template (issue 13) and the
/// opening cards of issue 14. Brands, categories and units are read once (<see cref="CatalogNames"/>); a brand the file
/// names that does not exist gets an id now and is opened once before the first card is written (S2). In a belt category
/// the full code is read as a belt code, so <c>SPC 5300 Lw</c> and <c>SPC5300</c> are one card. One instance per import
/// (transient): it keeps the import's new brands and belt keys.
/// </summary>
internal sealed class CardLookup(CatalogDbContext db, BeltProfileSource profiles, ICompanyDirectory company)
{
    private CatalogNames? names;
    private IReadOnlyList<BeltProfileInfo>? beltProfiles;
    private BeltCache? belts;

    /// <summary>Brands the file names that do not exist: folded name → (name as first written, the id the cards use).</summary>
    private readonly Dictionary<string, (string Name, Guid Id)> newBrands = new(StringComparer.Ordinal);

    /// <summary>The names read by <see cref="LoadAsync"/> (again after <see cref="OpenBrandsAsync"/>).</summary>
    public CatalogNames Names => names ?? throw new InvalidOperationException("CardLookup.LoadAsync was not called.");

    /// <summary>The brands the file names that do not exist yet, as first written, with the ids their cards use.</summary>
    public IReadOnlyCollection<(string Name, Guid Id)> NewBrands => newBrands.Values;

    /// <summary>The ids <see cref="NewBrands"/> carry: the writer accepts them as brands about to be opened.</summary>
    public IReadOnlySet<Guid> NewBrandIds => newBrands.Values.Select(b => b.Id).ToHashSet();

    /// <summary>Whether <see cref="OpenBrandsAsync"/> ran.</summary>
    public bool BrandsOpened { get; private set; }

    /// <summary>Reads the names and the belt profiles once.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        names ??= await CatalogNames.LoadAsync(db, cancellationToken);
        beltProfiles ??= await profiles.GetAsync(cancellationToken);
    }

    /// <summary>The brand written: found, new (S2: an id now, opened at the write) or refused with the reason.</summary>
    public (Guid? Id, string? Problem) Brand(string text)
    {
        var (brand, problem) = Names.Brand(text);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (brand is not null)
        {
            return (brand.Id, null);
        }

        var name = DefinitionRules.Text(text, DefinitionRules.NameLength);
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
    public (string Key, string? Belt) KeyDesignation(string designation, string category)
    {
        var normalized = CodeNormalizer.Normalize(designation);
        if (category.Length > 0 && Names.Category(category).Category is { Scheme: CodeScheme.Belt }
            && BeltCode(designation) is { } belt)
        {
            return (normalized, belt);
        }

        return (normalized, null);
    }

    /// <summary>The belt code a full code is read as (SPC 5300 Lw = SPC5300), or null when it is not one.</summary>
    public string? BeltCode(string designation) => (BeltCodeParser.Parse(designation, beltProfiles!) as ParsedBeltCode)?.CanonicalCode;

    /// <summary>
    /// The belt-category cards of these brands by (brand, belt canonical code). Each brand's cards are read and parsed once
    /// per phase, not once per part (issue 13 fix round, engine M-6). While writing, each part first reads again only the
    /// belt cards created or changed since the newest one seen, so a card opened on the screen meanwhile, and the cards
    /// the earlier parts wrote, are found just before the part is written.
    /// </summary>
    public async Task<Dictionary<(Guid, string), Guid>> BeltCardsAsync(IReadOnlyList<Guid> brandIds, bool writing, CancellationToken cancellationToken)
    {
        if (belts?.Writing != writing)
        {
            belts = new BeltCache(writing);
        }

        if (brandIds.Count == 0)
        {
            return belts.Keys;
        }

        var beltCategories = Names.CategoriesById.Values.Where(c => c.Scheme == CodeScheme.Belt).Select(c => c.Id).ToList();
        var unread = brandIds.Where(b => !belts.Brands.Contains(b)).ToList();
        if (unread.Count > 0)
        {
            belts.Add(await BeltRowsAsync(db.Products.Where(p => unread.Contains(p.BrandId) && beltCategories.Contains(p.CategoryId)), cancellationToken));
            belts.Brands.UnionWith(unread);
        }

        if (writing && belts.Brands.Count > unread.Count)
        {
            var since = belts.Newest;
            var known = belts.Brands.Except(unread).ToList();
            belts.Add(await BeltRowsAsync(
                db.Products.Where(p => known.Contains(p.BrandId) && beltCategories.Contains(p.CategoryId)
                    && (p.CreatedAt >= since || p.UpdatedAt >= since)), cancellationToken));
        }

        return belts.Keys;
    }

    /// <summary>S2: the brands the file names that do not exist are opened once, before the first card is written.</summary>
    public async Task OpenBrandsAsync(CancellationToken cancellationToken)
    {
        BrandsOpened = true;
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

    private async Task<List<BeltRow>> BeltRowsAsync(IQueryable<Product> query, CancellationToken cancellationToken)
    {
        var rows = await query.AsNoTracking()
            .Select(p => new { p.Id, p.BrandId, p.Designation, p.CreatedAt, p.UpdatedAt }).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new BeltRow(
            r.Id, r.BrandId, BeltCode(r.Designation),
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
}
