using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>What happened with a company (Aktivite). Stored: never renumber.</summary>
public enum ActivityKind
{
    Phone = 1,
    Visit = 2,
    Email = 3,
    Note = 4,
}

/// <summary>
/// Something that happened with a company. <see cref="ContactName"/> is the person's name as it was when chosen; it and
/// <see cref="ContactId"/> are null for callers without <see cref="CrmPermissions.ContactsView"/>, and then
/// <see cref="ContactShown"/> is false. A record that was changed carries when and by whom.
/// </summary>
public sealed record ActivityInfo(
    Guid Id,
    Guid PartyId,
    ActivityKind Kind,
    DateTimeOffset OccurredAt,
    Guid? ContactId,
    string? ContactName,
    string Text,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    DateTimeOffset? UpdatedAt,
    string? UpdatedByName,
    byte[]? RowVersion = null,
    bool ContactShown = true)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>One page of a company's activities, the newest first, and how many there are in all.</summary>
public sealed record ActivityPage(IReadOnlyList<ActivityInfo> Items, int Total);

/// <summary>Creates or changes an activity. <see cref="OccurredAt"/> lies in the past: nothing is planned or reminded of here.</summary>
/// <remarks>
/// <see cref="RowVersion"/> is the version the editor opened; when the record has changed since, the update is refused with 409.
/// <see cref="IdempotencyKey"/> is required when creating: the same key for the same company answers the record it made before.
/// <see cref="ContactShown"/> is what the opened <see cref="ActivityInfo"/> said: when false, a null <see cref="ContactId"/>
/// leaves the person on the record.
/// </remarks>
public sealed record SaveActivityRequest(
    ActivityKind Kind,
    DateTimeOffset OccurredAt,
    string Text,
    Guid? ContactId = null,
    byte[]? RowVersion = null,
    string? IdempotencyKey = null,
    bool ContactShown = true);

/// <summary>Deletes an activity as it was read; when the record has changed since, it stays and the answer is 409.</summary>
public sealed record DeleteActivityRequest(byte[]? RowVersion);

public static class ActivityLimits
{
    public const int Text = 4000;

    /// <summary>The activities of one read, unless asked otherwise, and at most.</summary>
    public const int PageSize = 20;
    public const int MaxPageSize = 100;
}
