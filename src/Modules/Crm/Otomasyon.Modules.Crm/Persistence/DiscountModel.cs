using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Modules.Crm.Persistence;

/// <summary>The tables of the customers' discounts.</summary>
internal static class DiscountModel
{
    public static void Build(ModelBuilder builder)
    {
        builder.Entity<CustomerDiscount>(discount =>
        {
            discount.ToTable("CustomerDiscounts", t => t.HasCheckConstraint("CK_CustomerDiscounts_Percent", "[GeneralPercent] BETWEEN 0 AND 100"));
            discount.HasKey(d => d.PartyId);
            discount.Property(d => d.PartyId).ValueGeneratedNever();
            discount.Property(d => d.GeneralPercent).HasPrecision(5, QuoteMath.PercentDecimals);
            discount.Property(d => d.RowVersion).IsRowVersion();
            discount.HasMany(d => d.Exceptions).WithOne().HasForeignKey(r => r.PartyId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<CustomerDiscountRule>(rule =>
        {
            rule.ToTable("CustomerDiscountExceptions", t =>
            {
                t.HasCheckConstraint("CK_CustomerDiscountExceptions_Percent", "[Percent] BETWEEN 0 AND 100");
                t.HasCheckConstraint("CK_CustomerDiscountExceptions_OneOf", "([BrandId] IS NULL AND [CategoryId] IS NOT NULL) OR ([BrandId] IS NOT NULL AND [CategoryId] IS NULL)");
            });
            rule.HasKey(r => r.Id);
            rule.Property(r => r.Id).ValueGeneratedNever();
            rule.Property(r => r.Percent).HasPrecision(5, QuoteMath.PercentDecimals);
            rule.HasIndex(r => new { r.PartyId, r.BrandId }).IsUnique().HasFilter("[BrandId] IS NOT NULL");
            rule.HasIndex(r => new { r.PartyId, r.CategoryId }).IsUnique().HasFilter("[CategoryId] IS NOT NULL");
        });
    }
}
