using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Distribution;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the distribution lists (T2-09), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class DistributionListModel
{
    public const string PrimaryKey = "PK_DistributionLists";

    /// <summary>One list code per company.</summary>
    public const string CodeIndex = "IX_DistributionLists_CompanyId_Code";

    /// <summary>An order is on one open list at a time.</summary>
    public const string OpenOrderIndex = "IX_DistributionListOrders_OpenOrder";

    /// <summary>The list code numbers (<c>DL-000001</c>).</summary>
    public const string CodeSequence = "DistributionListCodes";

    public static void Configure(ModelBuilder builder)
    {
        builder.HasSequence<long>(CodeSequence, InventoryDbContext.Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<DistributionList>(list =>
        {
            list.ToTable("DistributionLists");
            list.HasKey(l => l.Id).HasName(PrimaryKey);
            list.Property(l => l.Id).ValueGeneratedNever();
            list.Property(l => l.Code).HasMaxLength(DistributionListRules.CodeLength).IsRequired();
            list.Property(l => l.RequestHash).HasMaxLength(32).IsFixedLength().IsRequired();
            list.HasIndex(l => new { l.CompanyId, l.Code }).IsUnique().HasDatabaseName(CodeIndex);
            list.HasIndex(l => new { l.BranchId, l.CreatedAt });
        });

        builder.Entity<DistributionListOrder>(order =>
        {
            order.ToTable("DistributionListOrders");
            order.HasKey(o => new { o.ListId, o.OrderId });
            order.HasOne<DistributionList>().WithMany().HasForeignKey(o => o.ListId).OnDelete(DeleteBehavior.Cascade);
            order.HasOne<CustomerOrder>().WithMany().HasForeignKey(o => o.OrderId).OnDelete(DeleteBehavior.Restrict);
            order.HasIndex(o => o.OrderId);
            order.HasIndex(o => o.OrderId, OpenOrderIndex).IsUnique().HasFilter("[IsOpen] = 1");
        });

        builder.Entity<DistributionListLine>(line =>
        {
            line.ToTable("DistributionListItems", t => t.HasCheckConstraint("CK_DistributionListItems_Quantity", "[Quantity] > 0"));
            line.HasKey(l => new { l.ListId, l.OrderId, l.ProductId });
            line.Property(l => l.Quantity).HasPrecision(18, 3);
            line.HasOne<DistributionListOrder>().WithMany().HasForeignKey(l => new { l.ListId, l.OrderId }).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>The next list number (<c>DL-000001</c>). An attempt that fails after it leaves a gap: the list is no legal document.</summary>
    public static async Task<string> NextDistributionListCodeAsync(this InventoryDbContext db, CancellationToken cancellationToken) =>
        DistributionListRules.CodeFor(await db.NextValueAsync(CodeSequence, cancellationToken));

    extension(InventoryDbContext db)
    {
        public DbSet<DistributionList> DistributionLists => db.Set<DistributionList>();

        public DbSet<DistributionListOrder> DistributionListOrders => db.Set<DistributionListOrder>();

        public DbSet<DistributionListLine> DistributionListLines => db.Set<DistributionListLine>();
    }
}
