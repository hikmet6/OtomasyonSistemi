using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Crm.Persistence;

/// <summary>The tables of the orders made of quotes.</summary>
internal static class QuoteOrderModel
{
    public static void Build(ModelBuilder builder)
    {
        builder.Entity<QuoteOrder>(order =>
        {
            order.ToTable(t => t.HasCheckConstraint(
                "CK_QuoteOrders_State",
                "([State] = 1 AND [OrderId] IS NULL AND [OrderCode] IS NULL) OR ([State] = 2 AND [OrderId] IS NOT NULL AND [OrderCode] IS NOT NULL)"));
            order.HasKey(o => o.Id);
            order.Property(o => o.Id).ValueGeneratedNever();
            order.Property(o => o.RequestHash).HasMaxLength(32).IsFixedLength().IsRequired();
            order.Property(o => o.Note).HasMaxLength(OrderLimits.NoteLength).IsRequired();
            order.Property(o => o.OrderCode).HasMaxLength(20);
            order.HasOne<Quote>().WithMany().HasForeignKey(o => o.QuoteId).OnDelete(DeleteBehavior.NoAction);
            order.HasOne<QuoteRevision>().WithMany().HasForeignKey(o => o.RevisionId).OnDelete(DeleteBehavior.NoAction);
            order.HasIndex(o => o.QuoteId);
            order.HasIndex(o => o.QuoteId, "IX_QuoteOrders_OnePending").IsUnique().HasFilter("[State] = 1");
        });

        builder.Entity<QuoteOrderLine>(line =>
        {
            line.ToTable(t => t.HasCheckConstraint("CK_QuoteOrderLines_Values", "[Quantity] > 0 AND [UnitPrice] >= 0"));
            line.HasKey(l => new { l.QuoteOrderId, l.LineNo });
            line.Property(l => l.Quantity).HasPrecision(18, QuoteMath.QuantityDecimals);
            line.Property(l => l.UnitPrice).HasPrecision(18, QuoteMath.PriceDecimals);
            line.Property(l => l.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired();
            line.HasOne<QuoteOrder>().WithMany().HasForeignKey(l => l.QuoteOrderId).OnDelete(DeleteBehavior.NoAction);
            line.HasOne<QuoteLine>().WithMany().HasForeignKey(l => l.LineId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
