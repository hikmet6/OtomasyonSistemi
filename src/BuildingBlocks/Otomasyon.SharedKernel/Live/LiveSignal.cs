using System.Text.Json.Serialization;

namespace Otomasyon.SharedKernel.Live;

/// <summary>
/// "These changed" (issue 17, K2): the ids of the products, shelves and locations a change touched, and the document it
/// belongs to, never quantities or names: a screen reads the data again from its own endpoint, which checks the
/// permission and the location. <see cref="Wide"/> means "much changed, read everything of this topic again": a signal
/// naming more than <see cref="LiveWire.MaxIds"/> products or shelves becomes wide and names none (its locations stay).
/// <see cref="BranchIds"/> empty means the change is not tied to a location. Missing lists read as empty, unknown fields
/// are ignored, so an older client keeps working with a newer server.
/// </summary>
public sealed record LiveSignal(
    LiveTopic Topic,
    IReadOnlyList<Guid> ProductIds,
    IReadOnlyList<Guid> BinIds,
    IReadOnlyList<Guid> BranchIds,
    Guid? DocumentId = null,
    bool Wide = false)
{
    // Declared again in wire order, so the cap applies however the signal is made (constructor or JSON).
    public LiveTopic Topic { get; init; } = Topic;

    public IReadOnlyList<Guid> ProductIds { get; init; } = Capped(ProductIds, BinIds, Wide) ? [] : ProductIds ?? [];

    public IReadOnlyList<Guid> BinIds { get; init; } = Capped(ProductIds, BinIds, Wide) ? [] : BinIds ?? [];

    public IReadOnlyList<Guid> BranchIds { get; init; } = BranchIds ?? [];

    public Guid? DocumentId { get; init; } = DocumentId;

    public bool Wide { get; init; } = Capped(ProductIds, BinIds, Wide);

    /// <summary>
    /// The one person whose connections get the signal, on all their devices (T2-13: what they read themselves); null for everybody
    /// who may. For the server's own sending, never on the wire.
    /// </summary>
    [JsonIgnore]
    public Guid? OnlyUserId { get; init; }

    /// <summary>Everything of the topic changed, at every location.</summary>
    public static LiveSignal Everything(LiveTopic topic) => new(topic, [], [], [], null, Wide: true);

    public bool TouchesProduct(Guid productId) => Wide || ProductIds.Contains(productId);

    public bool TouchesBin(Guid binId) => Wide || BinIds.Contains(binId);

    public bool TouchesBranch(Guid branchId) => Wide || BranchIds.Contains(branchId);

    private static bool Capped(IReadOnlyList<Guid>? products, IReadOnlyList<Guid>? bins, bool wide) =>
        wide || products is { Count: > LiveWire.MaxIds } || bins is { Count: > LiveWire.MaxIds };
}
