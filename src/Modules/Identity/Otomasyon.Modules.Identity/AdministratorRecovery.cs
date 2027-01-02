using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

internal sealed class AdministratorRecovery(IdentityModuleDbContext db, UserManager<AppUser> users, DeviceAttempts attempts, TimeProvider clock)
    : IAdministratorRecovery
{
    public const string DeviceName = "Yönetici cihazı (sunucudan onaylandı)";

    private const string OtherBrowser =
        "Yönetici adıyla bir gizli pencereden ya da başka bir tarayıcıdan bir kez giriş yapın, \"status\" ile yeni bekleyen cihazı bulup onu onaylayın; "
        + "bu cihazı sonra uygulamadaki Cihazlar ekranından açarsınız.";

    /// <summary>Attempts from a browser that is no approved device are counted by the running service (<see cref="StrangerAttempts"/>), out of reach from here.</summary>
    private string NewBrowserNote =>
        $"Onaylı olmayan bir tarayıcıda çok hatalı deneme yapıldıysa orada {users.Options.Lockout.DefaultLockoutTimeSpan.TotalMinutes:0} dakika bekleyin ya da servisi yeniden başlatın.";

    public async Task<string?> ProblemAsync(CancellationToken cancellationToken = default) =>
        (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any()
            ? "Veritabanı yok ya da bu sürüme göre güncellenmemiş. Önce servisi bir kez başlatın; bu komut veritabanını güncellemez."
            : null;

    public async Task<RecoveryStatus> StatusAsync(CancellationToken cancellationToken = default)
    {
        List<RecoveryAdministrator> administrators = [];
        foreach (var user in (await users.GetUsersInRoleAsync(IdentitySetup.AdministratorRole)).OrderBy(u => u.UserName, StringComparer.Ordinal))
        {
            var refusals = await attempts.RefusalsAsync(user.Id, cancellationToken);
            administrators.Add(new RecoveryAdministrator(user.UserName!, user.FullName, user.IsActive, refusals, user.WorkNetworkOnly));
        }

        var devices = await db.RegisteredDevices
            .AsNoTracking()
            .Where(d => d.Status != DeviceStatus.Revoked)
            .OrderBy(d => d.Status).ThenByDescending(d => d.LastSeenAt)
            .Select(d => new RecoveryDevice(
                d.Id,
                d.Status,
                d.Name,
                d.Kind,
                db.Users.Where(u => u.Id == d.RequestedByUserId).Select(u => u.UserName).SingleOrDefault(),
                db.Users.Where(u => d.AllowedUsers.Any(a => a.UserId == u.Id)).OrderBy(u => u.UserName).Select(u => u.UserName!).ToList(),
                d.UserAgent,
                d.CreatedAt,
                d.LastSeenAt))
            .ToListAsync(cancellationToken);
        return new RecoveryStatus(administrators, devices);
    }

    public Task<RecoveryResult> ApproveDeviceAsync(Guid deviceId, Channels kind, CancellationToken cancellationToken = default) =>
        db.OfDeviceAsync(deviceId, async () =>
        {
            var device = await db.RegisteredDevices.Include(d => d.AllowedUsers).SingleAsync(d => d.Id == deviceId, cancellationToken);
            if (device.Status != DeviceStatus.Pending)
            {
                return Refused($"Cihaz onay beklemiyor ({(device.Status == DeviceStatus.Approved ? "zaten onaylı" : "iptal edilmiş")}). {OtherBrowser}");
            }

            var isApp = device.Kind == Channels.DesktopApp;
            if (isApp != (kind == Channels.DesktopApp))
            {
                return Refused(isApp
                    ? "Bu cihaz masaüstü uygulaması; türü telefon ya da bilgisayar olamaz. Onaylamak için: --kind app"
                    : "Bu cihaz bir tarayıcı; türü masaüstü uygulaması olamaz. Onaylamak için: --kind phone ya da --kind desktop");
            }

            if (kind is not (Channels.Phone or Channels.Computer or Channels.DesktopApp))
            {
                return Refused("Cihaz türü telefon, bilgisayar ya da masaüstü uygulaması olmalı.");
            }

            var owner = device.RequestedByUserId is { } id ? await users.FindByIdAsync(id.ToString()) : null;
            if (owner is null || !await AdministratorGuard.IsAdministratorAsync(users, owner))
            {
                return Refused(
                    $"Bu cihazdan giriş yapan kullanıcı Yönetici rolünde değil. Yönetici aynı {(isApp ? "uygulamada" : "tarayıcıda")} kendi adıyla bir kez giriş yapsın, "
                    + "sonra komutu yeniden çalıştırın; cihaz yalnız onun için onaylanır.");
            }

            // For its administrator alone, who can open it to others in the application: from here nobody sees whose device it is.
            device.Status = DeviceStatus.Approved;
            device.Kind = kind;
            device.Name = DeviceName;
            device.AllowAllUsers = false;
            device.AllowedUsers = [new RegisteredDeviceUser { DeviceId = deviceId, UserId = owner.Id }];
            device.UpdatedAt = clock.GetUtcNow();
            device.UpdatedBy = null;
            await db.SaveChangesAsync(cancellationToken);
            return Changed($"{deviceId} cihazı {NameOf(kind)} olarak, yalnız {owner.UserName} için onaylandı.");
        }, Refused("Böyle bir cihaz yok."), Stands, cancellationToken);

    public Task<RecoveryResult> ClearWorkNetworkAsync(string userName, CancellationToken cancellationToken = default) =>
        OfAdministratorAsync(userName, async user =>
        {
            if (!user.WorkNetworkOnly)
            {
                return Unchanged($"{user.UserName} zaten işyeri ağıyla kısıtlı değil.");
            }

            user.WorkNetworkOnly = false;
            return Done(await users.UpdateAsync(user), $"{user.UserName} artık her ağdan giriş yapabilir.");
        }, cancellationToken);

    public Task<RecoveryResult> ActivateAsync(string userName, CancellationToken cancellationToken = default) =>
        OfAdministratorAsync(userName, async user =>
        {
            // Also where nobody is refused: wrong ones of a closed device would count again as soon as it is opened.
            var refused = (await attempts.RefusalsAsync(user.Id, cancellationToken)).Count > 0;
            await attempts.ForgetAsync(user.Id, cancellationToken);
            if (user.IsActive && !refused)
            {
                return Unchanged($"{user.UserName} zaten aktif ve kilitli değil. {NewBrowserNote}");
            }

            user.IsActive = true;
            return Done(await users.UpdateSecurityStampAsync(user), $"{user.UserName} aktif ve kilidi açık. {NewBrowserNote}");
        }, cancellationToken);

    public Task<RecoveryResult> ResetPasswordAsync(string userName, string newPassword, CancellationToken cancellationToken = default) =>
        OfAdministratorAsync(
            userName,
            async user => Done(
                await PasswordReset.RunAsync(users, attempts, user, newPassword, cancellationToken),
                $"{user.UserName} kullanıcısının şifresi değişti; açık oturumları kapandı."
                + (user.IsActive ? null : $" Kullanıcı pasif, henüz giriş yapamaz: otomasyon-admin activate {user.UserName}")
                + (user.WorkNetworkOnly ? $" Yalnız işyeri ağından giriş yapabilir; kaldırmak için: otomasyon-admin clear-work-network {user.UserName}" : null)),
            cancellationToken);

    /// <summary>The user's row is held meanwhile, as for an edit in the application, and what is saved of a refused change is taken back.</summary>
    private async Task<RecoveryResult> OfAdministratorAsync(
        string userName, Func<AppUser, Task<RecoveryResult>> edit, CancellationToken cancellationToken)
    {
        var missing = Refused($"\"{userName}\" adında bir kullanıcı yok.");
        if (await users.FindByNameAsync(userName) is not { } found)
        {
            return missing;
        }

        return await db.OfUserAsync(found.Id, async () =>
        {
            var user = (await users.FindByIdAsync(found.Id.ToString()))!;
            if (!await AdministratorGuard.IsAdministratorAsync(users, user))
            {
                return Refused($"{user.UserName} Yönetici rolünde değil; bu komut yalnız yöneticiler içindir. Diğer kullanıcıları bir yönetici uygulamadan düzenler.");
            }

            user.UpdatedAt = clock.GetUtcNow();
            user.UpdatedBy = null;
            return await edit(user);
        }, missing, Stands, cancellationToken);
    }

    private RecoveryResult Done(IdentityResult result, string done)
    {
        if (result.Succeeded)
        {
            return Changed(done);
        }

        var password = users.Options.Password;
        return Refused(result.Errors.All(e => e.Code.StartsWith("Password", StringComparison.Ordinal))
            ? $"Şifre kabul edilmedi: en az {password.RequiredLength} karakter olmalı, içinde bir rakam ve bir küçük harf bulunmalı."
            : $"Değişiklik kaydedilmedi: {string.Join(' ', result.Errors.Select(e => e.Description))}");
    }

    private static string NameOf(Channels kind) => kind switch
    {
        Channels.Phone => "telefon",
        Channels.DesktopApp => "masaüstü uygulaması",
        _ => "bilgisayar",
    };

    private static bool Stands(RecoveryResult result) => result.Outcome != RecoveryOutcome.Refused;

    private static RecoveryResult Refused(string message) => new(RecoveryOutcome.Refused, message);

    private static RecoveryResult Unchanged(string message) => new(RecoveryOutcome.Unchanged, message);

    private static RecoveryResult Changed(string message) => new(RecoveryOutcome.Changed, message);
}
