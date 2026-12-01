namespace Otomasyon.SharedKernel;

/// <summary>
/// A record that remembers who created and last changed it, and when. Filled in on save by the
/// infrastructure; application code never sets these by hand.
/// </summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; set; }

    Guid? CreatedBy { get; set; }

    DateTimeOffset? UpdatedAt { get; set; }

    Guid? UpdatedBy { get; set; }
}
