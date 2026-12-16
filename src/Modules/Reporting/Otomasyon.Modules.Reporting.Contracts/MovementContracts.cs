namespace Otomasyon.Modules.Reporting.Contracts;

/// <summary>
/// One movement of Hareket Geçmişi's Liste (issue 15): who (<see cref="UserName"/>), when (<see cref="CreatedAt"/>), with
/// which document (<see cref="Document"/>) and what (<see cref="Products"/>, the first three lines). The texts are written
/// by the server, as the Excel file writes them. <see cref="Kind"/> and <see cref="DocumentKind"/> are the numbers of
/// Inventory's <c>MovementKind</c> and <c>DocumentKind</c>. No price or cost at this level.
/// </summary>
public sealed record MovementRow(
    Guid Id,
    DateTimeOffset CreatedAt,
    int Kind,
    string KindName,
    string? Reason,
    string? Note,
    Guid? UserId,
    string? UserName,
    Guid? PartyId,
    string? PartyCode,
    string? PartyName,
    int DocumentKind,
    Guid DocumentId,
    string Document,
    string? DocumentLink,
    Guid? BranchId,
    string? BranchCode,
    int LineCount,
    string Products,
    Guid? ReversesMovementId,
    Guid? ReversedByMovementId);

/// <summary>
/// A page of movements, the latest first. <see cref="Total"/> counts at most <see cref="ReportLimits.MovementTotalCap"/>;
/// past it <see cref="TotalIsCapped"/> is true and the screen says "10.000+".
/// </summary>
public sealed record MovementList(IReadOnlyList<MovementRow> Items, int Total, bool TotalIsCapped);

/// <summary>A user who wrote movements: the choices of the user filter.</summary>
public sealed record MovementUserInfo(Guid Id, string UserName, string FullName);

/// <summary>The fixed limits of the reports (issue 15; code constants).</summary>
public static class ReportLimits
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    /// <summary>A movement report counts up to this many rows; beyond, the total reads "10.000+".</summary>
    public const int MovementTotalCap = 10_000;

    /// <summary>Shortest text a code filter takes.</summary>
    public const int MinTextLength = 2;

    /// <summary>Longest document code the document filter takes.</summary>
    public const int MaxDocumentLength = 20;
}
