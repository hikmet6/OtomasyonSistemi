using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Identity.Persistence;

internal sealed class IdentityModuleDbContext(DbContextOptions<IdentityModuleDbContext> options)
    : IdentityDbContext<
        AppUser, AppRole, Guid,
        IdentityUserClaim<Guid>, AppUserRole, IdentityUserLogin<Guid>,
        IdentityRoleClaim<Guid>, IdentityUserToken<Guid>>(options)
{
    public const string Schema = "identity";

    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);

        builder.Entity<AppUser>(user =>
        {
            user.Property(u => u.FullName).HasMaxLength(100).IsRequired();
            user.Property(u => u.PhoneNumber).HasMaxLength(20);
        });

        builder.Entity<Permission>(permission =>
        {
            permission.HasKey(p => p.Key);
            permission.Property(p => p.Key).HasMaxLength(100);
            permission.Property(p => p.Module).HasMaxLength(50).IsRequired();
            permission.Property(p => p.Feature).HasMaxLength(50).IsRequired();
            permission.Property(p => p.Action).HasMaxLength(50).IsRequired();
            permission.Property(p => p.Description).HasMaxLength(200).IsRequired();
        });

        builder.Entity<RolePermission>(grant =>
        {
            grant.HasKey(g => new { g.RoleId, g.PermissionKey });
            grant.Property(g => g.PermissionKey).HasMaxLength(100);
            grant.HasOne<AppRole>().WithMany().HasForeignKey(g => g.RoleId).OnDelete(DeleteBehavior.Cascade);
            grant.HasOne<Permission>().WithMany().HasForeignKey(g => g.PermissionKey).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserPermission>(grant =>
        {
            // One Grant and one Deny per key at most, on channels that do not overlap.
            grant.HasKey(g => new { g.UserId, g.PermissionKey, g.Effect });
            grant.Property(g => g.PermissionKey).HasMaxLength(100);
            grant.HasOne<AppUser>().WithMany().HasForeignKey(g => g.UserId).OnDelete(DeleteBehavior.Cascade);
            grant.HasOne<Permission>().WithMany().HasForeignKey(g => g.PermissionKey).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
