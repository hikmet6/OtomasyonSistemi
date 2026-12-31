using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>The tables of the notifications (T2-13), kept out of <see cref="InventoryDbContext"/> but for one call.</summary>
internal static class NotificationModel
{
    /// <summary>One event of a kind for a document at a location is one row, whatever is sent twice or at once.</summary>
    public const string SequenceIndex = "IX_Notifications_DocumentId_Kind_BranchId_Sequence";

    /// <summary>One "incoming transfer" per vehicle.</summary>
    public const string DepartureIndex = "IX_Notifications_Departure";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Notification>(notification =>
        {
            notification.ToTable("Notifications");
            notification.HasKey(n => n.Id);
            notification.Property(n => n.Id).UseIdentityColumn();
            notification.Property(n => n.Kind).HasConversion<short>();
            notification.Property(n => n.DocumentKind).HasConversion<byte>();
            notification.HasIndex(n => new { n.DocumentId, n.Kind, n.BranchId, n.Sequence }).IsUnique().HasDatabaseName(SequenceIndex);
            notification.HasIndex(n => n.MovementId).IsUnique()
                .HasFilter($"[Kind] = {(short)NotificationKind.IncomingTransfer}").HasDatabaseName(DepartureIndex);
            // The newest of the reader's locations first; and what is old enough to be deleted (issue 14).
            notification.HasIndex(n => new { n.BranchId, n.Id }).IsDescending(false, true);
            notification.HasIndex(n => n.CreatedAt);
        });

        builder.Entity<NotificationRead>(read =>
        {
            read.ToTable("NotificationReads");
            read.HasKey(r => new { r.NotificationId, r.UserId });
            read.HasOne<Notification>().WithMany().HasForeignKey(r => r.NotificationId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    extension(InventoryDbContext db)
    {
        public DbSet<Notification> Notifications => db.Set<Notification>();

        public DbSet<NotificationRead> NotificationReads => db.Set<NotificationRead>();
    }
}
