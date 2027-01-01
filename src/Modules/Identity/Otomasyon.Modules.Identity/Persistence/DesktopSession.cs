namespace Otomasyon.Modules.Identity.Persistence;

/// <summary>
/// A sign-in of the desktop app that is still open (ADR 0034). The app holds the token; here is only its hash, so whoever reads the
/// database or a backup of it can sign in with nothing they find. Without its row a token is worth nothing.
/// </summary>
internal sealed class DesktopSession
{
    public Guid Id { get; set; }

    /// <summary>SHA-256 of the token.</summary>
    public byte[] TokenHash { get; set; } = [];

    public Guid UserId { get; set; }

    public Guid DeviceId { get; set; }

    /// <summary>The user's as it was at the sign-in: a new password or a deactivation changes the user's, and the session is over.</summary>
    public string SecurityStamp { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>To within a few minutes: not every request writes it.</summary>
    public DateTimeOffset LastUsedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}
