using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// Why an operation wrote nothing, as the endpoint answers it: a field with its message (400), no right (403), nothing
/// there (404), or a conflict (409: stock short, with <see cref="Available"/>, or a key reused, or stock moving).
/// </summary>
internal sealed record OperationProblem(int Status, string Message, string? Field = null, decimal? Available = null)
{
    /// <summary>The orders that hold the goods, when the operation would have taken goods allocated to them (T2-03, K10).</summary>
    public IReadOnlyList<AllocatedOrder>? Orders { get; init; }

    public static OperationProblem Invalid(string field, string message) => new(StatusCodes.Status400BadRequest, message, field);

    public static OperationProblem Invalid((string Field, string Message) problem) => Invalid(problem.Field, problem.Message);

    public IResult ToHttp() => Status switch
    {
        StatusCodes.Status400BadRequest when Available is { } available => Results.ValidationProblem(
            new Dictionary<string, string[]> { [Field ?? string.Empty] = [Message] },
            extensions: new Dictionary<string, object?> { ["available"] = available }),
        StatusCodes.Status400BadRequest => ApiProblems.Validation(Field ?? string.Empty, Message),
        StatusCodes.Status403Forbidden => Field is { } field ? ApiProblems.Forbidden(Message, field) : ApiProblems.Forbidden(Message),
        StatusCodes.Status404NotFound => Results.Problem(statusCode: Status, title: Message, detail: Message),
        _ => Results.Problem(
            statusCode: Status,
            title: Message,
            detail: Message,
            extensions: Orders is null
                ? new Dictionary<string, object?> { ["field"] = Field, ["available"] = Available }
                : new Dictionary<string, object?> { ["field"] = Field, ["available"] = Available, ["orders"] = Orders }),
    };
}

/// <summary>Either what the operation wrote or why it wrote nothing.</summary>
internal sealed record OperationOutcome(StockOperationResult? Result, OperationProblem? Problem)
{
    public static implicit operator OperationOutcome(StockOperationResult result) => new(result, null);

    public static implicit operator OperationOutcome(OperationProblem problem) => new(null, problem);

    public IResult ToHttp() => Problem is { } problem ? problem.ToHttp() : Results.Ok(Result);
}

/// <summary>A form turned into a posting: the request for the engine, who posts it, and the location it happens at.</summary>
internal sealed record PreparedOperation(PostingRequest Request, PostingActor Actor, Guid BranchId);

/// <summary>The movement an idempotency key wrote: its kind, the document it names and the reason text it recorded.</summary>
internal sealed record KeyedMovement(Guid Id, MovementKind Kind, DocumentKind DocumentKind, Guid DocumentId, string? Reason = null);

/// <summary>
/// The stock forms of issue 11 on top of the posting engine (ADR 0007). One path for every operation, steered by its
/// row in <see cref="OperationRules"/>: the form's shape is checked, the reason, customer, supplier and location are
/// resolved, a price is kept only for one who may record it (otherwise dropped without a word), the areas the
/// operation names (Hasarlı, Ayrılanlar) are found at the location, and the engine posts. Its answer never carries a
/// price or a cost.
/// </summary>
internal sealed partial class StockOperations(
    IStockPosting posting,
    InventoryDbContext db,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    ICurrentUser user,
    IHttpContextAccessor http,
    IAuthorizationService authorization,
    ICompanyDirectory company,
    TimeProvider clock)
{
    public const string NotCustomerMessage = "Müşteri olarak işaretli bir cari seçin.";

    public const string UntrackedConditionMessage = "Bu kartta muhafaza durumu takip edilmiyor.";

    public const string ReasonNotFoundMessage = "Gerekçe bulunamadı ya da bu işlem için kullanılmıyor.";

    public const string SupplierMessage = "Tedarikçi, tedarikçi olarak işaretli, aktif bir cari olmalı.";

    public async Task<OperationOutcome> RunAsync(StockOperation operation, StockOperationRequest request, CancellationToken cancellationToken)
    {
        // Without one a form sent twice, after a lost answer, would be two movements (T1-18).
        if (PickListService.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        var keyed = await FindKeyedAsync(request.IdempotencyKey, cancellationToken);
        var prepared = await PrepareAsync(OperationRules.For(operation), request, default, cancellationToken, keyed is not null, keyed?.Reason);
        return prepared.Problem is { } problem ? problem : await PostAsync(prepared.Value!, cancellationToken);
    }

    /// <summary>Whether the calling user holds a permission (on the channel of this request).</summary>
    public async Task<bool> MayAsync(string permission) =>
        http.HttpContext?.User is { } principal && (await authorization.AuthorizeAsync(principal, PermissionPolicy.For(permission))).Succeeded;

    /// <summary>
    /// The movement a key already wrote, or null. A form sent again under its key is answered by the engine from that
    /// movement (the same body: the first result; another body: 409), so it is not held to what changed since (review 11,
    /// M2): a reason retired, a customer made passive or Ayrılanlar turned off meanwhile does not refuse it.
    /// </summary>
    public async Task<KeyedMovement?> FindKeyedAsync(string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        return await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.IdempotencyKey == key)
            .Select(m => new KeyedMovement(m.Id, m.Kind, m.DocumentKind, m.DocumentId, m.Reason))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>Posts a prepared operation and turns the engine's answer into the endpoint's.</summary>
    public async Task<OperationOutcome> PostAsync(PreparedOperation prepared, CancellationToken cancellationToken)
    {
        var outcome = await posting.PostAsync(prepared.Request, prepared.Actor, cancellationToken);
        if (outcome.Posted is not { } posted)
        {
            return FromFailure(outcome.Failure!);
        }

        var result = ToResult(posted);
        if (!SalePriceRules.Corrects(prepared.Request.Kind))
        {
            return result;
        }

        // Read back rather than remembered: the same form sent again did not run the step and names the first slip.
        var note = await db.DeliveryNotes.AsNoTracking().Where(n => n.MovementId == posted.MovementId)
            .Select(n => new { n.Id, n.Code }).SingleOrDefaultAsync(cancellationToken);
        return note is null ? result : result with { DeliveryNoteId = note.Id, DeliveryNoteCode = note.Code };
    }

    /// <summary>
    /// What a form carries that its movement does not keep, as one text for the key's hash. A single part reads as it always
    /// did, so the forms written before there were several still match.
    /// </summary>
    public static string? Fingerprint(params string?[] parts)
    {
        var present = parts.Where(p => p is not null).ToList();
        return present.Count == 0 ? null : string.Join(';', present);
    }

    /// <summary>
    /// Checks a form and builds its posting; <paramref name="document"/> is the document the target area carries (a
    /// reservation). Nothing is written here. A form <paramref name="replaying"/> its key is built as it was the first
    /// time and not held to today's state (a reason retired, a customer or supplier made passive, Ayrılanlar turned off):
    /// the engine answers it from the movement the key wrote, or refuses another body under the key.
    /// A replay carries the reason text its key recorded (<paramref name="storedReason"/>), so a reason renamed since
    /// does not turn the same form into another body (review 11 fix round, R1).
    /// <paramref name="documentPrices"/>: the prices are the document's, not the caller's, and are written whoever sends the
    /// form (T2-04, K16); they are per base unit and so have more decimals than a typed one (<see cref="BasePrice"/>).
    /// </summary>
    public async Task<(PreparedOperation? Value, OperationProblem? Problem)> PrepareAsync(
        OperationSpec spec, StockOperationRequest request, DocumentRef document, CancellationToken cancellationToken, bool replaying = false,
        string? storedReason = null, bool documentPrices = false)
    {
        if (OperationRules.Check(spec, request) is { } shape)
        {
            return (null, OperationProblem.Invalid(shape));
        }

        // Deliver comes only from the order's own endpoint; a slip says who took the goods, nothing else does (T2-04, K15).
        var hasSlip = SalePriceRules.Corrects(spec.Kind);
        var receivedBy = DeliveryNoteRules.ReceivedBy(request.ReceivedBy);
        if ((receivedBy is not null && !hasSlip ? DeliveryNoteRules.NotASaleMessage : DeliveryNoteRules.CheckReceivedBy(receivedBy)) is { } receiver)
        {
            return (null, OperationProblem.Invalid("receivedBy", receiver));
        }

        string? reasonText = null;
        if (request.ReasonId is { } reasonId)
        {
            var reason = await db.StockReasons.AsNoTracking()
                .SingleOrDefaultAsync(r => r.Id == reasonId && (r.IsActive || replaying) && r.Scope == spec.ReasonScope, cancellationToken);
            if (reason is null)
            {
                return (null, OperationProblem.Invalid("reasonId", ReasonNotFoundMessage));
            }

            if (!replaying && StockReasonRules.CheckNote(reason.RequiresNote, reason.Name, request.Note) is { } note)
            {
                return (null, OperationProblem.Invalid(note));
            }

            reasonText = replaying && storedReason is not null ? storedReason : StockReasonRules.Text(reason.Name, request.Note);
        }

        if (spec.Customer != FieldRule.Forbidden && request.PartyId is { } partyId && !replaying)
        {
            var party = await parties.FindAsync(partyId, cancellationToken);
            if (party is null)
            {
                return (null, OperationProblem.Invalid("partyId", "Cari bulunamadı."));
            }

            if (!party.IsCustomer)
            {
                return (null, OperationProblem.Invalid("partyId", NotCustomerMessage));
            }

            if (!party.IsActive)
            {
                return (null, OperationProblem.Invalid("partyId", "Pasif bir cari seçilemez."));
            }
        }

        if (request.SupplierId is { } supplierId && !replaying && await parties.FindAsync(supplierId, cancellationToken) is not { IsSupplier: true, IsActive: true })
        {
            return (null, OperationProblem.Invalid("supplierId", SupplierMessage));
        }

        var place = await ResolveLocationAsync(request, cancellationToken);
        if (place.Problem is { } placeProblem)
        {
            return (null, placeProblem);
        }

        var branch = await branches.FindAsync(place.BranchId, cancellationToken);
        if (branch is null)
        {
            return (null, OperationProblem.Invalid("branchId", "Lokasyon bulunamadı."));
        }

        // Goods come back out of Hasarlı alone, so it is named: while it is counted the form is told so (T2-10, K4).
        var damaged = spec.Source == SourceRule.Damaged
            ? await db.Bins.AsNoTracking().Where(b => b.BranchId == branch.Id && b.Kind == BinKind.Damaged).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(cancellationToken)
            : null;
        Guid? area = null;
        if (spec.Target is TargetRule.Damaged or TargetRule.Reserved)
        {
            if (spec.Target == TargetRule.Reserved && !branch.HasReservedArea && !replaying)
            {
                return (null, OperationProblem.Invalid("branchId", ReservationRules.ClosedAreaMessage));
            }

            var kind = spec.Target == TargetRule.Damaged ? BinKind.Damaged : BinKind.Reserved;
            area = await db.Bins.AsNoTracking().Where(b => b.BranchId == branch.Id && b.Kind == kind).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(cancellationToken);
            if (area is null)
            {
                return (null, OperationProblem.Invalid("branchId", "Bu lokasyonun alanı bulunamadı."));
            }
        }

        if (spec.Operation == StockOperation.ConditionChange && await UntrackedLineAsync(request, cancellationToken) is { } untracked)
        {
            return (null, OperationProblem.Invalid($"lines[{untracked}].productId", UntrackedConditionMessage));
        }

        var mayRecordPrice = false;
        var mayRecordCost = false;
        if (spec.Price != FieldRule.Forbidden && request.Lines.Any(l => l.UnitPrice is not null))
        {
            var principal = http.HttpContext?.User;
            mayRecordPrice = documentPrices || principal is not null && (await authorization.AuthorizeAsync(principal, PermissionPolicy.For(InventoryPermissions.PriceView))).Succeeded;
            mayRecordCost = principal is not null && (await authorization.AuthorizeAsync(principal, PermissionPolicy.For(InventoryPermissions.CostView))).Succeeded;
        }

        var mayRecord = MovementRules.PriceIsCost(spec.Kind) ? mayRecordCost : mayRecordPrice;
        var lines = new List<PostingLine>(request.Lines.Count);
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            LinePrice? price = null;
            if (mayRecord && line.UnitPrice is { } unitPrice)
            {
                if (CurrencyRules.Check(unitPrice, line.Currency, line.Rate, documentPrices) is { } priceProblem)
                {
                    return (null, OperationProblem.Invalid($"lines[{i}].{priceProblem.Field}", priceProblem.Message));
                }

                price = new LinePrice(unitPrice, CurrencyRules.Normalize(line.Currency), line.Rate, documentPrices);
            }

            lines.Add(new PostingLine(
                line.ProductId,
                line.Quantity,
                line.UnitId,
                Source(spec, line, branch.Id, document, damaged),
                Target(spec, line, area, document),
                spec.EntryFields ? new NewBatch(line.ReceiptDate, line.LotNo, request.SupplierId) : null,
                price));
        }

        var postingRequest = new PostingRequest(
            spec.Kind,
            lines,
            request.IdempotencyKey,
            reasonText,
            spec.Customer == FieldRule.Forbidden ? null : request.PartyId,
            document,
            request.Note,
            // The reason counts by its id: its text is what the key recorded on a replay (R1), so another reason under the
            // key still differs. Who took the goods stands on the slip only.
            Fingerprint: Fingerprint(
                request.ReasonId is { } chosen ? "reason:" + chosen.ToString("N") : null,
                receivedBy is null ? null : "receivedBy:" + receivedBy),
            NewDocument: hasSlip
                ? DeliveryNoteWriter.Step(
                    await company.GetCompanyIdAsync(cancellationToken), branch.Id, request.PartyId!.Value, document.IsNone ? null : document.Id,
                    receivedBy, user.UserId, clock)
                : null,
            OverrideAllocation: request.OverrideAllocation);
        var mayOverride = request.OverrideAllocation && await MayAsync(InventoryPermissions.AllocationOverride);
        return (new PreparedOperation(postingRequest, new PostingActor(user.UserId ?? Guid.Empty, mayRecordPrice, mayRecordCost, mayOverride), branch.Id), null);
    }

    /// <summary>
    /// The one location of the form: the one it names, or the one of its bins. Every bin must exist and stand there
    /// (between locations goods go by Transfer, T2).
    /// </summary>
    private async Task<(Guid BranchId, OperationProblem? Problem)> ResolveLocationAsync(StockOperationRequest request, CancellationToken cancellationToken)
    {
        var named = request.Lines.SelectMany(l => new[] { l.FromBinId, l.ToBinId }).OfType<Guid>().Distinct().ToList();
        var bins = await db.Bins.AsNoTracking().Where(b => named.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.BranchId, cancellationToken);
        var branchId = request.BranchId;
        for (var i = 0; i < request.Lines.Count; i++)
        {
            foreach (var (field, binId) in new[] { ("fromBinId", request.Lines[i].FromBinId), ("toBinId", request.Lines[i].ToBinId) })
            {
                if (binId is not { } id)
                {
                    continue;
                }

                if (!bins.TryGetValue(id, out var binBranch))
                {
                    return (default, OperationProblem.Invalid($"lines[{i}].{field}", "Raf bulunamadı."));
                }

                branchId ??= binBranch;
                if (binBranch != branchId)
                {
                    return (default, OperationProblem.Invalid($"lines[{i}].{field}", MovementRules.CrossBranchMessage));
                }
            }
        }

        return branchId is { } branch ? (branch, null) : (default, OperationProblem.Invalid("branchId", OperationRules.LocationRequiredMessage));
    }

    /// <summary>The first line whose card does not track the storage condition; null when every card does.</summary>
    private async Task<int?> UntrackedLineAsync(StockOperationRequest request, CancellationToken cancellationToken)
    {
        var products = await catalog.FindManyAsync([.. request.Lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        for (var i = 0; i < request.Lines.Count; i++)
        {
            if (products.TryGetValue(request.Lines[i].ProductId, out var product) && !product.TracksStorageCondition)
            {
                return i;
            }
        }

        return null;
    }

    private static StockSource? Source(OperationSpec spec, OperationLine line, Guid branchId, DocumentRef document, Guid? damaged) => spec.Source switch
    {
        SourceRule.None => null,
        SourceRule.Reserved when line.FromBinId is null => new StockSource(branchId, null, line.FromBatchId, line.FromConditionId, document),
        SourceRule.Bin => new StockSource(null, line.FromBinId, line.FromBatchId, line.FromConditionId),

        SourceRule.Damaged when line.FromBinId is null && damaged is not null => new StockSource(null, damaged, line.FromBatchId, line.FromConditionId),

        // Without a bin the smart pick chooses at the location, among shelves and Gelenler.
        _ => new StockSource(line.FromBinId is null ? branchId : null, line.FromBinId, line.FromBatchId, line.FromConditionId),
    };

    private static StockTarget? Target(OperationSpec spec, OperationLine line, Guid? area, DocumentRef document) => spec.Target switch
    {
        TargetRule.None => null,
        TargetRule.Bin => new StockTarget(line.ToBinId!.Value, line.ToConditionId),
        TargetRule.SameBin => new StockTarget(line.FromBinId!.Value, line.ToConditionId),
        TargetRule.Damaged => new StockTarget(area!.Value),
        _ => new StockTarget(area!.Value, null, document),
    };

    internal static StockOperationResult ToResult(PostedMovement posted) =>
        new(posted.MovementId, posted.AlreadyPosted, [.. posted.Lines.Select(l =>
            new OperationResultLine(l.LineNo, l.ProductId, l.Quantity, l.FromBinId, l.ToBinId, l.BatchId, l.FromConditionId, l.ToConditionId))]);

    /// <summary>The engine's refusal in the form's words: its line fields are renamed to the form's (<c>to</c> → <c>toBinId</c>).</summary>
    public static OperationProblem FromFailure(PostingFailure failure)
    {
        var field = FormField(failure.Field);
        return failure.Code switch
        {
            PostingFailureCode.Invalid => OperationProblem.Invalid(field ?? string.Empty, failure.Message),
            PostingFailureCode.NotFound when field is not null => OperationProblem.Invalid(field, failure.Message),
            PostingFailureCode.NotFound => new OperationProblem(StatusCodes.Status404NotFound, failure.Message),
            PostingFailureCode.Forbidden => new OperationProblem(StatusCodes.Status403Forbidden, failure.Message, field),
            _ => new OperationProblem(StatusCodes.Status409Conflict, failure.Message, field, failure.Available) { Orders = failure.Orders },
        };
    }

    private static string? FormField(string? field)
    {
        if (field is null)
        {
            return null;
        }

        var match = LineFieldPattern().Match(field);
        if (!match.Success)
        {
            return field == "reason" ? "note" : field;
        }

        var name = match.Groups["name"].Value switch
        {
            "from" => "fromBinId",
            "to" => "toBinId",
            "conditionId" => "toConditionId",
            "price" => "unitPrice",
            "batch" => "lotNo",
            "supplierId" => null,
            var other => other,
        };
        return name is null ? "supplierId" : $"lines[{match.Groups["index"].Value}].{name}";
    }

    [GeneratedRegex(@"^lines\[(?<index>\d+)\]\.(?<name>\w+)$")]
    private static partial Regex LineFieldPattern();
}
