using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the count tasks and the "Bulunamadı" marks (T2-05), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class CountTaskModel
{
    /// <summary>One open task per shelf (K1), whatever races.</summary>
    public const string OpenBinIndex = "IX_CountTasks_OpenBin";

    /// <summary>One live mark per line in a task (K1).</summary>
    public const string LiveMissIndex = "IX_ShelfMisses_LiveLine";

    /// <summary>A key marks once (K3).</summary>
    public const string MissPrimaryKey = "PK_ShelfMisses";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<CountTask>(task =>
        {
            task.ToTable("CountTasks");
            task.HasKey(t => t.Id);
            task.Property(t => t.Id).ValueGeneratedNever();
            task.Property(t => t.CloseKind).HasConversion<byte>();
            task.HasOne<Bin>().WithMany().HasForeignKey(t => t.BinId).OnDelete(DeleteBehavior.Restrict);
            task.HasOne<CountSession>().WithMany().HasForeignKey(t => t.CountId).OnDelete(DeleteBehavior.Restrict);
            task.HasIndex(t => t.BinId).IsUnique().HasFilter("[ClosedAt] IS NULL").HasDatabaseName(OpenBinIndex);
            task.HasIndex(t => new { t.BranchId, t.ClosedAt });
        });

        builder.Entity<ShelfMiss>(miss =>
        {
            miss.ToTable("ShelfMisses", t => t.HasCheckConstraint(
                "CK_ShelfMisses_Quantities", "[MissingQuantity] > 0 AND [PickedQuantity] >= 0 AND [SystemQuantity] > 0"));
            miss.HasKey(m => m.Id).HasName(MissPrimaryKey);
            miss.Property(m => m.Id).ValueGeneratedNever();
            miss.Property(m => m.MissingQuantity).HasPrecision(18, 3);
            miss.Property(m => m.PickedQuantity).HasPrecision(18, 3);
            miss.Property(m => m.SystemQuantity).HasPrecision(18, 3);
            miss.HasOne<CountTask>().WithMany().HasForeignKey(m => m.TaskId).OnDelete(DeleteBehavior.Restrict);
            miss.HasOne<PickList>().WithMany().HasForeignKey(m => m.PickListId).OnDelete(DeleteBehavior.Restrict);
            miss.HasOne<PickListLine>().WithMany().HasForeignKey(m => m.LineId).OnDelete(DeleteBehavior.Restrict);
            miss.HasOne<Bin>().WithMany().HasForeignKey(m => m.BinId).OnDelete(DeleteBehavior.Restrict);
            miss.HasOne<StorageCondition>().WithMany().HasForeignKey(m => m.ConditionId).OnDelete(DeleteBehavior.Restrict);
            miss.HasOne<Batch>().WithMany().HasForeignKey(m => m.BatchId).OnDelete(DeleteBehavior.Restrict);
            miss.HasIndex(m => new { m.TaskId, m.LineId }).IsUnique().HasFilter("[WithdrawnAt] IS NULL").HasDatabaseName(LiveMissIndex);
            miss.HasIndex(m => new { m.CompanyId, m.CreatedAt });
            miss.HasIndex(m => m.LineId);
            miss.HasIndex(m => m.ProductId);
        });
    }

    extension(InventoryDbContext db)
    {
        public DbSet<CountTask> CountTasks => db.Set<CountTask>();

        public DbSet<ShelfMiss> ShelfMisses => db.Set<ShelfMiss>();
    }
}
