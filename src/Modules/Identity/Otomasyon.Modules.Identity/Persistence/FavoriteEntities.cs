using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Identity.Persistence;

/// <summary>
/// A screen or report the user starred on the home page (issue 16b; plan data model <c>UserFavorite</c>). Kept on the
/// server so the stars are the same on every device. <see cref="Key"/> is a key of the UI's screen catalog, which the
/// server does not know.
/// </summary>
internal sealed class UserFavorite : IAuditable
{
    public Guid UserId { get; set; }

    public FavoriteKind Kind { get; set; }

    public string Key { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
