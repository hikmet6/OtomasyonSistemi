using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Modules.Crm.Persistence;

internal sealed class CrmDbContext(DbContextOptions<CrmDbContext> options) : DbContext(options)
{
    public const string Schema = "crm";

    public DbSet<Contact> Contacts => Set<Contact>();

    public DbSet<Activity> Activities => Set<Activity>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);

        builder.Entity<Contact>(contact =>
        {
            contact.HasKey(c => c.Id);
            contact.Property(c => c.Id).ValueGeneratedNever();
            contact.Property(c => c.RowVersion).IsRowVersion();
            contact.Property(c => c.FullName).HasMaxLength(ContactLimits.FullName).IsRequired();
            contact.Property(c => c.Role).HasMaxLength(ContactLimits.Role);
            contact.Property(c => c.Mobile).HasMaxLength(ContactLimits.Phone);
            contact.Property(c => c.Phone).HasMaxLength(ContactLimits.Phone);
            contact.Property(c => c.Email).HasMaxLength(ContactLimits.Email);
            contact.Property(c => c.Note).HasMaxLength(ContactLimits.Note);
            contact.HasIndex(c => c.PartyId);
        });

        builder.Entity<Activity>(activity =>
        {
            activity.HasKey(a => a.Id);
            activity.Property(a => a.Id).ValueGeneratedNever();
            activity.Property(a => a.RowVersion).IsRowVersion();
            activity.Property(a => a.ContactName).HasMaxLength(ContactLimits.FullName);
            activity.Property(a => a.Text).HasMaxLength(ActivityLimits.Text).IsRequired();
            activity.HasOne<Contact>().WithMany().HasForeignKey(a => a.ContactId).OnDelete(DeleteBehavior.NoAction);
            activity.HasIndex(a => new { a.PartyId, a.OccurredAt }).IsDescending(false, true).HasFilter("[DeletedAt] IS NULL");
            activity.HasQueryFilter(a => a.DeletedAt == null);
        });
    }
}
