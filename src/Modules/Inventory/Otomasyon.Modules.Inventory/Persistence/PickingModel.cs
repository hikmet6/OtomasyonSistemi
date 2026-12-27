using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Picking;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the pick lists (T2-04), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class PickingModel
{
    /// <summary>One list code per company.</summary>
    public const string CodeIndex = "IX_PickLists_CompanyId_Code";

    /// <summary>One open list per source document (K1): the same goods are never planned twice.</summary>
    public const string OpenSourceIndex = "IX_PickLists_OpenSource";

    public const string PrimaryKey = "PK_PickLists";

    /// <summary>The list code numbers (<c>TL-000001</c>).</summary>
    public const string CodeSequence = "PickListCodes";

    /// <summary>A movement picks a line once.</summary>
    public const string PickKeyIndex = "IX_PickListPicks_LineId_MovementId";

    public static void Configure(ModelBuilder builder)
    {
        builder.HasSequence<long>(CodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<PickList>(list =>
        {
            list.ToTable("PickLists");
            list.HasKey(l => l.Id).HasName(PrimaryKey);
            list.Property(l => l.Id).ValueGeneratedNever();
            list.Property(l => l.Code).HasMaxLength(PickRules.CodeLength).IsRequired();
            list.Property(l => l.SourceDocumentKind).HasConversion<byte>();
            list.Property(l => l.Note).HasMaxLength(PickRules.NoteLength);
            list.Property(l => l.CloseKind).HasConversion<byte>();
            list.Property(l => l.CloseReason).HasMaxLength(PickRules.ReasonLength);
            list.Property(l => l.RowVersion).IsRowVersion();
            list.HasIndex(l => new { l.CompanyId, l.Code }).IsUnique().HasDatabaseName(CodeIndex);
            list.HasIndex(l => new { l.SourceDocumentKind, l.SourceDocumentId }).IsUnique().HasFilter("[ClosedAt] IS NULL").HasDatabaseName(OpenSourceIndex);
            list.HasIndex(l => l.SourceDocumentId);
            list.HasIndex(l => new { l.BranchId, l.ClosedAt });
        });

        builder.Entity<PickListLine>(line =>
        {
            line.ToTable("PickListLines", t => t.HasCheckConstraint("CK_PickListLines_Quantity", "[PlannedQuantity] > 0"));
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.PlannedQuantity).HasPrecision(18, 3);
            line.HasOne<PickList>().WithMany().HasForeignKey(l => l.ListId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<StorageCondition>().WithMany().HasForeignKey(l => l.ConditionId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<Batch>().WithMany().HasForeignKey(l => l.BatchId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<Bin>().WithMany().HasForeignKey(l => l.SuggestedBinId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(l => new { l.ListId, l.LineNo }).IsUnique();
            line.HasIndex(l => l.ProductId);
        });

        builder.Entity<PickListPick>(pick =>
        {
            pick.ToTable("PickListPicks", t => t.HasCheckConstraint("CK_PickListPicks_Quantity", "[Quantity] > 0"));
            pick.HasKey(p => p.Id);
            pick.Property(p => p.Id).ValueGeneratedNever();
            pick.Property(p => p.Quantity).HasPrecision(18, 3);
            pick.HasOne<PickList>().WithMany().HasForeignKey(p => p.ListId).OnDelete(DeleteBehavior.Restrict);
            pick.HasOne<PickListLine>().WithMany().HasForeignKey(p => p.LineId).OnDelete(DeleteBehavior.Restrict);
            // No foreign key to the movement: the row is written in the document step, before the movement (T2-03, K2).
            pick.HasIndex(p => new { p.LineId, p.MovementId }).IsUnique().HasDatabaseName(PickKeyIndex);
            pick.HasIndex(p => p.MovementId);
        });
    }

    /// <summary>The next list number (<c>TL-000001</c>), like the other codes.</summary>
    public static async Task<string> NextPickListCodeAsync(this InventoryDbContext db, CancellationToken cancellationToken) =>
        PickRules.CodeFor(await db.NextValueAsync(CodeSequence, cancellationToken));

    extension(InventoryDbContext db)
    {
        public DbSet<PickList> PickLists => db.Set<PickList>();

        public DbSet<PickListLine> PickListLines => db.Set<PickListLine>();

        public DbSet<PickListPick> PickListPicks => db.Set<PickListPick>();
    }
}
