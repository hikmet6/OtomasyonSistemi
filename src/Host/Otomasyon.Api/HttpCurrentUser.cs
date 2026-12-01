using System.Security.Claims;
using Otomasyon.SharedKernel;

namespace Otomasyon.Api;

/// <summary>Reads the signed-in user from the request's session.</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
