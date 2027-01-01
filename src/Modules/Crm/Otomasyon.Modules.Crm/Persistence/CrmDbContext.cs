using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Modules.Crm.Persistence;

internal sealed class CrmDbContext(DbContextOptions<CrmDbContext> options) : DbContext(options)
{
    public const string Schema = "crm";

    public DbSet<Contact> Contacts => Set<Contact>();

    public DbSet<Activity> Activities => Set<Activity>();

    public DbSet<Quote> Quotes => Set<Quote>();

    public DbSet<QuoteRevision> QuoteRevisions => Set<QuoteRevision>();

    public DbSet<QuoteLine> QuoteLines => Set<QuoteLine>();

    public DbSet<QuoteEvent> QuoteEvents => Set<QuoteEvent>();

    public DbSet<QuoteSettings> QuoteSettings => Set<QuoteSettings>();

    /// <summary>The next quote number. A database sequence never hands the same number out twice, however many requests race.</summary>
    public async Task<long> NextQuoteNumberAsync(CancellationToken cancellationToken)
    {
        // NEXT VALUE FOR cannot sit inside a subquery, which is how SqlQuery composes its text, so it runs as a plain command.
        await Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT NEXT VALUE FOR [{Schema}].[{QuoteModel.CodeSequence}]";
            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// The quote, its row locked until the transaction ends: everything that writes a quote takes this lock first, so two writes come
    /// one after the other. Null when the company has none with this id.
    /// </summary>
    public async Task<Quote?> LockQuoteAsync(Guid id, Guid companyId, CancellationToken cancellationToken)
    {
        await Database.SqlQuery<Guid>($"SELECT [Id] AS [Value] FROM [crm].[Quotes] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {id}").ToListAsync(cancellationToken);
        return await Quotes.SingleOrDefaultAsync(q => q.Id == id && q.CompanyId == companyId, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        QuoteModel.Build(builder);

        builder.Entity<Contact>(contact =>
        {
            contact.HasKey(c => c.Id);
            contact.Property(c => c.Id).ValueGeneratedNever();
            contact.Property(c => c.RowVersion).IsRowVersion();
            contact.Property(c => c.FullName).HasMaxLength(ContactLimits.FullName).IsRequired();
            contact.Property(c => c.Role).HasMaxLength(ContactLimits.Role);
            contact.Property(c => c.Mobile).HasMaxLength(ContactLimits.Phone);
            contact.Property(c => c.Phone).HasMaxLength(ContactLimits.Phone);
            contact.Property(c => c.Email).HasMaxLength(ContactLimits.Email);
            contact.Property(c => c.Note).HasMaxLength(ContactLimits.Note);
            contact.HasIndex(c => c.PartyId);
        });

        builder.Entity<Activity>(activity =>
        {
            activity.HasKey(a => a.Id);
            activity.Property(a => a.Id).ValueGeneratedNever();
            activity.Property(a => a.RowVersion).IsRowVersion();
            activity.Property(a => a.ContactName).HasMaxLength(ContactLimits.FullName);
            activity.Property(a => a.Text).HasMaxLength(ActivityLimits.Text).IsRequired();
            activity.HasOne<Contact>().WithMany().HasForeignKey(a => a.ContactId).OnDelete(DeleteBehavior.NoAction);
            activity.HasIndex(a => new { a.PartyId, a.OccurredAt }).IsDescending(false, true).HasFilter("[DeletedAt] IS NULL");
            activity.HasQueryFilter(a => a.DeletedAt == null);
        });
    }
}
