using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>
/// A contact person (İlgili Kişi) of a company. Callers without <see cref="CrmPermissions.ContactsDetails"/> or
/// <see cref="CrmPermissions.ContactsManage"/> get the phones, e-mail and note null.
/// </summary>
public sealed record ContactInfo(
    Guid Id,
    Guid PartyId,
    string FullName,
    string? Role,
    string? Mobile,
    string? Phone,
    string? Email,
    string? Note,
    bool IsActive,
    byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>
/// Creates or changes a contact person. An empty field empties the stored one (KVKK erasure); a person is never deleted but
/// made passive.
/// </summary>
/// <remarks>
/// <see cref="RowVersion"/> is the version the editor opened; when the record has changed since, the update is refused with 409.
/// <see cref="IdempotencyKey"/> is required when creating: the same key for the same company answers the record it made before.
/// </remarks>
public sealed record SaveContactRequest(
    string FullName,
    string? Role = null,
    string? Mobile = null,
    string? Phone = null,
    string? Email = null,
    string? Note = null,
    bool IsActive = true,
    byte[]? RowVersion = null,
    string? IdempotencyKey = null);

/// <summary>The longest texts of a contact person, for the boxes and the server alike.</summary>
public static class ContactLimits
{
    public const int FullName = 200;
    public const int Role = 100;
    public const int Phone = 30;
    public const int Email = 200;
    public const int Note = 1000;
}
