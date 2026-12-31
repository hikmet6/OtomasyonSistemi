using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Organization.Persistence;

internal sealed class OrganizationDbContext(DbContextOptions<OrganizationDbContext> options) : DbContext(options)
{
    public const string Schema = "org";

    /// <summary>One entry per form: the same form sent twice at once writes one.</summary>
    public const string RateKeyIndex = "IX_GeneralRates_CompanyId_IdempotencyKey";

    public const string RatesTrigger = "TR_GeneralRates_Immutable";

    public DbSet<Company> Companies => Set<Company>();

    public DbSet<Branch> Branches => Set<Branch>();

    public DbSet<GeneralRate> GeneralRates => Set<GeneralRate>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);

        builder.Entity<Company>(company =>
        {
            company.HasKey(c => c.Id);
            company.Property(c => c.Name).HasMaxLength(200).IsRequired();
        });

        builder.Entity<Branch>(branch =>
        {
            branch.HasKey(b => b.Id);
            branch.Property(b => b.RowVersion).IsRowVersion();
            branch.Property(b => b.Code).HasMaxLength(BranchRules.CodeLength).IsRequired();
            branch.Property(b => b.Name).HasMaxLength(BranchRules.NameLength).IsRequired();
            branch.HasIndex(b => new { b.CompanyId, b.Code }).IsUnique();
            branch.HasOne<Company>().WithMany().HasForeignKey(b => b.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GeneralRate>(rate =>
        {
            rate.ToTable("GeneralRates", t =>
            {
                t.HasTrigger(RatesTrigger);
                t.HasCheckConstraint("CK_GeneralRates_Values", "[Rate] > 0 AND [Currency] <> 'TRY'");
            });
            rate.HasKey(r => r.Id);
            rate.Property(r => r.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired();
            rate.Property(r => r.Rate).HasPrecision(18, 6);
            rate.Property(r => r.IdempotencyKey).HasMaxLength(GeneralRateRules.KeyLength).IsRequired();
            rate.HasOne<Company>().WithMany().HasForeignKey(r => r.CompanyId).OnDelete(DeleteBehavior.Restrict);
            rate.HasIndex(r => new { r.CompanyId, r.IdempotencyKey }).IsUnique().HasDatabaseName(RateKeyIndex);
            rate.HasIndex(r => new { r.CompanyId, r.Currency, r.Id });
        });
    }
}
