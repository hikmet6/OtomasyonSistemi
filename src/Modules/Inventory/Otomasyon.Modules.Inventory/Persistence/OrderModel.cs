using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the customer orders (T2-03), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class OrderModel
{
    /// <summary>One order code per company, the <c>AYR-</c> codes of the first reservations included.</summary>
    public const string CodeIndex = "IX_Reservations_CompanyId_Code";

    /// <summary>The order code numbers (<c>MS-000001</c>).</summary>
    public const string CodeSequence = "CustomerOrderCodes";

    /// <summary>The numbers of the <c>AYR-</c> codes given before T2-03; it hands out none any more and stays where it was (K6).</summary>
    public const string RetiredCodeSequence = "ReservationCodes";

    public const string PrimaryKey = "PK_Reservations";

    /// <summary>One line per product in an order.</summary>
    public const string LineProductIndex = "IX_CustomerOrderLines_OrderId_ProductId";

    /// <summary>One entry per idempotency key.</summary>
    public const string EventKeyIndex = "IX_CustomerOrderEvents_CompanyId_IdempotencyKey";

    public const string EventsTrigger = "TR_CustomerOrderEvents_Immutable";

    public static void Configure(ModelBuilder builder)
    {
        builder.HasSequence<long>(RetiredCodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);
        builder.HasSequence<long>(CodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<CustomerOrder>(order =>
        {
            // The table keeps its first name (K1): the reporting migrations build their views on it, and on an empty
            // database they run after every migration of this module.
            order.ToTable("Reservations", t =>
            {
                t.HasCheckConstraint("CK_Reservations_DocumentKind", "[DocumentKind] IN (1, 2)");
                t.HasCheckConstraint("CK_Reservations_ExpiresAt", "([Type] = 1 AND [ExpiresAt] IS NOT NULL) OR ([Type] <> 1 AND [ExpiresAt] IS NULL)");
            });
            order.HasKey(o => o.Id);
            order.Ignore(o => o.Document);
            order.Property(o => o.Id).ValueGeneratedNever();
            order.Property(o => o.Code).HasMaxLength(ReservationRules.CodeLength).IsRequired();
            order.Property(o => o.Type).HasConversion<byte>();
            order.Property(o => o.DocumentKind).HasConversion<byte>();
            order.Property(o => o.Priority).HasConversion<byte>();
            order.Property(o => o.Note).HasMaxLength(OrderLimits.NoteLength);
            order.Property(o => o.CancelReason).HasMaxLength(OrderLimits.ReasonLength);
            order.Property(o => o.RowVersion).IsRowVersion();
            order.HasIndex(o => new { o.CompanyId, o.Code }).IsUnique().HasDatabaseName(CodeIndex);
            order.HasIndex(o => new { o.BranchId, o.ClosedAt, o.ExpiresAt });
            order.HasIndex(o => new { o.BranchId, o.Type, o.ClosedAt, o.DeliveryDate });
            order.HasIndex(o => new { o.PartyId, o.ClosedAt });
        });

        builder.Entity<CustomerOrderLine>(line =>
        {
            line.ToTable("CustomerOrderLines", t =>
            {
                t.HasCheckConstraint("CK_CustomerOrderLines_Quantity", "[Quantity] IS NULL OR [Quantity] >= 0");
                t.HasCheckConstraint("CK_CustomerOrderLines_Allocated", "[AllocatedQuantity] >= 0 AND [AllocatedQuantity] <= ISNULL([Quantity], 0)");
            });
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.Quantity).HasPrecision(18, 3);
            line.Property(l => l.AllocatedQuantity).HasPrecision(18, 3);
            line.Property(l => l.EnteredQuantity).HasPrecision(18, 3);
            line.Property(l => l.UnitPrice).HasPrecision(18, 4);
            line.Property(l => l.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false);
            line.Property(l => l.Rate).HasPrecision(18, 6);
            line.Property(l => l.RowVersion).IsRowVersion();
            line.HasOne<CustomerOrder>().WithMany().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(l => new { l.OrderId, l.ProductId }).IsUnique().HasDatabaseName(LineProductIndex);
            // Who wants a product: whose allocation is trimmed, what waits for goods that came in, whether a card is in use.
            line.HasIndex(l => l.ProductId).HasFilter("[Quantity] IS NOT NULL").IncludeProperties(l => new { l.OrderId, l.Quantity, l.AllocatedQuantity });
        });

        builder.Entity<ProductAllocation>(allocation =>
        {
            allocation.ToTable("ProductAllocations", t => t.HasCheckConstraint("CK_ProductAllocations_Quantity", "[Quantity] >= 0"));
            allocation.HasKey(a => new { a.ProductId, a.BranchId });
            allocation.Property(a => a.Quantity).HasPrecision(18, 3);
        });

        builder.Entity<CustomerOrderEvent>(entry =>
        {
            entry.ToTable("CustomerOrderEvents", t => t.HasTrigger(EventsTrigger));
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).ValueGeneratedNever();
            entry.Property(e => e.Kind).HasConversion<byte>();
            entry.Property(e => e.PreviousQuantity).HasPrecision(18, 3);
            entry.Property(e => e.Quantity).HasPrecision(18, 3);
            entry.Property(e => e.Note).HasMaxLength(OrderLimits.NoteLength);
            entry.Property(e => e.IdempotencyKey).HasMaxLength(MovementRules.KeyLength);
            entry.Property(e => e.RequestHash).HasMaxLength(32).IsFixedLength();
            entry.HasOne<CustomerOrder>().WithMany().HasForeignKey(e => e.OrderId).OnDelete(DeleteBehavior.Restrict);
            entry.HasIndex(e => new { e.OrderId, e.CreatedAt });
            entry.HasIndex(e => new { e.CompanyId, e.IdempotencyKey }).IsUnique().HasFilter("[IdempotencyKey] IS NOT NULL").HasDatabaseName(EventKeyIndex);
        });
    }

    /// <summary>The next order number (<c>MS-000001</c>), like the other codes; drawn only when the order is about to be written.</summary>
    public static async Task<string> NextOrderCodeAsync(this InventoryDbContext db, CancellationToken cancellationToken) =>
        OrderRules.CodeFor(await db.NextValueAsync(CodeSequence, cancellationToken));

    extension(InventoryDbContext db)
    {
        public DbSet<CustomerOrderLine> OrderLines => db.Set<CustomerOrderLine>();

        public DbSet<ProductAllocation> ProductAllocations => db.Set<ProductAllocation>();

        public DbSet<CustomerOrderEvent> OrderEvents => db.Set<CustomerOrderEvent>();
    }
}
