using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the delivery slips and the sale price corrections (T2-04), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class SaleModel
{
    /// <summary>One slip code per company.</summary>
    public const string NoteCodeIndex = "IX_DeliveryNotes_CompanyId_Code";

    /// <summary>One slip per movement: a repeated or doubled request never writes a second.</summary>
    public const string NoteMovementIndex = "IX_DeliveryNotes_MovementId";

    /// <summary>The slip code numbers (<c>TF-000001</c>).</summary>
    public const string NoteCodeSequence = "DeliveryNoteCodes";

    public const string NotesTrigger = "TR_DeliveryNotes_Immutable";

    /// <summary>One correction per movement, product and sequence: of two writes from the same price one conflicts.</summary>
    public const string PriceSequenceIndex = "IX_SalePriceCorrections_MovementId_ProductId_Sequence";

    public const string PricesTrigger = "TR_SalePriceCorrections_Immutable";

    public static void Configure(ModelBuilder builder)
    {
        builder.HasSequence<long>(NoteCodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<DeliveryNote>(note =>
        {
            note.ToTable("DeliveryNotes", t => t.HasTrigger(NotesTrigger));
            note.HasKey(n => n.Id);
            note.Property(n => n.Id).ValueGeneratedNever();
            note.Property(n => n.Code).HasMaxLength(DeliveryNoteRules.CodeLength).IsRequired();
            note.Property(n => n.ReceivedBy).HasMaxLength(DeliveryNoteRules.ReceivedByLength);
            note.HasOne<CustomerOrder>().WithMany().HasForeignKey(n => n.OrderId).OnDelete(DeleteBehavior.Restrict);
            // No foreign key to the movement: the slip is written in the document step, before the movement.
            note.HasIndex(n => new { n.CompanyId, n.Code }).IsUnique().HasDatabaseName(NoteCodeIndex);
            note.HasIndex(n => n.MovementId).IsUnique().HasDatabaseName(NoteMovementIndex);
            note.HasIndex(n => new { n.PartyId, n.CreatedAt });
            note.HasIndex(n => new { n.BranchId, n.CreatedAt });
        });

        builder.Entity<SalePriceCorrection>(price =>
        {
            price.ToTable("SalePriceCorrections", t =>
            {
                t.HasTrigger(PricesTrigger);
                t.HasCheckConstraint("CK_SalePriceCorrections_Values", "[Sequence] > 0 AND (([RateOnly] = 0 AND [UnitPrice] IS NOT NULL AND [UnitPrice] >= 0) OR ([RateOnly] = 1 AND [UnitPrice] IS NULL)) AND ([EnteredFactor] IS NULL OR [EnteredFactor] > 0)");
            });
            price.HasKey(p => p.Id);
            price.Property(p => p.Id).ValueGeneratedNever();
            price.Property(p => p.UnitPrice).HasPrecision(BasePrice.Precision, BasePrice.Decimals);
            price.Property(p => p.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired();
            price.Property(p => p.Rate).HasPrecision(18, 6);
            price.Property(p => p.RateOnly).HasDefaultValue(false).ValueGeneratedNever();
            price.Property(p => p.PreviousUnitPrice).HasPrecision(BasePrice.Precision, BasePrice.Decimals);
            price.Property(p => p.PreviousCurrency).HasMaxLength(3).IsFixedLength().IsUnicode(false);
            price.Property(p => p.PreviousRate).HasPrecision(18, 6);
            price.Property(p => p.EnteredFactor).HasPrecision(18, 6);
            price.Property(p => p.Note).HasMaxLength(SalePriceRules.NoteLength);
            price.HasOne<StockMovement>().WithMany().HasForeignKey(p => p.MovementId).OnDelete(DeleteBehavior.Restrict);
            price.HasIndex(p => new { p.MovementId, p.ProductId, p.Sequence }).IsUnique().HasDatabaseName(PriceSequenceIndex);
        });
    }

    /// <summary>The next slip number (<c>TF-000001</c>). An attempt that fails leaves a gap: the slip is no legal document.</summary>
    public static async Task<string> NextDeliveryNoteCodeAsync(this InventoryDbContext db, CancellationToken cancellationToken) =>
        DeliveryNoteRules.CodeFor(await db.NextValueAsync(NoteCodeSequence, cancellationToken));

    extension(InventoryDbContext db)
    {
        public DbSet<DeliveryNote> DeliveryNotes => db.Set<DeliveryNote>();

        public DbSet<SalePriceCorrection> SalePriceCorrections => db.Set<SalePriceCorrection>();
    }
}
