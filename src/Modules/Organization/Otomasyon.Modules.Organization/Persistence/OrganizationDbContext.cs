using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Organization.Persistence;

internal sealed class OrganizationDbContext(DbContextOptions<OrganizationDbContext> options) : DbContext(options)
{
    public const string Schema = "org";

    public DbSet<Company> Companies => Set<Company>();

    public DbSet<Branch> Branches => Set<Branch>();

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
    }
}
