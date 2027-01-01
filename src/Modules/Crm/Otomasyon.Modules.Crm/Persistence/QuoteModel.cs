using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Modules.Crm.Persistence;

/// <summary>The tables of the quotes.</summary>
internal static class QuoteModel
{
    public const string CodeSequence = "QuoteCodes";

    /// <summary>They refuse every change of a sent revision and of its lines, but the card a line is tied to.</summary>
    public const string RevisionTrigger = "TR_QuoteRevisions_Sent";
    public const string LineTrigger = "TR_QuoteLines_Sent";

    /// <summary>It refuses every change of the history.</summary>
    public const string EventTrigger = "TR_QuoteEvents_Immutable";

    /// <summary>It refuses every change of a kept PDF.</summary>
    public const string FileTrigger = "TR_QuoteFiles_Immutable";

    private const int LongText = 2000;

    public static void Build(ModelBuilder builder)
    {
        builder.HasSequence<long>(CodeSequence, CrmDbContext.Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<Quote>(quote =>
        {
            quote.HasKey(q => q.Id);
            quote.Property(q => q.Id).ValueGeneratedNever();
            quote.Property(q => q.RowVersion).IsRowVersion();
            quote.Property(q => q.Code).HasMaxLength(20).IsRequired();
            quote.Property(q => q.PartyTitle).HasMaxLength(200).IsRequired();
            quote.Property(q => q.RequestHash).HasMaxLength(32).IsFixedLength().IsRequired();
            quote.Property(q => q.CloseNote).HasMaxLength(LongText);
            quote.HasIndex(q => new { q.CompanyId, q.Code }).IsUnique();
            quote.HasIndex(q => q.PartyId);
        });

        builder.Entity<QuoteRevision>(revision =>
        {
            revision.ToTable(t => t.HasTrigger(RevisionTrigger));
            revision.HasKey(r => r.Id);
            revision.Property(r => r.Id).ValueGeneratedNever();
            revision.Property(r => r.RowVersion).IsRowVersion();
            revision.Property(r => r.ContactName).HasMaxLength(ContactLimits.FullName);
            revision.Property(r => r.Subject).HasMaxLength(QuoteLimits.Subject);
            revision.Property(r => r.PaymentTerms).HasMaxLength(QuoteLimits.Terms);
            revision.Property(r => r.DeliveryTerms).HasMaxLength(QuoteLimits.Terms);
            revision.Property(r => r.Notes).HasMaxLength(QuoteLimits.Notes);
            revision.Property(r => r.InternalNote).HasMaxLength(QuoteLimits.Notes);
            revision.Property(r => r.InfoRateUsd).HasPrecision(18, QuoteMath.RateDecimals);
            revision.Property(r => r.InfoRateEur).HasPrecision(18, QuoteMath.RateDecimals);
            revision.HasOne<Quote>().WithMany().HasForeignKey(r => r.QuoteId).OnDelete(DeleteBehavior.NoAction);
            revision.HasOne<Contact>().WithMany().HasForeignKey(r => r.ContactId).OnDelete(DeleteBehavior.NoAction);
            revision.HasIndex(r => new { r.QuoteId, r.No }).IsUnique();
            revision.HasIndex(r => r.QuoteId, "IX_QuoteRevisions_OneDraft").IsUnique().HasFilter("[SentAt] IS NULL");
        });

        builder.Entity<QuoteLine>(line =>
        {
            line.ToTable(t => t.HasTrigger(LineTrigger));
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.Code).HasMaxLength(QuoteLimits.Code);
            line.Property(l => l.Description).HasMaxLength(QuoteLimits.Description).IsRequired();
            line.Property(l => l.BrandName).HasMaxLength(QuoteLimits.Name);
            line.Property(l => l.UnitName).HasMaxLength(QuoteLimits.Name).IsRequired();
            line.Property(l => l.Quantity).HasPrecision(18, QuoteMath.QuantityDecimals);
            line.Property(l => l.ListPrice).HasPrecision(18, QuoteMath.PriceDecimals);
            line.Property(l => l.DiscountPercent).HasPrecision(5, QuoteMath.PercentDecimals);
            line.Property(l => l.NetPrice).HasPrecision(18, QuoteMath.PriceDecimals);
            line.Property(l => l.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired();
            line.Property(l => l.VatRate).HasPrecision(5, QuoteMath.PercentDecimals);
            line.Property(l => l.DeliveryNote).HasMaxLength(QuoteLimits.DeliveryNote);
            line.Property(l => l.DiscountSourceText).HasMaxLength(DiscountLimits.SourceText);
            line.HasOne<QuoteRevision>().WithMany().HasForeignKey(l => l.RevisionId).OnDelete(DeleteBehavior.NoAction);
            line.HasOne<QuoteLine>().WithMany().HasForeignKey(l => l.MainLineId).OnDelete(DeleteBehavior.NoAction);
            line.HasIndex(l => new { l.RevisionId, l.LineNo }).IsUnique();
        });

        builder.Entity<QuoteEvent>(entry =>
        {
            entry.ToTable(t => t.HasTrigger(EventTrigger));
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Note).HasMaxLength(LongText);
            entry.Property(e => e.RequestHash).HasMaxLength(32).IsFixedLength();
            entry.HasOne<Quote>().WithMany().HasForeignKey(e => e.QuoteId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<QuoteFile>(file =>
        {
            file.ToTable(t => t.HasTrigger(FileTrigger));
            file.HasKey(f => f.RevisionId);
            file.Property(f => f.RevisionId).ValueGeneratedNever();
            file.Property(f => f.Content).IsRequired();
            file.HasOne<QuoteRevision>().WithOne().HasForeignKey<QuoteFile>(f => f.RevisionId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<QuoteSettings>(settings =>
        {
            settings.HasKey(s => s.CompanyId);
            settings.Property(s => s.CompanyId).ValueGeneratedNever();
            settings.Property(s => s.RowVersion).IsRowVersion();
            settings.Property(s => s.VatRate).HasPrecision(5, QuoteMath.PercentDecimals);
            settings.Property(s => s.PaymentTerms).HasMaxLength(QuoteLimits.Terms);
            settings.Property(s => s.DeliveryTerms).HasMaxLength(QuoteLimits.Terms);
            settings.Property(s => s.GeneralTerms).HasMaxLength(LongText);
            settings.Property(s => s.BankDetails).HasMaxLength(LongText);
        });
    }
}
