using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>The one row of the quote settings. Written at the start of a new installation; never written over afterwards.</summary>
internal sealed class QuoteSettingsStore(CrmDbContext db, ICompanyDirectory company)
{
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

    public async Task<QuoteDefaults> DefaultsAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        return await db.QuoteSettings.AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .Select(s => new QuoteDefaults(s.ValidityDays, s.VatRate, s.PaymentTerms, s.DeliveryTerms))
            .SingleAsync(cancellationToken);
    }
}
