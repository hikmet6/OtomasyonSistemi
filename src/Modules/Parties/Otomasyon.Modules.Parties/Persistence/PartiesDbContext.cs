using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Parties.Persistence;

internal sealed class PartiesDbContext(DbContextOptions<PartiesDbContext> options) : DbContext(options)
{
    public const string Schema = "parties";
    public const string CodeSequence = "PartyCodes";

    public DbSet<Party> Parties => Set<Party>();

    /// <summary>The next party number. A database sequence never hands the same number out twice, however many requests race.</summary>
    public async Task<string> NextCodeAsync(CancellationToken cancellationToken)
    {
        // NEXT VALUE FOR cannot sit inside a subquery, which is how SqlQuery composes its text, so it runs as a plain command.
        await Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT NEXT VALUE FOR [{Schema}].[{CodeSequence}]";
            return PartyRules.CodeFor(Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture));
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.HasSequence<int>(CodeSequence, Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<Party>(party =>
        {
            party.ToTable(t => t.HasCheckConstraint("CK_Parties_Candidate", "[IsCandidate] = 0 OR ([IsCustomer] = 0 AND [WasCustomer] = 0)"));
            party.HasKey(p => p.Id);
            party.Property(p => p.RowVersion).IsRowVersion();
            party.Property(p => p.Code).HasMaxLength(20).IsRequired();
            party.Property(p => p.Title).HasMaxLength(PartyRules.TitleLength).IsRequired();
            party.Property(p => p.TitleSearchKey).HasMaxLength(PartyRules.TitleLength).IsRequired();
            party.Property(p => p.IsCandidate).HasDefaultValue(false);
            party.Property(p => p.WasCustomer).HasDefaultValue(false);
            party.Property(p => p.WasSupplier).HasDefaultValue(false);
            party.Property(p => p.TaxNumber).HasMaxLength(TaxNumber.TcknLength);
            party.Property(p => p.TaxOffice).HasMaxLength(PartyRules.TaxOfficeLength);
            party.Property(p => p.Phone).HasMaxLength(PartyRules.PhoneLength);
            party.Property(p => p.Email).HasMaxLength(PartyRules.EmailLength);
            party.Property(p => p.Address).HasMaxLength(PartyRules.AddressLength);
            party.HasIndex(p => new { p.CompanyId, p.Code }).IsUnique();
            party.HasIndex(p => p.Title);
            party.HasIndex(p => p.TitleSearchKey);
        });
    }
}
