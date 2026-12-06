using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Inventory.Persistence;

internal sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public const string Schema = "inventory";

    /// <summary>The unique index on a location's codes; a duplicate code breaks it.</summary>
    public const string BranchCodeIndex = "IX_Bins_BranchId_Code";

    public DbSet<Bin> Bins => Set<Bin>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);

        builder.Entity<Bin>(bin =>
        {
            bin.HasKey(b => b.Id);
            bin.Property(b => b.Code).HasMaxLength(BinRules.CodeLength).IsRequired();
            // A binary collation keeps the database's order the ordinal order NaturalCode builds the key for; the default
            // collation would weigh '-' and '.' differently.
            bin.Property(b => b.SortKey).HasMaxLength(BinRules.SortKeyLength).IsRequired().UseCollation("Latin1_General_100_BIN2");
            bin.Property(b => b.Note).HasMaxLength(BinRules.NoteLength);
            bin.HasIndex(b => new { b.BranchId, b.Code }).IsUnique().HasDatabaseName(BranchCodeIndex);
            bin.HasIndex(b => new { b.BranchId, b.Kind, b.SortKey });
        });
    }
}
