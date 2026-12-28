using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the transfers (T2-06), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class TransferModel
{
    /// <summary>One transfer code per company.</summary>
    public const string CodeIndex = "IX_Transfers_CompanyId_Code";

    public const string PrimaryKey = "PK_Transfers";

    /// <summary>The transfers that fetch goods for an order (T2-08), by the order.</summary>
    public const string OrderIndex = "IX_Transfers_OrderId";

    /// <summary>One line per product in a transfer.</summary>
    public const string LineProductIndex = "IX_TransferLines_TransferId_ProductId";

    /// <summary>The transfer code numbers (<c>TR-000001</c>).</summary>
    public const string CodeSequence = "TransferCodes";

    /// <summary>One slip code per company.</summary>
    public const string SlipCodeIndex = "IX_TransferDispatchSlips_CompanyId_Code";

    /// <summary>One slip per movement: a repeated or doubled "Araç çıktı" never writes a second.</summary>
    public const string SlipMovementIndex = "IX_TransferDispatchSlips_MovementId";

    /// <summary>The dispatch slip numbers (<c>SF-000001</c>).</summary>
    public const string SlipCodeSequence = "DispatchSlipCodes";

    public const string SurplusPrimaryKey = "PK_TransferSurpluses";

    public const string SlipsTrigger = "TR_TransferDispatchSlips_Immutable";

    public static void Configure(ModelBuilder builder)
    {
        builder.HasSequence<long>(CodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);
        builder.HasSequence<long>(SlipCodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<Transfer>(transfer =>
        {
            transfer.ToTable("Transfers", t => t.HasCheckConstraint("CK_Transfers_Branches", "[SourceBranchId] <> [TargetBranchId]"));
            transfer.HasKey(t => t.Id).HasName(PrimaryKey);
            transfer.Property(t => t.Id).ValueGeneratedNever();
            transfer.Property(t => t.Code).HasMaxLength(TransferRules.CodeLength).IsRequired();
            transfer.Property(t => t.Status).HasConversion<byte>();
            transfer.Property(t => t.Note).HasMaxLength(TransferLimits.NoteLength);
            transfer.Property(t => t.CancelReason).HasMaxLength(TransferLimits.ReasonLength);
            transfer.Property(t => t.RowVersion).IsRowVersion();
            transfer.HasIndex(t => new { t.CompanyId, t.Code }).IsUnique().HasDatabaseName(CodeIndex);
            transfer.HasIndex(t => new { t.SourceBranchId, t.Status });
            transfer.HasIndex(t => new { t.TargetBranchId, t.Status });
            transfer.HasOne<CustomerOrder>().WithMany().HasForeignKey(t => t.OrderId).OnDelete(DeleteBehavior.Restrict);
            transfer.HasIndex(t => t.OrderId).HasFilter("[OrderId] IS NOT NULL").HasDatabaseName(OrderIndex);
        });

        builder.Entity<TransferLine>(line =>
        {
            line.ToTable("TransferLines", t =>
            {
                t.HasCheckConstraint("CK_TransferLines_Quantity", "[Quantity] > 0");
                t.HasCheckConstraint("CK_TransferLines_Allocated", "[AllocatedQuantity] >= 0 AND [AllocatedQuantity] <= [Quantity]");
            });
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.Quantity).HasPrecision(18, 3);
            line.Property(l => l.AllocatedQuantity).HasPrecision(18, 3);
            line.HasOne<Transfer>().WithMany().HasForeignKey(l => l.TransferId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(l => new { l.TransferId, l.ProductId }).IsUnique().HasDatabaseName(LineProductIndex);
        });

        builder.Entity<TransferDispatchSlip>(slip =>
        {
            slip.ToTable("TransferDispatchSlips", t => t.HasTrigger(SlipsTrigger));
            slip.HasKey(s => s.Id);
            slip.Property(s => s.Id).ValueGeneratedNever();
            slip.Property(s => s.Code).HasMaxLength(TransferRules.CodeLength).IsRequired();
            slip.HasOne<Transfer>().WithMany().HasForeignKey(s => s.TransferId).OnDelete(DeleteBehavior.Restrict);
            slip.HasOne<StockMovement>().WithMany().HasForeignKey(s => s.MovementId).OnDelete(DeleteBehavior.Restrict);
            slip.HasIndex(s => new { s.CompanyId, s.Code }).IsUnique().HasDatabaseName(SlipCodeIndex);
            slip.HasIndex(s => s.MovementId).IsUnique().HasDatabaseName(SlipMovementIndex);
        });

        builder.Entity<TransferSurplus>(surplus =>
        {
            surplus.ToTable("TransferSurpluses", t => t.HasCheckConstraint("CK_TransferSurpluses_Quantity", "[Quantity] > 0"));
            surplus.HasKey(s => s.Id).HasName(SurplusPrimaryKey);
            surplus.Property(s => s.Id).ValueGeneratedNever();
            surplus.Property(s => s.Quantity).HasPrecision(18, 3);
            surplus.Property(s => s.Note).HasMaxLength(TransferLimits.NoteLength);
            surplus.Property(s => s.State).HasConversion<byte>();
            surplus.Property(s => s.ResolveReason).HasMaxLength(TransferLimits.ReasonLength);
            surplus.HasOne<Transfer>().WithMany().HasForeignKey(s => s.TransferId).OnDelete(DeleteBehavior.Restrict);
            surplus.HasOne<StockMovement>().WithMany().HasForeignKey(s => s.MovementId).OnDelete(DeleteBehavior.Restrict);
            surplus.HasIndex(s => new { s.TransferId, s.State });
            surplus.HasIndex(s => s.MovementId).IsUnique().HasDatabaseName("IX_TransferSurpluses_MovementId");
        });
    }

    /// <summary>The next transfer number (<c>TR-000001</c>), like the other codes.</summary>
    public static async Task<string> NextTransferCodeAsync(this InventoryDbContext db, CancellationToken cancellationToken) =>
        TransferRules.CodeFor(await db.NextValueAsync(CodeSequence, cancellationToken));

    /// <summary>The next dispatch slip number (<c>SF-000001</c>). An attempt that fails after it leaves a gap: the slip is no legal document.</summary>
    public static async Task<string> NextDispatchSlipCodeAsync(this InventoryDbContext db, CancellationToken cancellationToken) =>
        TransferRules.SlipCodeFor(await db.NextValueAsync(SlipCodeSequence, cancellationToken));

    extension(InventoryDbContext db)
    {
        public DbSet<Transfer> Transfers => db.Set<Transfer>();

        public DbSet<TransferLine> TransferLines => db.Set<TransferLine>();

        public DbSet<TransferDispatchSlip> TransferDispatchSlips => db.Set<TransferDispatchSlip>();

        public DbSet<TransferSurplus> TransferSurpluses => db.Set<TransferSurplus>();
    }
}
