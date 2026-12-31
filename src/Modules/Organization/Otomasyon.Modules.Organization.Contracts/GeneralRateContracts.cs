namespace Otomasyon.Modules.Organization.Contracts;

/// <summary>The currencies a general rate (Genel Kur) is entered for; the lira has none.</summary>
public static class GeneralRateCurrencies
{
    public static IReadOnlyList<string> All { get; } = ["USD", "EUR"];
}

/// <summary>The newest general rate of a currency: how many lira one unit is, and since when. A suggestion for the forms that take a rate.</summary>
public sealed record GeneralRateInfo(string Currency, decimal Rate, DateTimeOffset EnteredAt);

/// <summary>One entry of a general rate with who made it; null for a user who is no longer known.</summary>
public sealed record GeneralRateEntry(string Currency, decimal Rate, DateTimeOffset EnteredAt, string? EnteredByName);

/// <summary>A page of the entries, the newest first, and the one that counts for each currency.</summary>
public sealed record GeneralRateHistory(IReadOnlyList<GeneralRateEntry> Newest, int Total, IReadOnlyList<GeneralRateEntry> Items);

/// <summary>Enters a general rate. The same key with the same rate answers with the entry it made; with another one it is refused with 409.</summary>
public sealed record EnterGeneralRateRequest(string? IdempotencyKey, string? Currency, decimal? Rate);

/// <summary>The general rates as other modules read them (ADR 0032): only ever a suggestion, never put into a record by itself.</summary>
public interface IGeneralRateDirectory
{
    /// <summary>The newest rate of each currency that has one.</summary>
    Task<IReadOnlyList<GeneralRateInfo>> GetNewestAsync(CancellationToken cancellationToken = default);
}
