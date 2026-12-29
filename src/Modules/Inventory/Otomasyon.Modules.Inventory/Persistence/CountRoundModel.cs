using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the full counts (T2-10), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class CountRoundModel
{
    public const string PrimaryKey = "PK_CountRounds";

    /// <summary>One code per company.</summary>
    public const string CodeIndex = "IX_CountRounds_CompanyId_Code";

    /// <summary>A location has one open full count at a time (K7).</summary>
    public const string OpenBranchIndex = "IX_CountRounds_OpenBranch";

    /// <summary>The code numbers (<c>TS-000001</c>).</summary>
    public const string CodeSequence = "CountRoundCodes";

    public static void Configure(ModelBuilder builder)
    {
        builder.HasSequence<long>(CodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<CountRound>(round =>
        {
            round.ToTable("CountRounds");
            round.HasKey(r => r.Id).HasName(PrimaryKey);
            round.Property(r => r.Id).ValueGeneratedNever();
            round.Property(r => r.Code).HasMaxLength(CountRules.CodeLength).IsRequired();
            round.Property(r => r.Note).HasMaxLength(CountRoundLimits.NoteLength);
            round.HasIndex(r => new { r.CompanyId, r.Code }).IsUnique().HasDatabaseName(CodeIndex);
            round.HasIndex(r => new { r.BranchId, r.CreatedAt });
            round.HasIndex(r => r.BranchId, OpenBranchIndex).IsUnique().HasFilter("[ClosedAt] IS NULL");
        });

        builder.Entity<CountRoundShelf>(shelf =>
        {
            shelf.ToTable("CountRoundShelves");
            shelf.HasKey(s => new { s.RoundId, s.BinId });
            shelf.Property(s => s.BinCode).HasMaxLength(BinRules.CodeLength).IsRequired();
            shelf.HasOne<CountRound>().WithMany().HasForeignKey(s => s.RoundId).OnDelete(DeleteBehavior.Cascade);
            shelf.HasOne<CountSession>().WithMany().HasForeignKey(s => s.CountId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>The next number (<c>TS-000001</c>). An attempt that fails after it leaves a gap: it is no legal document.</summary>
    public static async Task<string> NextCountRoundCodeAsync(this InventoryDbContext db, CancellationToken cancellationToken) =>
        CountRoundRules.CodeFor(await db.NextValueAsync(CodeSequence, cancellationToken));

    extension(InventoryDbContext db)
    {
        public DbSet<CountRound> CountRounds => db.Set<CountRound>();

        public DbSet<CountRoundShelf> CountRoundShelves => db.Set<CountRoundShelf>();
    }
}
