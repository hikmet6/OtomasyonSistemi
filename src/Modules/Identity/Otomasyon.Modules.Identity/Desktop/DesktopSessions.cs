using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity.Desktop;

/// <summary>
/// Opens, finds and closes the sessions of the desktop app. A session is deleted only while the row of its device is held, here and where
/// the device is revoked (ADR 0034): two who came to it over different indexes would each want what the other has, and SQL Server would
/// end one of them (deadlock 1205).
/// </summary>
internal sealed partial class DesktopSessions(
    IdentityModuleDbContext db, TimeProvider clock, IOptionsMonitor<DesktopSessionOptions> options, ILogger<DesktopSessions> logger)
{
    /// <summary>A session in use is written this often and not with every request.</summary>
    public static readonly TimeSpan NotedEvery = TimeSpan.FromMinutes(5);

    private TimeSpan Lifetime => options.Get(DesktopSessionHandler.SchemeName).Lifetime;

    /// <summary>The token of a new session of the user on the device; null when the device was taken out of use meanwhile.</summary>
    public async Task<string?> OpenAsync(AppUser user, Guid deviceId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (token, hash) = DesktopSessionToken.New();
        var session = new DesktopSession
        {
            Id = Guid.CreateVersion7(),
            TokenHash = hash,
            UserId = user.Id,
            DeviceId = deviceId,

            // Of the user whose password was looked at, not read anew: a password changed since then must not count for this session.
            SecurityStamp = user.SecurityStamp!,
            CreatedAt = now,
            LastUsedAt = now,
            ExpiresAt = now + Lifetime,
        };

        // The device's row is held: a revocation at this moment either comes first and is seen here, or comes after and finds the session.
        var opened = await db.OfDeviceAsync(
            deviceId,
            async () =>
            {
                if (!await db.RegisteredDevices.AnyAsync(d => d.Id == deviceId && d.Status == DeviceStatus.Approved, cancellationToken))
                {
                    return false;
                }

                // What nobody can use any more goes here, where it cannot hold up an ordinary request: this device's alone, as only its row is held.
                await db.DesktopSessions.Where(s => s.DeviceId == deviceId && s.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
                db.DesktopSessions.Add(session);
                await db.SaveChangesAsync(cancellationToken);
                return true;
            },
            missing: false,
            stands: done => done,
            cancellationToken);
        return opened ? token : null;
    }

    /// <summary>The session of the token that still lasts.</summary>
    public async Task<DesktopSession?> FindAsync(byte[] tokenHash, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return await db.DesktopSessions.AsNoTracking().SingleOrDefaultAsync(s => s.TokenHash == tokenHash && s.ExpiresAt > now, cancellationToken);
    }

    /// <summary>
    /// The session lasts longer because it is used, like the web's. The request goes on whatever becomes of this, and it never brings
    /// back a session that was closed meanwhile.
    /// </summary>
    public async Task NoteUseAsync(DesktopSession session)
    {
        var now = clock.GetUtcNow();
        if (now - session.LastUsedAt < NotedEvery)
        {
            return;
        }

        try
        {
            // Of several requests at once the first writes and the others find it written.
            await db.DesktopSessions
                .Where(s => s.Id == session.Id && s.LastUsedAt == session.LastUsedAt)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastUsedAt, now).SetProperty(x => x.ExpiresAt, now + Lifetime), CancellationToken.None);
        }
        catch (Exception exception) // Whatever it is: the session stands and the request has nothing to do with it.
        {
            UseNotNoted(logger, exception, session.Id);
        }
    }

    /// <summary>The session is over at once and for good. Not given up when the caller is: the app may be closing.</summary>
    public async Task CloseAsync(byte[] tokenHash)
    {
        // Looked up first: the row of its device has to be held before it goes.
        var session = await db.DesktopSessions
            .Where(s => s.TokenHash == tokenHash)
            .Select(s => new { s.Id, s.DeviceId })
            .SingleOrDefaultAsync(CancellationToken.None);
        if (session is null)
        {
            return;
        }

        await db.OfDeviceAsync(
            session.DeviceId,
            () => db.DesktopSessions.Where(s => s.Id == session.Id).ExecuteDeleteAsync(CancellationToken.None),
            missing: 0,
            stands: _ => true,
            CancellationToken.None);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The use of desktop session {SessionId} was not noted; it may end earlier than it should.")]
    private static partial void UseNotNoted(ILogger logger, Exception exception, Guid sessionId);
}
