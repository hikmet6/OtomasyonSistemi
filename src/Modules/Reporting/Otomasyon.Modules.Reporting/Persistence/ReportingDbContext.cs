using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Otomasyon.Modules.Reporting.Persistence;

/// <summary>
/// The Reporting module's read model (issue 15, ADR 0013): keyless entities over the read-only views of the
/// <c>reporting</c> schema. Nothing is ever written through it (no keys, no tracking); the views are created by hand in
/// the module's migrations, never by the model.
/// </summary>
internal sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options) : DbContext(options)
{
    public const string Schema = "reporting";

    /// <summary>Every view the module creates, for the drift guard and the migrations.</summary>
    public static readonly IReadOnlyList<string> Views = ["Documents", "Movements", "MovementLines", "StockBalances", "CategoryTree", "PendingReceipts", "Allocations",
        "SaleLines", "Reservations", "Conditions", "Cards", "Categories"];

    public DbSet<MovementRecord> Movements => Set<MovementRecord>();

    public DbSet<MovementLineRecord> MovementLines => Set<MovementLineRecord>();

    public DbSet<DocumentRecord> Documents => Set<DocumentRecord>();

    public DbSet<StockBalanceRecord> StockBalances => Set<StockBalanceRecord>();

    public DbSet<CategoryTreeRecord> CategoryTree => Set<CategoryTreeRecord>();

    public DbSet<PendingReceiptRecord> PendingReceipts => Set<PendingReceiptRecord>();

    public DbSet<AllocationRecord> Allocations => Set<AllocationRecord>();

    public DbSet<SaleLineRecord> SaleLines => Set<SaleLineRecord>();

    public DbSet<ReservationRecord> Reservations => Set<ReservationRecord>();

    public DbSet<ConditionRecord> Conditions => Set<ConditionRecord>();

    public DbSet<CardRecord> Cards => Set<CardRecord>();

    public DbSet<CategoryRecord> Categories => Set<CategoryRecord>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        throw new InvalidOperationException("The reporting views are read-only.");

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("The reporting views are read-only.");

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);

        builder.Entity<MovementRecord>(movement =>
        {
            movement.HasNoKey().ToView("Movements", Schema);
            movement.Property(m => m.Kind).HasConversion<byte>();
            movement.Property(m => m.DocumentKind).HasConversion<byte>();
        });

        builder.Entity<MovementLineRecord>(line =>
        {
            line.HasNoKey().ToView("MovementLines", Schema);
            line.Property(l => l.Kind).HasConversion<byte>();
            line.Property(l => l.DocumentKind).HasConversion<byte>();
            line.Property(l => l.FromDocumentKind).HasConversion<byte>();
            line.Property(l => l.ToDocumentKind).HasConversion<byte>();
            line.Property(l => l.FromBinKind).HasConversion<byte>();
            line.Property(l => l.ToBinKind).HasConversion<byte>();
            Quantity(line.Property(l => l.Quantity));
            Quantity(line.Property(l => l.EnteredQuantity));
            line.Property(l => l.UnitPrice).HasPrecision(28, 8);
            Rate(line.Property(l => l.PriceRate));
            Price(line.Property(l => l.BatchUnitCost));
            Rate(line.Property(l => l.BatchCostRate));
        });

        builder.Entity<DocumentRecord>(document =>
        {
            document.HasNoKey().ToView("Documents", Schema);
            document.Property(d => d.Kind).HasConversion<byte>();
        });

        builder.Entity<StockBalanceRecord>(balance =>
        {
            balance.HasNoKey().ToView("StockBalances", Schema);
            balance.Property(b => b.BinKind).HasConversion<byte>();
            balance.Property(b => b.DocumentKind).HasConversion<byte>();
            balance.Property(b => b.SortKey).UseCollation("Latin1_General_100_BIN2");
            Quantity(balance.Property(b => b.Quantity));
            Price(balance.Property(b => b.UnitCost));
            Rate(balance.Property(b => b.CostRate));
        });

        builder.Entity<CategoryTreeRecord>(tree => tree.HasNoKey().ToView("CategoryTree", Schema));

        builder.Entity<PendingReceiptRecord>(pending =>
        {
            pending.HasNoKey().ToView("PendingReceipts", Schema);
            Quantity(pending.Property(p => p.Quantity));
        });

        builder.Entity<AllocationRecord>(allocation =>
        {
            allocation.HasNoKey().ToView("Allocations", Schema);
            Quantity(allocation.Property(a => a.Quantity));
        });

        builder.Entity<SaleLineRecord>(line =>
        {
            line.HasNoKey().ToView("SaleLines", Schema);
            Quantity(line.Property(l => l.Quantity));
            line.Property(l => l.Amount).HasPrecision(28, 4);
        });

        builder.Entity<ReservationRecord>(reservation =>
        {
            reservation.HasNoKey().ToView("Reservations", Schema);
            reservation.Property(r => r.DocumentKind).HasConversion<byte>();
        });

        builder.Entity<ConditionRecord>(condition => condition.HasNoKey().ToView("Conditions", Schema));

        builder.Entity<CardRecord>(card => card.HasNoKey().ToView("Cards", Schema));

        builder.Entity<CategoryRecord>(category => category.HasNoKey().ToView("Categories", Schema));
    }

    private static void Quantity<T>(PropertyBuilder<T> property) => property.HasPrecision(18, 3);

    /// <summary>A price per base unit as the ledger keeps it (ADR 0018).</summary>
    private static void Price<T>(PropertyBuilder<T> property) => property.HasPrecision(22, 8);

    private static void Rate<T>(PropertyBuilder<T> property) => property.HasPrecision(18, 6);
}
