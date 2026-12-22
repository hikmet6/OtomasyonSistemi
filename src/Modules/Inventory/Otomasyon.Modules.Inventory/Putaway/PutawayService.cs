using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Putaway;

/// <summary>What a putaway endpoint answers: a value, or why nothing was written.</summary>
internal sealed record PutawayOutcome<T>(T? Value, OperationProblem? Problem, bool Created = false)
    where T : class
{
    public static implicit operator PutawayOutcome<T>(OperationProblem problem) => new(null, problem);

    public IResult ToHttp(Func<T, Guid> id) => Problem is { } problem
        ? problem.ToHttp()
        : Created
            ? Results.Created($"/api/putaway/{id(Value!)}", Value)
            : Results.Ok(Value);
}

/// <summary>
/// Raflama listesi (T2-02): opened from a location's Gelenler (whatever brought the goods there), with one stored shelf
/// suggestion per line; it writes, holds and locks no stock, so the goods stay for sale. The list's id comes from the
/// form's key, so the same form sent again finds the same list. Shelving is a Move from Gelenler under the list
/// (<see cref="ShelveAsync"/>); the state is repaired against the ledger whenever the list is read (ADR 0009).
/// </summary>
internal sealed partial class PutawayService(
    InventoryDbContext db,
    PutawayQueries queries,
    IStockPosting stock,
    IProductCatalog catalog,
    IBranchDirectory branches,
    ICompanyDirectory company,
    IUserDirectory users,
    BinAccess access,
    ICurrentUser user,
    TimeProvider clock)
{
    public const string NoAccessMessage = "Bu lokasyonun raflama listelerine erişiminiz yok.";

    public const string NoOperateMessage = "Bu lokasyonda raflama yetkiniz yok.";

    public const string NotFoundMessage = "Raflama listesi bulunamadı.";

    public const string NotInIncomingMessage = "Bu ürün bu muhafazayla Gelenler'de yok.";

    public const string RepeatedLineMessage = "Aynı ürün ve muhafaza listede bir kez yazılır.";

    public const string SourceMessage = "Kaynak belge geçersiz.";

    private const string PrimaryKey = "PK_PutawayLists";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Opens a list (K1, K2): (1) its id from the key, and a list already there is answered as it stands; (2) the location
    /// exists and the caller may operate there; (3) the lines are checked against what Gelenler holds less the open lists
    /// (all of it when the form names none); (4) each line gets its stored suggestion (K3); (5) the header and lines are
    /// written together. A concurrent send of the same key is caught by the primary key and answered with the winner.
    /// </summary>
    public async Task<PutawayOutcome<PutawayDetail>> OpenAsync(OpenPutawayRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return OperationProblem.Invalid("idempotencyKey", PutawayRules.KeyRequiredMessage);
        }

        if (request.IdempotencyKey.Length > MovementRules.KeyLength)
        {
            return OperationProblem.Invalid("idempotencyKey", $"İşlem anahtarı en çok {MovementRules.KeyLength} karakter olabilir.");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > PutawayRules.NoteLength)
        {
            return OperationProblem.Invalid("note", $"Not en çok {PutawayRules.NoteLength} karakter olabilir.");
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = PutawayRules.IdFor(companyId, request.IdempotencyKey);
        var source = request.SourceDocument ?? DocumentRef.None;
        if (await ExistingAsync(id, request.BranchId, source, cancellationToken) is { } existing)
        {
            return existing;
        }

        var branch = request.BranchId == Guid.Empty ? null : await branches.FindAsync(request.BranchId, cancellationToken);
        if (branch is null)
        {
            return OperationProblem.Invalid("branchId", "Lokasyon bulunamadı.");
        }

        if (!await access.CanOperateAsync(branch.Id, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage);
        }

        if (!source.IsNone && (source.Kind == DocumentKind.None || source.Id == Guid.Empty || source.Kind == DocumentKind.PutawayList))
        {
            return OperationProblem.Invalid("sourceDocument", SourceMessage);
        }

        var incoming = await IncomingItemsAsync(branch.Id, source, cancellationToken);
        var (wanted, problem) = await WantedAsync(request.Lines, incoming, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (wanted.Count == 0)
        {
            return OperationProblem.Invalid("lines", PutawayRules.NothingToShelveMessage);
        }

        if (wanted.Count > PutawayRules.MaxLines)
        {
            return TooManyLines();
        }

        var suggested = incoming.ToDictionary(i => new ProductCondition(i.ProductId, i.ConditionId), i => i.SuggestedBinId);
        var code = await db.NextPutawayCodeAsync(cancellationToken);
        db.PutawayLists.Add(new PutawayList
        {
            Id = id,
            CompanyId = companyId,
            Code = code,
            BranchId = branch.Id,
            SourceDocumentKind = source.Kind,
            SourceDocumentId = source.Id,
            Note = note,
        });
        db.PutawayListLines.AddRange(wanted.Select((w, i) => new PutawayListLine
        {
            Id = Guid.CreateVersion7(),
            ListId = id,
            LineNo = i + 1,
            ProductId = w.Key.ProductId,
            ConditionId = w.Key.ConditionId,
            PlannedQuantity = w.Quantity,
            SuggestedBinId = suggested.GetValueOrDefault(w.Key),
        }));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, PrimaryKey))
        {
            // A concurrent send of the same key won: answer with its list.
            db.ChangeTracker.Clear();
            return (await ExistingAsync(id, branch.Id, source, cancellationToken))!;
        }

        db.ChangeTracker.Clear();
        return new PutawayOutcome<PutawayDetail>(await ReadDetailAsync(id, cancellationToken), null, Created: true);
    }

    /// <summary>
    /// Listeyi kapat (K6): with a reason, by one who may operate at the location; what is left stays in Gelenler. Only an
    /// open list (as repaired against the ledger) closes; a closed one answers 409.
    /// </summary>
    public async Task<PutawayOutcome<PutawayDetail>> CloseAsync(Guid id, ClosePutawayRequest request, CancellationToken cancellationToken)
    {
        var (list, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!await access.CanOperateAsync(list!.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage);
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            return OperationProblem.Invalid("reason", PutawayRules.ReasonRequiredMessage);
        }

        if (reason.Length > PutawayRules.ReasonLength)
        {
            return OperationProblem.Invalid("reason", $"Gerekçe en çok {PutawayRules.ReasonLength} karakter olabilir.");
        }

        await RepairAsync(db.PutawayLists.Where(l => l.Id == id), cancellationToken, includeClosed: true);
        var now = clock.GetUtcNow();
        var closed = await db.PutawayLists
            .Where(l => l.Id == id && l.ClosedAt == null)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(l => l.ClosedAt, now)
                    .SetProperty(l => l.ClosedBy, user.UserId)
                    .SetProperty(l => l.CloseKind, PutawayCloseKind.ByUser)
                    .SetProperty(l => l.CloseReason, reason)
                    .SetProperty(l => l.UpdatedAt, now)
                    .SetProperty(l => l.UpdatedBy, user.UserId),
                cancellationToken);
        if (closed == 0)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, PutawayRules.ClosedMessage, "list");
        }

        return new PutawayOutcome<PutawayDetail>(await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>
    /// The list a key already opened, answered as it stands (403 at a location the caller may not see); 409 when the form
    /// names another location or source document, so the key was not that form's; null when none.
    /// </summary>
    private async Task<PutawayOutcome<PutawayDetail>?> ExistingAsync(Guid id, Guid branchId, DocumentRef source, CancellationToken cancellationToken)
    {
        var list = await db.PutawayLists.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (list is null)
        {
            return null;
        }

        if (!await access.CanViewAsync(list.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage);
        }

        if (list.BranchId != branchId || new DocumentRef(list.SourceDocumentKind, list.SourceDocumentId) != source)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
        }

        await RepairAsync(db.PutawayLists.Where(l => l.Id == id), cancellationToken, includeClosed: true);
        return new PutawayOutcome<PutawayDetail>(await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>The list as it stands: 404 when it does not exist, 403 at a location the caller may not see.</summary>
    private async Task<(PutawayList? List, OperationProblem? Problem)> VisibleAsync(Guid id, CancellationToken cancellationToken)
    {
        var list = await db.PutawayLists.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (list is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, NotFoundMessage));
        }

        return await access.CanViewAsync(list.BranchId, cancellationToken)
            ? (list, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
    }

    /// <summary>
    /// The lines a form asks for, checked against Gelenler (K2): none means everything available, in the order Gelenler is
    /// listed; otherwise every line names goods there once, with a stock quantity no more than is available.
    /// </summary>
    private async Task<(List<(ProductCondition Key, decimal Quantity)> Lines, OperationProblem? Problem)> WantedAsync(
        IReadOnlyList<PutawayLineRequest>? lines, IReadOnlyList<IncomingItem> incoming, CancellationToken cancellationToken)
    {
        if (lines is not { Count: > 0 })
        {
            return ([.. incoming.Where(i => i.Available > 0).Select(i => (new ProductCondition(i.ProductId, i.ConditionId), i.Available))], null);
        }

        if (lines.Count > PutawayRules.MaxLines)
        {
            return ([], TooManyLines());
        }

        var available = incoming.ToDictionary(i => new ProductCondition(i.ProductId, i.ConditionId));
        var products = await catalog.FindManyAsync([.. lines.Where(l => l is not null).Select(l => l.ProductId).Distinct()], cancellationToken);
        var seen = new HashSet<ProductCondition>();
        var wanted = new List<(ProductCondition, decimal)>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line is null)
            {
                return ([], OperationProblem.Invalid("lines", "Boş satır gönderilemez."));
            }

            var key = new ProductCondition(line.ProductId, line.ConditionId);
            if (!seen.Add(key))
            {
                return ([], OperationProblem.Invalid($"lines[{i}].productId", RepeatedLineMessage));
            }

            if (!available.TryGetValue(key, out var item) || item.Available <= 0 && item.InIncoming <= 0)
            {
                return ([], OperationProblem.Invalid($"lines[{i}].productId", NotInIncomingMessage));
            }

            if (StockQuantityRules.Check(line.Quantity) is { } quantityProblem)
            {
                return ([], OperationProblem.Invalid($"lines[{i}].quantity", quantityProblem));
            }

            if (products.TryGetValue(line.ProductId, out var product) && !product.BaseUnitAllowsFraction && decimal.Truncate(line.Quantity) != line.Quantity)
            {
                return ([], OperationProblem.Invalid($"lines[{i}].quantity", StockQuantityRules.WholeMessage));
            }

            if (line.Quantity > item.Available)
            {
                return ([], new OperationProblem(
                    StatusCodes.Status400BadRequest,
                    $"Gelenler'de listeye alınabilecek {Amount(item.Available)} var, {Amount(line.Quantity)} istendi.",
                    $"lines[{i}].quantity",
                    item.Available));
            }

            wanted.Add((key, line.Quantity));
        }

        return (wanted, null);
    }

    private static OperationProblem TooManyLines() => OperationProblem.Invalid("lines", $"Bir listede en çok {PutawayRules.MaxLines} satır olur.");

    private static string Amount(decimal quantity) => quantity.ToString("0.###", Turkish);
}
