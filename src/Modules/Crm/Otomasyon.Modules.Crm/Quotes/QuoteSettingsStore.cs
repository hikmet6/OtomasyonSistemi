using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>What became of a save: the settings as they stand now, or why not.</summary>
internal sealed record QuoteSettingsOutcome(QuoteSettingsInfo? Settings, CrmProblem? Problem = null, bool Stale = false);

/// <summary>The one row of the quote settings. Written at the start of a new installation; afterwards only Teklif Ayarları writes it.</summary>
internal sealed class QuoteSettingsStore(CrmDbContext db, ICompanyDirectory company, IUserDirectory users)
{
    public const string StaleMessage = "Teklif ayarları siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private const int ValidityDays = 15;
    private const decimal VatRate = 20m;
    private const string GeneralTerms = "Fiyatlarımıza KDV dahil değildir. Dövizli tutarlar fatura günündeki kurla hesaplanır.";

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        if (!await db.QuoteSettings.AnyAsync(s => s.CompanyId == companyId, cancellationToken))
        {
            db.QuoteSettings.Add(new QuoteSettings { CompanyId = companyId, ValidityDays = ValidityDays, VatRate = VatRate, GeneralTerms = GeneralTerms });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<QuoteSettingsInfo> ReadAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var row = await db.QuoteSettings.AsNoTracking().SingleAsync(s => s.CompanyId == companyId, cancellationToken);
        var by = row.UpdatedBy is { } id ? (await users.FindManyAsync([id], cancellationToken)).GetValueOrDefault(id)?.FullName : null;
        return new(row.ValidityDays, row.VatRate, row.PaymentTerms, row.DeliveryTerms, row.GeneralTerms, row.BankDetails, row.UpdatedAt, by, row.RowVersion);
    }

    public async Task<QuoteSettingsOutcome> SaveAsync(SaveQuoteSettingsRequest request, CancellationToken cancellationToken)
    {
        var (clean, problem) = QuoteSettingsRules.Check(request);
        if (clean is null)
        {
            return new(null, problem);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var row = await db.QuoteSettings.SingleAsync(s => s.CompanyId == companyId, cancellationToken);
        if (RowVersions.IsStale(clean.RowVersion, row.RowVersion))
        {
            return new(null, Stale: true);
        }

        (row.ValidityDays, row.VatRate, row.PaymentTerms, row.DeliveryTerms) = (clean.ValidityDays, clean.VatRate, clean.PaymentTerms, clean.DeliveryTerms);
        (row.GeneralTerms, row.BankDetails) = (clean.GeneralTerms, clean.BankDetails);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(null, Stale: true);
        }

        return new(await ReadAsync(cancellationToken));
    }

    public async Task<QuoteDefaults> DefaultsAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        return await db.QuoteSettings.AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .Select(s => new QuoteDefaults(s.ValidityDays, s.VatRate, s.PaymentTerms, s.DeliveryTerms))
            .SingleAsync(cancellationToken);
    }
}
