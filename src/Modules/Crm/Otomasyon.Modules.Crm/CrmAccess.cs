using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Crm;

/// <summary>What the caller may see beyond the permission of the endpoint. Asked per request, so the device's channel counts.</summary>
internal sealed class CrmAccess(IHttpContextAccessor http, IAuthorizationService authorization)
{
    /// <summary>The names of the contact persons, on an activity too.</summary>
    public Task<bool> SeesContactsAsync() => MayAsync(CrmPermissions.ContactsView);

    /// <summary>The personal data of a contact person (KVKK): the details permission, or the manage permission since its holder edits those fields.</summary>
    public async Task<bool> SeesContactDetailsAsync() =>
        await MayAsync(CrmPermissions.ContactsDetails) || await MayAsync(CrmPermissions.ContactsManage);

    /// <summary>The personal data of a party (KVKK), such as the address on a quote's PDF; the same two rights Parties itself asks for.</summary>
    public async Task<bool> SeesPartyDetailsAsync() =>
        await MayAsync(PartiesPermissions.PartiesDetails) || await MayAsync(PartiesPermissions.PartiesManage);

    private async Task<bool> MayAsync(string permission) =>
        http.HttpContext?.User is { } user && (await authorization.AuthorizeAsync(user, PermissionPolicy.For(permission))).Succeeded;
}
