using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>Cards as rows of an equivalence list.</summary>
internal static class EquivalentRows
{
    public static async Task<List<EquivalentProduct>> QueryAsync(IQueryable<Product> products, string? reason, int take, CancellationToken cancellationToken) =>
        await products.AsNoTracking()
            .OrderBy(p => p.InternalCode)
            .Take(take)
            .Select(p => new EquivalentProduct(p.Id, p.InternalCode, p.Designation, p.BrandId, p.Name, p.IsActive, reason))
            .ToListAsync(cancellationToken);
}

/// <summary>
/// What the engine answers about cards: a card's equivalents (Eşdeğerler panel), the Tanımsız Ekler queue and the
/// live preview of a full code.
/// </summary>
internal static class EquivalenceQueryEndpoints
{
    /// <summary>The most rows one list of a card's equivalents returns.</summary>
    public const int MaxEquivalents = CatalogLists.Equivalents;

    private const int MaxExamples = 5;

    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(CatalogPermissions.EquivalenceView);
        api.MapGet("/products/{id:guid}/equivalents", EquivalentsAsync).RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsView));
        api.MapGet("/affixes/undefined", UndefinedAsync).RequireAuthorization(view);
        api.MapGet("/equivalence/parse", ParseAsync).RequireAuthorization(view);
    }

    /// <summary>
    /// Exact: the same key under the same root, parsed, plus Eşdeğer exceptions, minus Değil ones. Conditional: a key
    /// one or two class relations or Koşullu base-code pairs away, plus Koşullu exceptions, minus the exact ones and
    /// Değil ones. Of a card read two ways both come per reading, beside the exceptions no reading lists. Group: the
    /// other members of the card's group, minus Değil ones; they are in no other list. A card that is not parsed matches only by
    /// exception and group.
    /// </summary>
    private static async Task<IResult> EquivalentsAsync(Guid id, CatalogDbContext db, EquivalenceSnapshots snapshots, CancellationToken cancellationToken)
    {
        var card = await db.Products.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new { p.EquivalenceKey, p.ParseStatus, p.EquivalenceRootCategoryId, p.EquivalenceGroupId, p.Designation, p.CategoryId, p.BrandId })
            .SingleOrDefaultAsync(cancellationToken);
        if (card is null)
        {
            return Results.NotFound();
        }

        var pairs = await db.EquivalenceOverrides.AsNoTracking()
            .Where(o => o.ProductAId == id || o.ProductBId == id)
            .Select(o => new { Other = o.ProductAId == id ? o.ProductBId : o.ProductAId, o.Kind })
            .ToListAsync(cancellationToken);
        var not = pairs.Where(p => p.Kind == EquivalenceOverrideKind.NotEquivalent).Select(p => p.Other).ToList();

        var group = new List<EquivalentProduct>();
        if (card.EquivalenceGroupId is { } groupId)
        {
            var name = await db.EquivalenceGroups.AsNoTracking().Where(g => g.Id == groupId).Select(g => g.Name).SingleAsync(cancellationToken);
            group = await EquivalentRows.QueryAsync(
                db.Products.Where(p => p.EquivalenceGroupId == groupId && p.Id != id && !not.Contains(p.Id)), $"Grup: {name}", MaxEquivalents, cancellationToken);
        }

        // The group comes before the exceptions and the keys, as in the search: a member stands under it alone.
        var grouped = group.Select(e => e.Id).ToHashSet();
        var equivalentByHand = pairs.Where(p => p.Kind == EquivalenceOverrideKind.Equivalent && !grouped.Contains(p.Other)).Select(p => p.Other).ToList();
        var conditionalByHand = pairs.Where(p => p.Kind == EquivalenceOverrideKind.Conditional && !grouped.Contains(p.Other)).Select(p => p.Other).ToList();
        List<Guid> notKeyed = [.. not, .. grouped, .. equivalentByHand];

        var exact = new List<EquivalentProduct>();
        var conditional = new List<EquivalentProduct>();
        List<EquivalentReading>? readings = null;
        if (card is { ParseStatus: ParseStatus.Parsed, EquivalenceKey: { } key, EquivalenceRootCategoryId: { } root })
        {
            var dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
            var (sameKey, nearKey) = await KeyedAsync(
                db, id, root, key, dictionary, notKeyed, [.. notKeyed, .. conditionalByHand], cancellationToken);
            exact.AddRange(sameKey);
            conditional.AddRange(nearKey);
        }
        else if (card is { ParseStatus: ParseStatus.Ambiguous })
        {
            // A full code read two ways (6082RS): the equivalents of each reading, each a group of its own (issue 08).
            var dictionary = await snapshots.GetAsync(db, card.CategoryId, card.BrandId, cancellationToken);
            var parse = DesignationParser.ParseReadings(card.Designation, card.CategoryId, card.BrandId, dictionary);
            if (parse is { Readings: { } cuts, RootCategoryId: { } readRoot })
            {
                readings = [];
                foreach (var cut in cuts)
                {
                    var (sameKey, nearKey) = cut is { Status: ParseStatus.Parsed, Key: { } cutKey }
                        ? await KeyedAsync(db, id, readRoot, cutKey, dictionary, notKeyed, notKeyed, cancellationToken)
                        : ([], []);
                    readings.Add(new EquivalentReading(cut.Label, cut.Key, sameKey, nearKey));
                }
            }
        }

        exact.InsertRange(0, await EquivalentRows.QueryAsync(db.Products.Where(p => equivalentByHand.Contains(p.Id)), "Kart istisnası", MaxEquivalents, cancellationToken));
        // A Koşullu card with the same key is one of the exact ones already, or stands under a reading, as in the search.
        var listed = exact.Take(MaxEquivalents).Concat((readings ?? []).SelectMany(r => r.Exact.Concat(r.Conditional))).Select(e => e.Id);
        var conditionalExceptions = conditionalByHand.Except(not).Except(listed).ToList();
        conditional.InsertRange(0, await EquivalentRows.QueryAsync(
            db.Products.Where(p => conditionalExceptions.Contains(p.Id)), "Kart istisnası", MaxEquivalents, cancellationToken));

        return Results.Ok(new ProductEquivalents(
            card.EquivalenceKey, card.ParseStatus, [.. exact.Take(MaxEquivalents)], [.. conditional.Take(MaxEquivalents)], group, readings));
    }

    /// <summary>The parsed cards of a key under a root, and those of its conditional keys with the reason of each.</summary>
    private static async Task<(List<EquivalentProduct> Exact, List<EquivalentProduct> Conditional)> KeyedAsync(
        CatalogDbContext db,
        Guid id,
        Guid root,
        string key,
        EquivalenceDictionary dictionary,
        List<Guid> notExact,
        List<Guid> notConditional,
        CancellationToken cancellationToken)
    {
        var exact = await EquivalentRows.QueryAsync(
            db.Products.Where(p => p.Id != id && p.ParseStatus == ParseStatus.Parsed && p.EquivalenceRootCategoryId == root && p.EquivalenceKey == key
                && !notExact.Contains(p.Id)),
            "Aynı anahtar",
            MaxEquivalents,
            cancellationToken);

        var conditional = new List<EquivalentProduct>();
        var keys = ConditionalKeys.For(key, dictionary.ClassRelations, dictionary.ConditionalAliasesUnder(root));
        if (keys.Count > 0)
        {
            var reasons = keys.GroupBy(k => k.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Reason, StringComparer.Ordinal);
            var wanted = reasons.Keys.ToList();
            var found = await db.Products.AsNoTracking()
                .Where(p => p.Id != id && p.ParseStatus == ParseStatus.Parsed && p.EquivalenceRootCategoryId == root && wanted.Contains(p.EquivalenceKey!)
                    && !notConditional.Contains(p.Id))
                .OrderBy(p => p.InternalCode)
                .Take(MaxEquivalents)
                .Select(p => new { Row = new EquivalentProduct(p.Id, p.InternalCode, p.Designation, p.BrandId, p.Name, p.IsActive, null), p.EquivalenceKey })
                .ToListAsync(cancellationToken);
            conditional.AddRange(found.Select(f => f.Row with { Reason = reasons[f.EquivalenceKey!] }));
        }

        return (exact, conditional);
    }

    /// <summary>
    /// The Tanımsız Ekler queue: affixes no dictionary entry matched, once per root category, position and text, the
    /// most common first, with up to five example full codes and the brands that write them.
    /// </summary>
    private static async Task<IResult> UndefinedAsync(Guid? rootCategoryId, string? q, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await UndefinedRowsAsync(rootCategoryId, q, db, EquivalenceRules.ListCount, cancellationToken));

    internal static async Task<List<UndefinedAffix>> UndefinedRowsAsync(Guid? rootCategoryId, string? q, CatalogDbContext db, int limit, CancellationToken cancellationToken)
    {
        var rows = db.ProductAffixes.AsNoTracking().Where(a => a.AffixDefinitionId == null)
            .Join(db.Products, a => a.ProductId, p => p.Id, (a, p) => new { a.Token, a.Position, p.EquivalenceRootCategoryId, p.Id, p.Designation, p.BrandId, p.CategoryId });
        if (rootCategoryId is { } root)
        {
            rows = rows.Where(r => r.EquivalenceRootCategoryId == root);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var token = CodeNormalizer.Normalize(q);
            rows = rows.Where(r => r.Token.Contains(token));
        }

        var list = await rows.ToListAsync(cancellationToken);
        var brands = await db.Brands.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        var categoryIds = list.Where(r => r.EquivalenceRootCategoryId is not null).Select(r => r.EquivalenceRootCategoryId!.Value)
            .Concat(list.Select(r => r.CategoryId)).Distinct().ToList();
        var names = await db.Categories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var queue = list
            .GroupBy(r => (r.EquivalenceRootCategoryId, r.Position, r.Token))
            .Select(g =>
            {
                var cards = g.DistinctBy(r => r.Id).ToList();
                // The cards' own category when they share one: "Sözlüğe ekle" fills it in rather than the root (fix-round N4).
                Guid? shared = cards.Select(c => c.CategoryId).Distinct().Count() == 1 ? cards[0].CategoryId : null;
                return new UndefinedAffix(
                    g.Key.Token,
                    g.Key.Position,
                    g.Key.EquivalenceRootCategoryId,
                    g.Key.EquivalenceRootCategoryId is { } r ? names.GetValueOrDefault(r) : null,
                    cards.Count,
                    [.. cards.Select(c => c.Designation).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(MaxExamples)],
                    [.. cards.Select(c => brands.GetValueOrDefault(c.BrandId, string.Empty)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                    shared,
                    shared is { } own ? names.GetValueOrDefault(own) : null);
            })
            .OrderByDescending(u => u.CardCount)
            .ThenBy(u => u.Token, StringComparer.Ordinal)
            .Take(limit)
            .ToList();
        return queue;
    }

    /// <summary>Reads a full code as a card of this category and brand would be read, without saving anything.</summary>
    private static async Task<IResult> ParseAsync(
        Guid? categoryId, Guid? brandId, string? designation, CatalogDbContext db, EquivalenceSnapshots snapshots, CancellationToken cancellationToken)
    {
        if (categoryId is not { } category || !await db.Categories.AnyAsync(c => c.Id == category, cancellationToken))
        {
            return ApiProblems.Validation("categoryId", "Kategori bulunamadı.");
        }

        if (string.IsNullOrWhiteSpace(designation))
        {
            return ApiProblems.Validation("designation", "Tam kod gerekli.");
        }

        var dictionary = await snapshots.GetAsync(db, category, brandId, cancellationToken);
        var parse = DesignationParser.ParseReadings(designation, category, brandId, dictionary);
        return Results.Ok(new DesignationPreview(
            parse.Status,
            parse.BeltCode ?? parse.BaseCode,
            parse.CanonicalBase,
            parse.Key,
            Affixes(parse.Affixes),
            parse.Reason,
            parse.BaseCodeDerivable ? parse.BaseCode : null,
            parse.Readings is { } readings
                ? [.. readings.Select(r => new ReadingPreview(r.Label, r.BaseCode, r.CanonicalBase, r.Key, Affixes(r.Affixes), r.Status))]
                : null));
    }

    private static List<ProductAffixInfo> Affixes(IEnumerable<ParsedAffix> affixes) =>
        [.. affixes.Select(a => new ProductAffixInfo(a.Token, a.Position, a.Entry is not null, a.Entry?.Classes ?? [], a.Entry?.Effect))];
}
