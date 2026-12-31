using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Persistence;

/// <summary>A contact person (İlgili Kişi) of a party; never deleted, only made passive.</summary>
internal sealed class Contact : IAuditable
{
    public Guid Id { get; set; }

    /// <summary>The party card, by id only: it belongs to the Parties module.</summary>
    public Guid PartyId { get; set; }

    public string FullName { get; set; } = string.Empty;

    public string? Role { get; set; }

    public string? Mobile { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Note { get; set; }

    public bool IsActive { get; set; } = true;

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// Something that happened with a party (Aktivite). A deleted one is shown nowhere; its row stays without its text and the
/// person's name (KVKK).
/// </summary>
internal sealed class Activity : IAuditable
{
    public Guid Id { get; set; }

    /// <summary>The party card, by id only: it belongs to the Parties module.</summary>
    public Guid PartyId { get; set; }

    public ActivityKind Kind { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public Guid? ContactId { get; set; }

    /// <summary>The person's name when it was chosen; a later change of the person leaves it.</summary>
    public string? ContactName { get; set; }

    public string Text { get; set; } = string.Empty;

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
