using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Modules.Crm.Discounts;

/// <summary>What became of a save: the discounts as they stand now, or why not.</summary>
internal sealed record CustomerDiscountsOutcome(CustomerDiscountsInfo? Discounts, CrmProblem? Problem = null, bool Stale = false);

/// <summary>Reads and writes the discounts of a customer as a whole, and answers what the cards of a quote get.</summary>
internal sealed class CustomerDiscountStore(CrmDbContext db, SnapshotReads<CrmDbContext> snapshot, IProductCatalog catalog, IUserDirectory users)
{
    public const string StaleMessage = "Müşterinin iskontoları siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    /// <summary>The version of discounts nobody has written yet; no row ever has it.</summary>
    private static readonly byte[] unwritten = new byte[8];

    private static readonly StringComparer names = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);

    public async Task<CustomerDiscountsInfo> ReadAsync(Guid partyId, CancellationToken cancellationToken)
    {
        if (await FindAsync(partyId, cancellationToken) is not { } row)
        {
            return new(null, [], null, null, unwritten);
        }

        var brands = await catalog.GetBrandNamesAsync([.. row.Exceptions.Select(r => r.BrandId).OfType<Guid>()], cancellationToken);
        var categories = await catalog.GetCategoriesAsync(cancellationToken);
        var by = (row.UpdatedBy ?? row.CreatedBy) is { } user ? (await users.FindManyAsync([user], cancellationToken)).GetValueOrDefault(user)?.FullName : null;
        return new(
            row.GeneralPercent,
            [
                .. row.Exceptions
                    .Select(r => new CustomerDiscountException(
                        r.BrandId, r.CategoryId, r.BrandId is { } brand ? brands.GetValueOrDefault(brand) : categories.GetValueOrDefault(r.CategoryId!.Value)?.Name, r.Percent))
                    .OrderBy(e => e.BrandId is null).ThenBy(e => e.Name, names).ThenBy(e => e.BrandId ?? e.CategoryId),
            ],
            row.UpdatedAt ?? row.CreatedAt, by, row.RowVersion);
    }

    public async Task<CustomerDiscountsOutcome> SaveAsync(Guid partyId, SaveCustomerDiscountsRequest request, CancellationToken cancellationToken)
    {
        var row = await db.CustomerDiscounts.Include(d => d.Exceptions).SingleOrDefaultAsync(d => d.PartyId == partyId, cancellationToken);
        if (RowVersions.IsStale(request.RowVersion, row?.RowVersion ?? unwritten))
        {
            return new(null, Stale: true);
        }

        if ((DiscountRules.Check(request) ?? await CheckCatalogAsync(request.Exceptions ?? [], cancellationToken)) is { } problem)
        {
            return new(null, problem);
        }

        if (row is null)
        {
            db.CustomerDiscounts.Add(row = new CustomerDiscount { PartyId = partyId });
        }
        else
        {
            // The version guards the exceptions too, so it moves even when only they changed.
            db.Entry(row).State = EntityState.Modified;
        }

        row.GeneralPercent = request.GeneralPercent;
        Replace(row, request.Exceptions ?? []);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(null, Stale: true);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // The first save of this customer was done twice at once and the other one won.
            return new(null, Stale: true);
        }

        return new(await ReadAsync(partyId, cancellationToken));
    }

    /// <summary>What these cards start with on a quote of the customer; a card without a discount is left out. Nothing else of the rules goes out.</summary>
    public async Task<IReadOnlyList<QuoteCardDiscount>> ResolveAsync(Guid partyId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        if (productIds.Count == 0 || await FindAsync(partyId, cancellationToken) is not { } rules)
        {
            return [];
        }

        var cards = await catalog.FindManyAsync([.. productIds.Distinct()], cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. cards.Values.Select(c => c.BrandId).Distinct()], cancellationToken);
        var categories = await catalog.GetCategoriesAsync(cancellationToken);
        return [.. cards.Values.Select(c => DiscountRules.Resolve(rules, c, categories, brands.GetValueOrDefault(c.BrandId))).OfType<QuoteCardDiscount>()];
    }

    /// <summary>One moment of both tables: a save in between would pair the old version with the new exceptions.</summary>
    private Task<CustomerDiscount?> FindAsync(Guid partyId, CancellationToken cancellationToken) => snapshot.ReadAsync(
        () => db.CustomerDiscounts.AsNoTracking().Include(d => d.Exceptions).SingleOrDefaultAsync(d => d.PartyId == partyId, cancellationToken), cancellationToken);

    private void Replace(CustomerDiscount row, IReadOnlyList<SaveCustomerDiscountException> wanted)
    {
        var old = row.Exceptions.ToDictionary(r => (r.BrandId, r.CategoryId));
        foreach (var exception in wanted)
        {
            if (old.Remove((exception.BrandId, exception.CategoryId), out var rule))
            {
                rule.Percent = exception.Percent;
            }
            else
            {
                // Added by hand: with an id of its own the change tracker would take it for a row that is there.
                db.CustomerDiscountExceptions.Add(new CustomerDiscountRule
                {
                    Id = Guid.CreateVersion7(), PartyId = row.PartyId, BrandId = exception.BrandId, CategoryId = exception.CategoryId, Percent = exception.Percent,
                });
            }
        }

        db.CustomerDiscountExceptions.RemoveRange(old.Values);
    }

    private async Task<CrmProblem?> CheckCatalogAsync(IReadOnlyList<SaveCustomerDiscountException> exceptions, CancellationToken cancellationToken)
    {
        var brands = await catalog.GetBrandNamesAsync([.. exceptions.Select(e => e.BrandId).OfType<Guid>()], cancellationToken);
        var categories = await catalog.GetCategoriesAsync(cancellationToken);
        for (var i = 0; i < exceptions.Count; i++)
        {
            if (exceptions[i].BrandId is { } brand && !brands.ContainsKey(brand))
            {
                return new(DiscountRules.Field(i, "brandId"), "Marka bulunamadı.");
            }

            if (exceptions[i].CategoryId is { } category && !categories.ContainsKey(category))
            {
                return new(DiscountRules.Field(i, "categoryId"), "Kategori bulunamadı.");
            }
        }

        return null;
    }
}
