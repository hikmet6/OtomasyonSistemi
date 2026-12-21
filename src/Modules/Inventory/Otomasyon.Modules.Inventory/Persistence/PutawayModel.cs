using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Putaway;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the putaway lists (T2-02), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class PutawayModel
{
    /// <summary>One list code per company.</summary>
    public const string CodeIndex = "IX_PutawayLists_CompanyId_Code";

    /// <summary>The list code numbers (<c>RL-000001</c>).</summary>
    public const string CodeSequence = "PutawayCodes";

    /// <summary>One line per product and condition in a list.</summary>
    public const string LineKeyIndex = "IX_PutawayListLines_ListId_ProductId_ConditionId";

    /// <summary>The batches a document brought (Raflandı and the lists opened for a goods receipt, K2 and K7).</summary>
    public const string BatchSourceIndex = "IX_Batches_SourceDocument";

    public static void Configure(ModelBuilder builder)
    {
        builder.HasSequence<long>(CodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<PutawayList>(list =>
        {
            list.ToTable("PutawayLists");
            list.HasKey(l => l.Id);
            list.Property(l => l.Id).ValueGeneratedNever();
            list.Property(l => l.Code).HasMaxLength(PutawayRules.CodeLength).IsRequired();
            list.Property(l => l.SourceDocumentKind).HasConversion<byte>();
            list.Property(l => l.Note).HasMaxLength(PutawayRules.NoteLength);
            list.Property(l => l.CloseKind).HasConversion<byte>();
            list.Property(l => l.CloseReason).HasMaxLength(PutawayRules.ReasonLength);
            list.Property(l => l.RowVersion).IsRowVersion();
            list.HasIndex(l => new { l.CompanyId, l.Code }).IsUnique().HasDatabaseName(CodeIndex);
            list.HasIndex(l => new { l.BranchId, l.ClosedAt });
            list.HasIndex(l => new { l.SourceDocumentKind, l.SourceDocumentId }).HasFilter("[SourceDocumentKind] <> 0");
        });

        builder.Entity<PutawayListLine>(line =>
        {
            line.ToTable("PutawayListLines");
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.PlannedQuantity).HasPrecision(18, 3);
            line.HasOne<PutawayList>().WithMany().HasForeignKey(l => l.ListId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<StorageCondition>().WithMany().HasForeignKey(l => l.ConditionId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<Bin>().WithMany().HasForeignKey(l => l.SuggestedBinId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(l => new { l.ListId, l.ProductId, l.ConditionId }).IsUnique().HasDatabaseName(LineKeyIndex);
            line.HasIndex(l => l.ProductId);
            line.ToTable(t => t.HasCheckConstraint("CK_PutawayListLines_Quantity", "[PlannedQuantity] > 0"));
        });

        // Batches by the document they came with: a goods receipt's goods in Gelenler, without scanning every batch.
        builder.Entity<Batch>().HasIndex(b => new { b.SourceDocumentKind, b.SourceDocumentId })
            .HasFilter("[SourceDocumentKind] <> 0").HasDatabaseName(BatchSourceIndex);
    }

    /// <summary>The next list number (<c>RL-000001</c>), like the other codes.</summary>
    public static async Task<string> NextPutawayCodeAsync(this InventoryDbContext db, CancellationToken cancellationToken) =>
        PutawayRules.CodeFor(await db.NextValueAsync(CodeSequence, cancellationToken));

    extension(InventoryDbContext db)
    {
        public DbSet<PutawayList> PutawayLists => db.Set<PutawayList>();

        public DbSet<PutawayListLine> PutawayListLines => db.Set<PutawayListLine>();
    }
}
