using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.Modules.Reporting.Movements;

/// <summary>
/// Hareket Geçmişi's filters (issue 15): location, card, bin (source or target), document (kind and id from another
/// screen's link, or the code typed: <c>AYR-000001</c>, <c>SAY-000012</c>), user, party, kind and Istanbul days. The
/// names are the query string's, on the screen and in the Excel export alike.
/// </summary>
internal sealed record MovementFilter(
    Guid? BranchId,
    Guid? ProductId,
    Guid? BinId,
    DocumentKind? DocumentKind,
    Guid? DocumentId,
    string? DocumentCode,
    Guid? UserId,
    Guid? PartyId,
    MovementKind? Kind,
    DateTimeOffset? Start,
    DateTimeOffset? End)
{
    public static MovementFilter Read(ReportQuery query)
    {
        var code = query.Text("document")?.ToUpperInvariant();
        if (code?.Length > ReportLimits.MaxDocumentLength)
        {
            throw ReportRefusedException.Invalid("document", $"Belge kodu en çok {ReportLimits.MaxDocumentLength} karakter olabilir.");
        }

        var (start, end) = query.Days();
        return new MovementFilter(
            query.Id("branchId"),
            query.Id("productId"),
            query.Id("binId"),
            query.Enum<DocumentKind>("documentKind"),
            query.Id("documentId"),
            code,
            query.Id("userId"),
            query.Id("partyId"),
            query.Enum<MovementKind>("kind"),
            start,
            end);
    }
}
