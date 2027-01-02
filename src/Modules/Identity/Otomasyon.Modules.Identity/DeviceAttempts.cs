using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// Passwords tried from an approved device of the user (ADR 0004). They are counted for the user on that device alone, so whoever copied
/// the key of one device has the user refused there and nowhere else. Kept in the database: a restart does not forget them, and the
/// command on the server sees and lifts a refusal. Every change is made while the user's row is held (<see cref="AccessEdits"/>). That row
/// is held and not written: an edit of a device has the device's row and looks at the user's, and must not have to wait for this.
/// </summary>
internal sealed class DeviceAttempts(IdentityModuleDbContext db, TimeProvider clock, IOptions<IdentityOptions> identity)
{
    /// <summary>
    /// Wrong ones for one user over all approved devices; from then on every one of them is refused, or each further key would bring new
    /// guesses. It is what four devices take, and one copied key never comes near it. Together with the strangers'
    /// <see cref="StrangerAttempts.PerName"/> it makes 55 for one user, and for a moment more when the strangers' time begins
    /// anew: whoever raises one of the two lowers the other.
    /// </summary>
    public const int PerUser = 20;

    private LockoutOptions Limits => identity.Value.Lockout;

    /// <summary>
    /// How many more may follow this attempt, or null when it may not be made. It is counted and written before the password is looked at, so
    /// many sent at once, or given up half-way, are no way around the limits; <see cref="SucceededAsync"/> takes it back.
    /// </summary>
    public Task<int?> StartAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken) =>
        db.OfUserAsync<int?>(
            userId,
            async () =>
            {
                var now = clock.GetUtcNow();
                var counts = await db.WrongPasswordCounts.Where(w => w.UserId == userId).ToListAsync(cancellationToken);
                var own = counts.SingleOrDefault(w => w.DeviceId == deviceId);
                var onDevice = own is not null && Lasts(own, now) ? own.Count : 0;
                var onAll = counts.Where(w => Lasts(w, now)).Sum(w => w.Count);
                var left = Math.Min(Limits.MaxFailedAccessAttempts - onDevice, PerUser - onAll) - 1;
                if (left < 0)
                {
                    return null;
                }

                if (own is null)
                {
                    own = new WrongPasswordCount { UserId = userId, DeviceId = deviceId };
                    db.WrongPasswordCounts.Add(own);
                }

                (own.Count, own.LastAt) = (onDevice + 1, now);
                await db.SaveChangesAsync(cancellationToken);
                return left;
            },
            missing: null,
            stands: left => left is not null,
            cancellationToken);

    /// <summary>The password was right: nothing is held against the user on this device any more. On the others it may have been somebody else.</summary>
    public Task SucceededAsync(Guid userId, Guid deviceId) =>
        db.OfUserAsync(
            userId,
            () => db.WrongPasswordCounts.Where(w => w.UserId == userId && w.DeviceId == deviceId).ExecuteDeleteAsync(CancellationToken.None),
            missing: 0,
            stands: _ => true,
            CancellationToken.None);

    /// <summary>For a user who is let in again on every device. The caller holds the user's row.</summary>
    public Task ForgetAsync(Guid userId, CancellationToken cancellationToken) =>
        db.WrongPasswordCounts.Where(w => w.UserId == userId).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Where the user is refused now, also with the right password: on all devices when too many came together, and on single ones.</summary>
    public async Task<IReadOnlyList<RecoveryRefusal>> RefusalsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var counts = (await db.WrongPasswordCounts
                .AsNoTracking()
                .Where(w => w.UserId == userId)
                .Join(db.RegisteredDevices, w => w.DeviceId, d => d.Id, (w, d) => new
                {
                    Wrong = w,
                    d.Name,
                    Open = d.Status == DeviceStatus.Approved && (d.AllowAllUsers || d.AllowedUsers.Any(u => u.UserId == userId)),
                })
                .ToListAsync(cancellationToken))
            .Where(c => Lasts(c.Wrong, now))
            .OrderBy(c => c.Wrong.LastAt)
            .ToList();

        // Together they never pass the limit, so every device has room again as soon as the oldest ones are over.
        List<RecoveryRefusal> refusals = counts.Sum(c => c.Wrong.Count) < PerUser ? [] : [new(null, null, EndOf(counts[0].Wrong))];

        // On a device that was revoked or limited to others meanwhile no password helps; its wrong ones only count among all.
        refusals.AddRange(counts
            .Where(c => c.Open && c.Wrong.Count >= Limits.MaxFailedAccessAttempts)
            .Select(c => new RecoveryRefusal(c.Wrong.DeviceId, c.Name, EndOf(c.Wrong))));
        return refusals;
    }

    /// <summary>The time runs from the last one, and as an attempt that is refused is not counted, going on does not make it longer.</summary>
    private DateTimeOffset EndOf(WrongPasswordCount wrong) => wrong.LastAt + Limits.DefaultLockoutTimeSpan;

    private bool Lasts(WrongPasswordCount wrong, DateTimeOffset now) => EndOf(wrong) > now;
}
