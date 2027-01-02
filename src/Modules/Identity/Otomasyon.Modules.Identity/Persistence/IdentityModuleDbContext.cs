using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;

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

    public DbSet<RegisteredDevice> RegisteredDevices => Set<RegisteredDevice>();

    public DbSet<DesktopSession> DesktopSessions => Set<DesktopSession>();

    public DbSet<WrongPasswordCount> WrongPasswordCounts => Set<WrongPasswordCount>();

    public DbSet<UserBranchAccess> BranchAccess => Set<UserBranchAccess>();

    public DbSet<UserFavorite> UserFavorites => Set<UserFavorite>();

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

        builder.Entity<RegisteredDevice>(device =>
        {
            device.HasKey(d => d.Id);
            device.Property(d => d.Name).HasMaxLength(100);
            device.Property(d => d.UserAgent).HasMaxLength(512);
            device.HasIndex(d => d.Status);

            // Users are deactivated, never deleted; NO ACTION also keeps a single cascade path to the allowed-user rows.
            device.HasOne<AppUser>().WithMany().HasForeignKey(d => d.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
            device.HasMany(d => d.AllowedUsers).WithOne().HasForeignKey(u => u.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DesktopSession>(session =>
        {
            session.HasKey(s => s.Id);
            session.Property(s => s.TokenHash).HasMaxLength(32).IsFixedLength();
            session.HasIndex(s => s.TokenHash).IsUnique();
            session.Property(s => s.SecurityStamp).HasMaxLength(100).IsRequired();
            session.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            session.HasOne<RegisteredDevice>().WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WrongPasswordCount>(wrong =>
        {
            wrong.HasKey(w => new { w.UserId, w.DeviceId });
            wrong.HasOne<AppUser>().WithMany().HasForeignKey(w => w.UserId).OnDelete(DeleteBehavior.Cascade);
            wrong.HasOne<RegisteredDevice>().WithMany().HasForeignKey(w => w.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserBranchAccess>(access =>
        {
            access.HasKey(a => new { a.UserId, a.BranchId });
            access.HasOne<AppUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserFavorite>(favorite =>
        {
            favorite.HasKey(f => new { f.UserId, f.Kind, f.Key });
            favorite.Property(f => f.Key).HasMaxLength(FavoriteRules.KeyMaxLength);
            favorite.HasOne<AppUser>().WithMany().HasForeignKey(f => f.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RegisteredDeviceUser>(allowed =>
        {
            allowed.ToTable("RegisteredDeviceUsers");
            allowed.HasKey(u => new { u.DeviceId, u.UserId });
            allowed.HasOne<AppUser>().WithMany().HasForeignKey(u => u.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
