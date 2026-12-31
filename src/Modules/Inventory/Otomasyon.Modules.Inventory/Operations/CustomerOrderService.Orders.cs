using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Notifications;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Opening an order (Sipariş, T2-03) and adding products to it, and what every operation without a movement shares.</summary>
internal sealed partial class CustomerOrderService
{
    public const string ChangedMessage = "Sipariş değişti, yenileyin.";

    public const string VersionRequiredMessage = "Siparişin okunan sürümü gerekli.";

    public const string PriceChangeForbiddenMessage = "Yazılmış fiyatı değiştirme yetkiniz yok.";

    public const string OrderClosedMessage = "Bu sipariş kapandı.";

    public const string OrdersOnlyMessage = "Bu işlem yalnız siparişte yapılır; ayırmayı önce siparişe dönüştürün.";

    public const string NoShelfMessage = "Siparişte raf, parti ya da muhafaza seçilmez; mal toplanırken seçilir.";

    public const string DeliveryOnReservationMessage = "Teslim tarihi yalnız siparişte olur; ayırmanın son günü vardır.";

    /// <summary>A line of an order's form with its card: the quantity in base units, the unit and quantity as entered, the price kept.</summary>
    private sealed record WantedLine(int Index, ProductInfo Product, decimal Quantity, Guid? UnitId, decimal? Entered, LinePrice? Price);

    /// <summary>The price agreed for a reservation's product, per the unit of the line it came with.</summary>
    private sealed record AgreedPrice(int Index, Guid ProductId, Guid? UnitId, LinePrice Price)
    {
        /// <summary>The unit as the form named it, for the body under its key; <see cref="UnitId"/> is null for the base unit.</summary>
        public Guid? SentUnitId { get; init; }

        public Guid? BaseUnitId { get; init; }
    }

    /// <summary>An operation found the order with a product it had not locked; the attempt starts over with it.</summary>
    private sealed class OrderMoved : Exception;

    /// <summary>
    /// Opens an order: nothing moves; what is free is allocated to its lines and the rest waits, however little there is
    /// (K11, K12). Id, key and history as for every order form. With <see cref="CreateOrderRequest.SourceBranchId"/> all of it is
    /// asked from that location instead (T2-08, K9): the order, its transfer and what that has allocated there are written together.
    /// </summary>
    private async Task<OrderOutcome> CreateOrderAsync(CreateOrderRequest request, string? note, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = ReservationRules.IdFor(companyId, request.IdempotencyKey!);
        // The sender goes into the hash only when there is one, so what an older client sent keeps its hash.
        var hash = OrderRequestHash.Compute("create", id,
            [request.BranchId, request.PartyId, request.Priority, request.DeliveryDate, note, request.ExpiresAt, .. HashOf(request.Lines),
                .. request.SourceBranchId is { } sender ? new object?[] { "source", sender } : []]);
        var transferId = TransferRules.FetchIdFor(companyId, request.IdempotencyKey!);
        if (await ReplayAsync(companyId, request.IdempotencyKey!, id, hash, cancellationToken) is { } replay)
        {
            return await FetchedAsync(replay);
        }

        if (request.ExpiresAt is not null)
        {
            return OperationProblem.Invalid("expiresAt", ReservationRules.NoExpiryMessage);
        }

        if (OrderRules.CheckDeliveryDate(request.DeliveryDate, IstanbulDate.Today(clock)) is { } wrongDay)
        {
            return OperationProblem.Invalid("deliveryDate", wrongDay);
        }

        if (request.BranchId == Guid.Empty)
        {
            return OperationProblem.Invalid("branchId", OperationRules.LocationRequiredMessage);
        }

        if (await branches.FindAsync(request.BranchId, cancellationToken) is null)
        {
            return OperationProblem.Invalid("branchId", "Lokasyon bulunamadı.");
        }

        if (!await access.CanOperateAsync(request.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoChangeMessage);
        }

        if (await CheckCustomerAsync(request.PartyId, cancellationToken) is { } wrongParty)
        {
            return wrongParty;
        }

        if (request.SourceBranchId is { } named && await CheckSourceAsync(named, request.BranchId, cancellationToken) is { } wrongSource)
        {
            return wrongSource;
        }

        var (wanted, problem) = await ResolveLinesAsync(request.Lines, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        string? code = null;
        string? transferCode = null;
        var form = new OrderForm(user.UserId ?? Guid.Empty, clock.GetUtcNow(), request.IdempotencyKey!, hash);
        var refused = await WriteAsync(
            _ => Task.FromResult(wanted!.Select(w => (request.BranchId, w.Product.Id))
                .Concat(request.SourceBranchId is { } from ? wanted!.Select(w => (from, w.Product.Id)) : [])),
            async (_, ct) =>
            {
                var order = new CustomerOrder
                {
                    Id = id,
                    CompanyId = companyId,
                    Code = string.Empty,
                    Type = CustomerOrderType.Order,
                    DocumentKind = DocumentKind.CustomerOrder,
                    Priority = request.Priority,
                    BranchId = request.BranchId,
                    PartyId = request.PartyId,
                    DeliveryDate = request.DeliveryDate,
                    Note = note,
                };
                var work = await OrderWork.LoadAsync(db, order, form, wanted!.Select(w => w.Product.Id), isNew: true, ct);
                work.Record(OrderEventKind.Created);
                foreach (var line in wanted!)
                {
                    Add(work, line);
                    if (request.SourceBranchId is null)
                    {
                        work.Allocate(line.Product.Id);
                    }
                }

                // Of a passive card nothing may be left waiting; what another location is asked for is there, or it is refused.
                List<AskedLine> asked = [.. wanted!.Select(w => new AskedLine(w.Index, w.Product.Id, w.Quantity))];
                if ((request.SourceBranchId is { } at ? await ShortAtAsync(at, asked, ct) : PassiveWaits(work, wanted!)) is { } tooMuch)
                {
                    return tooMuch;
                }

                // Drawn when nothing can refuse the order any more (B-10).
                order.Code = code ??= await db.NextOrderCodeAsync(ct);
                if (request.SourceBranchId is not { } source)
                {
                    await work.SaveAsync(settle: true, ct);
                    if (order.Priority == OrderPriority.Urgent)
                    {
                        await TellUrgentAsync(order, ct);
                    }

                    return null;
                }

                Ask(work, transferId, transferCode ??= await db.NextTransferCodeAsync(ct), source, asked);
                await work.SaveAsync(settle: true, ct);
                await AllocateAtAsync(source, asked, ct);
                if (order.Priority == OrderPriority.Urgent)
                {
                    await TellUrgentAsync(order, ct);
                    await TellUrgentRequestAsync(transferId, source, ct);
                }

                return null;
            },
            id, isNew: true, cancellationToken);
        // Once written, a caller who hangs up stops nothing: the sender's list is opened and the live signals of the answer go out.
        return refused is null
            ? await FetchedAsync(await AnsweredAsync(id, null, created: true, CancellationToken.None))
            : await ReplayAsync(companyId, request.IdempotencyKey!, id, hash, cancellationToken) is { } winner ? await FetchedAsync(winner)
            : refused;

        async Task<OrderOutcome> FetchedAsync(OrderOutcome outcome)
        {
            if (request.SourceBranchId is null || outcome.Result is null)
            {
                return outcome;
            }

            await OpenListAsync(transferId, request.IdempotencyKey!);
            return Of(outcome, transferId);
        }
    }

    /// <summary>Adds products to an open order: a product already there wants that much more; what is free is allocated.</summary>
    private async Task<OrderOutcome> AddToOrderAsync(Guid id, AddOrderLinesRequest request, CancellationToken cancellationToken)
    {
        // The form was filled for a reservation that is an order by now, or for an order read long ago: read it again.
        if (request.Version is not { Length: > 0 } && !await IsEventKeyAsync(request.IdempotencyKey, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status409Conflict, ChangedMessage, "version");
        }

        return await ChangeAsync(id, "add", request.IdempotencyKey, request.Version, HashOf(request.Lines), ordersOnly: true, async (order, form) =>
        {
            if (await CheckCustomerAsync(order.PartyId, cancellationToken) is { } wrongParty)
            {
                return wrongParty;
            }

            var (wanted, problem) = await ResolveLinesAsync(request.Lines, cancellationToken);
            var mayChangePrice = problem is null && wanted!.Any(w => w.Price is not null) && await operations.MayAsync(InventoryPermissions.PriceChange);
            return problem ?? await WriteAsync(order, form, request.Version!, wanted!.Select(w => w.Product.Id), work =>
            {
                foreach (var line in wanted!)
                {
                    var before = work.Lines.GetValueOrDefault(line.Product.Id)?.Quantity;
                    if (Overwrites(work.Lines.GetValueOrDefault(line.Product.Id), line.UnitId, line.Product.BaseUnitId, line.Price))
                    {
                        if (!mayChangePrice)
                        {
                            return new OperationProblem(StatusCodes.Status403Forbidden, PriceChangeForbiddenMessage, $"lines[{line.Index}].unitPrice");
                        }

                        work.Record(OrderEventKind.HeaderChanged, line.Product.Id, note: PriceNote(PriceOf(work.Lines[line.Product.Id]), line.Price));
                    }

                    Add(work, line);
                    work.Record(before is null ? OrderEventKind.LinesAdded : OrderEventKind.QuantityChanged, line.Product.Id, before, work.Lines[line.Product.Id].Quantity);
                    work.Allocate(line.Product.Id);
                }

                return work.Lines.Count > OrderLimits.MaxLines
                    ? OperationProblem.Invalid("lines", TooManyLinesMessage)
                    : PassiveWaits(work, wanted!);
            }, cancellationToken);
        }, cancellationToken);
    }

    private static readonly string TooManyLinesMessage = $"Bir siparişte en çok {OrderLimits.MaxLines} ürün olabilir.";

    /// <summary>Puts a form's line on the order: more of a product it has, or a new line; a price written replaces the old one (K3).</summary>
    private static void Add(OrderWork work, WantedLine wanted)
    {
        var line = work.LineOf(wanted.Product.Id);
        // What was typed so far; nothing on a new line or one that was taken off the order, null when it says no whole number of units.
        var typed = line.Quantity is null or 0m ? 0m : line.EnteredUnitId == wanted.UnitId ? line.EnteredQuantity : null;
        // The unit stays the one its price is for, unless a new price comes with another unit.
        if (wanted.Price is not null || line.UnitPrice is null)
        {
            line.EnteredUnitId = wanted.UnitId;
        }

        line.EnteredQuantity = line.EnteredUnitId == wanted.UnitId ? typed + wanted.Entered : null;
        line.Quantity = (line.Quantity ?? 0m) + wanted.Quantity;
        SetPrice(line, wanted.Price);
    }

    /// <summary>Whether a price written while adding a product would replace another one the line has (K26); one per another unit is another price. A line may name the base unit by its id, a form's unit is null then.</summary>
    private static bool Overwrites(CustomerOrderLine? line, Guid? unitId, Guid? baseUnitId, LinePrice? price) =>
        line is not null && price is not null && PriceOf(line) is { } old
        && ((line.EnteredUnitId == baseUnitId ? null : line.EnteredUnitId) != unitId || old != price);

    private static void SetPrice(CustomerOrderLine line, LinePrice? price)
    {
        if (price is not null)
        {
            (line.UnitPrice, line.Currency, line.Rate) = (price.UnitPrice, price.Currency, price.Rate);
        }
    }

    /// <summary>A passive card takes no new stock, so nothing of it may be left waiting (K12): only what is there can be ordered.</summary>
    private static OperationProblem? PassiveWaits(OrderWork work, IReadOnlyList<WantedLine> wanted)
    {
        foreach (var line in wanted)
        {
            if (!line.Product.IsActive && work.Waiting(line.Product.Id) is > 0 and var waiting)
            {
                var most = Math.Max(0m, line.Quantity - waiting);
                return new OperationProblem(
                    StatusCodes.Status400BadRequest, $"Pasif karta yeni mal gelmez: en çok {Amount(most)} istenebilir.", $"lines[{line.Index}].quantity", most);
            }
        }

        return null;
    }

    private static string Amount(decimal quantity) => quantity.ToString("0.###", Turkish);

    /// <summary>
    /// The lines of an order's form with their cards, one per product (a product named twice adds up, the last price
    /// stands): the card exists and is not serial-tracked, the unit is one of its units, the quantity suits it.
    /// </summary>
    private async Task<(List<WantedLine>? Lines, OperationProblem? Problem)> ResolveLinesAsync(
        IReadOnlyList<OperationLine>? lines, CancellationToken cancellationToken)
    {
        if (lines is not { Count: > 0 })
        {
            return (null, OperationProblem.Invalid("lines", "En az bir satır girin."));
        }

        if (lines.Count > OrderLimits.MaxLines)
        {
            return (null, OperationProblem.Invalid("lines", TooManyLinesMessage));
        }

        if (lines.Any(l => l is null))
        {
            return (null, OperationProblem.Invalid("lines", "Boş satır gönderilemez."));
        }

        var mayPrice = lines.Any(l => l.UnitPrice is not null) && await operations.MayAsync(InventoryPermissions.PriceView);
        var products = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var factors = lines.Any(l => l.UnitId is not null)
            ? await catalog.GetUnitFactorsAsync([.. lines.Where(l => l.UnitId is not null).Select(l => l.ProductId).Distinct()], cancellationToken)
            : new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>();
        var wanted = new List<WantedLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            (List<WantedLine>?, OperationProblem?) Wrong(string field, string message) => (null, OperationProblem.Invalid($"lines[{i}].{field}", message));

            if (line.ProductId == Guid.Empty)
            {
                return Wrong("productId", "Ürünü seçin.");
            }

            if (!products.TryGetValue(line.ProductId, out var product))
            {
                return Wrong("productId", "Stok kartı bulunamadı.");
            }

            if (product.TrackingType == TrackingType.Serial)
            {
                return Wrong("productId", StockPosting.SerialMessage);
            }

            if (line.FromBinId is not null || line.ToBinId is not null || line.FromBatchId is not null || line.FromConditionId is not null || line.ToConditionId is not null)
            {
                return Wrong("fromBinId", NoShelfMessage);
            }

            if (StockQuantityRules.Check(line.Quantity) is { } wrongQuantity)
            {
                return Wrong("quantity", wrongQuantity);
            }

            var unitId = line.UnitId == product.BaseUnitId ? null : line.UnitId;
            var factor = 1m;
            if (unitId is { } unit && !(factors.TryGetValue(product.Id, out var units) && units.TryGetValue(unit, out factor)))
            {
                return Wrong("unitId", "Bu ürün bu birimi kullanmıyor.");
            }

            var (quantity, wrongBase) = StockQuantityRules.ToBase(line.Quantity, factor, product.BaseUnitAllowsFraction);
            if (wrongBase is not null)
            {
                return Wrong("quantity", wrongBase);
            }

            LinePrice? price = null;
            if (mayPrice && line.UnitPrice is { } unitPrice)
            {
                if (CurrencyRules.Check(unitPrice, line.Currency, line.Rate) is { } wrongPrice)
                {
                    return Wrong(wrongPrice.Field, wrongPrice.Message);
                }

                price = new LinePrice(unitPrice, CurrencyRules.Normalize(line.Currency), line.Rate);
            }

            wanted.Add(new WantedLine(i, product, quantity, unitId, unitId is null ? null : line.Quantity, price));
        }

        return ([.. wanted.GroupBy(w => w.Product.Id).Select(Merged)], null);
    }

    private static WantedLine Merged(IGrouping<Guid, WantedLine> same)
    {
        var last = same.LastOrDefault(w => w.Price is not null) ?? same.Last();
        return same.Count() == 1
            ? last
            : last with
            {
                Index = same.First().Index,
                Quantity = same.Sum(w => w.Quantity),
                Entered = same.All(w => w.UnitId == last.UnitId && w.Entered is not null) ? same.Sum(w => w.Entered) : null,
            };
    }

    private async Task<OperationProblem?> CheckCustomerAsync(Guid partyId, CancellationToken cancellationToken) =>
        partyId == Guid.Empty ? OperationProblem.Invalid("partyId", OperationRules.CustomerRequiredMessage)
        : await parties.FindAsync(partyId, cancellationToken) is not { } party ? OperationProblem.Invalid("partyId", "Cari bulunamadı.")
        : !party.IsCustomer ? OperationProblem.Invalid("partyId", StockOperations.NotCustomerMessage)
        : !party.IsActive ? OperationProblem.Invalid("partyId", "Pasif bir cari seçilemez.")
        : null;

    /// <summary>
    /// Takes the prices off a reservation's lines: they are kept with the document, not on the Reserve movement. Dropped
    /// without a word for a user who may not record prices, like everywhere.
    /// </summary>
    private async Task<(IReadOnlyList<OperationLine> Lines, List<AgreedPrice> Prices, OperationProblem? Problem)> TakePricesAsync(
        IReadOnlyList<OperationLine>? lines, CancellationToken cancellationToken)
    {
        if (lines is null || lines.All(l => l is null || (l.UnitPrice is null && l.Currency is null && l.Rate is null)))
        {
            return (lines!, [], null);
        }

        var prices = new List<AgreedPrice>();
        if (await operations.MayAsync(InventoryPermissions.PriceView))
        {
            var products = await catalog.FindManyAsync([.. lines.Where(l => l?.UnitPrice is not null).Select(l => l.ProductId).Distinct()], cancellationToken);
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i] is not { UnitPrice: { } unitPrice } line)
                {
                    continue;
                }

                if (CurrencyRules.Check(unitPrice, line.Currency, line.Rate) is { } wrong)
                {
                    return (lines, prices, OperationProblem.Invalid($"lines[{i}].{wrong.Field}", wrong.Message));
                }

                var baseUnitId = products.GetValueOrDefault(line.ProductId)?.BaseUnitId;
                prices.Add(new AgreedPrice(
                    i, line.ProductId, line.UnitId == baseUnitId ? null : line.UnitId, new LinePrice(unitPrice, CurrencyRules.Normalize(line.Currency), line.Rate))
                {
                    SentUnitId = line.UnitId, BaseUnitId = baseUnitId,
                });
            }
        }

        return ([.. lines.Select(l => l is null ? null! : l with { UnitPrice = null, Currency = null, Rate = null })], prices, null);
    }

    /// <summary>What prices add to a reservation form's body under its key; nothing without any, so every hash of before stays (K16).</summary>
    private static string? PriceFingerprint(List<AgreedPrice> prices) => prices.Count == 0
        ? null
        : "prices:" + string.Join(';', prices.Select(p => string.Create(
            CultureInfo.InvariantCulture, $"{p.ProductId:N},{p.SentUnitId:N},{p.Price.UnitPrice:0.####},{p.Price.Currency},{p.Price.Rate:0.######}")));

    /// <summary>
    /// Keeps the agreed prices of a reservation: a line without a quantity (its quantities are the ledger's, K3). One that
    /// would replace another price is refused without the right to change prices (T2-04, K26), and is told in the history.
    /// </summary>
    private async Task<PostingFailure?> KeepPricesAsync(
        InventoryDbContext db, Guid orderId, List<AgreedPrice> prices, bool mayChangePrice, CancellationToken cancellationToken)
    {
        if (prices.Count == 0)
        {
            return null;
        }

        var lines = await db.OrderLines.Where(l => l.OrderId == orderId).ToDictionaryAsync(l => l.ProductId, cancellationToken);
        foreach (var price in prices)
        {
            if (!lines.TryGetValue(price.ProductId, out var line))
            {
                line = new CustomerOrderLine
                {
                    Id = Guid.CreateVersion7(), OrderId = orderId, ProductId = price.ProductId, LineNo = lines.Values.Select(l => l.LineNo).DefaultIfEmpty(0).Max() + 1,
                };
                lines.Add(price.ProductId, line);
                db.OrderLines.Add(line);
            }

            if (Overwrites(line, price.UnitId, price.BaseUnitId, price.Price))
            {
                if (!mayChangePrice)
                {
                    return new PostingFailure(PostingFailureCode.Forbidden, PriceChangeForbiddenMessage, price.Index, PostingFailure.LineField(price.Index, "unitPrice"));
                }

                db.OrderEvents.Add(OrderHistory.Entry(
                    await company.GetCompanyIdAsync(cancellationToken), orderId, OrderEventKind.HeaderChanged, user.UserId, clock.GetUtcNow(), price.ProductId,
                    note: PriceNote(PriceOf(line), price.Price)));
            }

            line.EnteredQuantity = line.EnteredUnitId == price.UnitId ? line.EnteredQuantity : null;
            line.EnteredUnitId = price.UnitId;
            SetPrice(line, price.Price);
        }

        return null;
    }

    private static IEnumerable<object?> HashOf(IReadOnlyList<OperationLine>? lines) =>
        (lines ?? []).SelectMany(l => l is null
            ? new object?[] { null }
            : [l.ProductId, l.Quantity, l.UnitId, l.FromBinId, l.ToBinId, l.UnitPrice, l.Currency, l.Rate]);

    private static OperationProblem? CheckKey(string? key) =>
        string.IsNullOrWhiteSpace(key) ? OperationProblem.Invalid("idempotencyKey", ReservationRules.KeyRequiredMessage)
        : key.Length > MovementRules.KeyLength ? OperationProblem.Invalid("idempotencyKey", $"İşlem anahtarı en çok {MovementRules.KeyLength} karakter olabilir.")
        : null;

    private async Task<bool> IsEventKeyAsync(string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        return await db.OrderEvents.AnyAsync(e => e.CompanyId == companyId && e.IdempotencyKey == key, cancellationToken);
    }

    /// <summary>
    /// The answer of a form whose key wrote already (K16): the same body on the same order gets the order as it stands, to
    /// a caller who may change it; anything else under the key is a conflict. Null when the key is new.
    /// </summary>
    private async Task<OrderOutcome?> ReplayAsync(Guid companyId, string key, Guid orderId, byte[] hash, CancellationToken cancellationToken)
    {
        var entry = await db.OrderEvents.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.IdempotencyKey == key)
            .Select(e => new { e.OrderId, e.RequestHash })
            .SingleOrDefaultAsync(cancellationToken);
        if (entry is null)
        {
            return await operations.FindKeyedAsync(key, cancellationToken) is null ? (OrderOutcome?)null : KeyReused();
        }

        if (entry.OrderId != orderId || entry.RequestHash is null || !entry.RequestHash.AsSpan().SequenceEqual(hash))
        {
            return KeyReused();
        }

        var branchId = await db.CustomerOrders.Where(o => o.Id == orderId).Select(o => o.BranchId).SingleAsync(cancellationToken);
        return await access.CanOperateAsync(branchId, cancellationToken)
            ? await AnsweredAsync(orderId, null, created: false, cancellationToken, replayed: true)
            : new OperationProblem(StatusCodes.Status403Forbidden, NoChangeMessage);
    }

    private static OperationProblem KeyReused() => new(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");

    /// <summary>
    /// What every change of an existing order shares (K16): the key and its replay; the order there, visible (404, 403), open
    /// (400) and changeable by the caller (403); and the version the form read still the current one (409).
    /// <paramref name="write"/> then writes under the locks, and the answer is the order as it stands.
    /// </summary>
    private async Task<OrderOutcome> ChangeAsync(
        Guid id, string operation, string? key, byte[]? version, IEnumerable<object?> body, bool ordersOnly,
        Func<CustomerOrder, OrderForm, Task<OperationProblem?>> write, CancellationToken cancellationToken, bool deliveredToo = false)
    {
        if (CheckKey(key) is { } wrongKey)
        {
            return wrongKey;
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var hash = OrderRequestHash.Compute(operation, id, body);
        if (await ReplayAsync(companyId, key!, id, hash, cancellationToken) is { } replay)
        {
            return replay;
        }

        // A concurrent send of the same form may win at any point below, and then the order has moved on from the version
        // both read: before any refusal its result is looked for.
        var refused = await TryAsync();
        return refused is null ? await AnsweredAsync(id, null, created: false, cancellationToken)
            : await ReplayAsync(companyId, key!, id, hash, cancellationToken) is { } winner ? winner
            : refused;

        async Task<OperationProblem?> TryAsync()
        {
            var (order, problem) = await OpenAsync(id, cancellationToken, mustBeOpen: !deliveredToo);
            if (problem is not null)
            {
                return problem;
            }

            if (order!.CancelledAt is not null)
            {
                return OperationProblem.Invalid("reservation", OrderClosedMessage);
            }

            if (!await access.CanOperateAsync(order.BranchId, cancellationToken))
            {
                return new OperationProblem(StatusCodes.Status403Forbidden, NoChangeMessage);
            }

            if (version is not { Length: > 0 })
            {
                return OperationProblem.Invalid("version", VersionRequiredMessage);
            }

            if (!order.RowVersion.AsSpan().SequenceEqual(version))
            {
                return Changed();
            }

            if (ordersOnly && order.Type != CustomerOrderType.Order)
            {
                return OperationProblem.Invalid("reservation", OrdersOnlyMessage);
            }

            return await write(order, new OrderForm(user.UserId ?? Guid.Empty, clock.GetUtcNow(), key!, hash));
        }
    }

    private static OperationProblem Changed() => new(StatusCodes.Status409Conflict, ChangedMessage, "version");

    /// <summary>
    /// Changes an existing order without a movement: its products and <paramref name="more"/> locked, then its header at the
    /// version the form read, then <paramref name="change"/>, all in one transaction.
    /// </summary>
    private Task<OperationProblem?> WriteAsync(
        CustomerOrder order, OrderForm form, byte[] version, IEnumerable<Guid> more, Func<OrderWork, OperationProblem?> change, CancellationToken cancellationToken) =>
        WriteAsync(order, form, version, more, null, null, (work, _) => Task.FromResult(change(work)), null, cancellationToken);

    /// <summary>
    /// The same with what a transfer of the order adds (T2-08, K6): the products at its sender (<paramref name="elsewhere"/>),
    /// locked together with the order's; <paramref name="before"/> the order's header is locked, where the transfer's comes;
    /// and what is written <paramref name="after"/> the order.
    /// </summary>
    private Task<OperationProblem?> WriteAsync(
        CustomerOrder order, OrderForm form, byte[] version, IEnumerable<Guid> more, IReadOnlyCollection<(Guid BranchId, Guid ProductId)>? elsewhere,
        Func<CancellationToken, Task<OperationProblem?>>? before, Func<OrderWork, CancellationToken, Task<OperationProblem?>> change,
        Func<CancellationToken, Task>? after, CancellationToken cancellationToken) =>
        WriteAsync(
            async ct => (await db.OrderLines.AsNoTracking().Where(l => l.OrderId == order.Id).Select(l => l.ProductId).ToListAsync(ct))
                .Union(more).Select(id => (order.BranchId, id)).Concat(elsewhere ?? []),
            async (locked, ct) =>
            {
                if (before is not null && await before(ct) is { } wrong)
                {
                    return wrong;
                }

                if (await AllocationStore.LockOrderAsync(db, order.Id, ct) is not { } current || !current.RowVersion.AsSpan().SequenceEqual(version))
                {
                    return Changed();
                }

                var work = await OrderWork.LoadAsync(db, current, form, more, isNew: false, ct);
                if (work.Lines.Keys.Any(id => !locked.Contains((order.BranchId, id))))
                {
                    throw new OrderMoved();
                }

                if (await change(work, ct) is { } refused)
                {
                    return refused;
                }

                await work.SaveAsync(settle: true, ct);
                if (after is not null)
                {
                    await after(ct);
                }

                return null;
            },
            order.Id, isNew: false, cancellationToken);

    /// <summary>
    /// One transaction of an order operation without a movement, in the lock order of every posting (K9): the allocation
    /// <paramref name="rows"/>, then whatever <paramref name="write"/> locks, and its notifications (T2-13) last. A deadlock or an order that moved
    /// meanwhile starts it over, with the posting engine's limit, and so do notifications others wrote meanwhile
    /// (<see cref="ArrivalNotifications.StartsOver"/>), counted apart like its moved stock. What it frees may be what other orders wait for, and
    /// <paramref name="orderId"/> itself may wait again; one it opens (<paramref name="isNew"/>) tells of no arrival.
    /// </summary>
    private async Task<OperationProblem?> WriteAsync(
        Func<CancellationToken, Task<IEnumerable<(Guid BranchId, Guid ProductId)>>> rows,
        Func<HashSet<(Guid BranchId, Guid ProductId)>, CancellationToken, Task<OperationProblem?>> write, Guid orderId, bool isNew,
        CancellationToken cancellationToken)
    {
        var (attempts, overtaken) = (0, 0);
        while (attempts < StockPosting.MaxAttempts && overtaken < StockPosting.MaxMovedAttempts)
        {
            db.ChangeTracker.Clear();
            notifications.Clear();
            await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken))
            {
                try
                {
                    var locked = await AllocationStore.LockAsync(db, await rows(cancellationToken), cancellationToken);
                    await arrivals.BeforeAsync(locked, mayRelease: true, isNew ? null : orderId, cancellationToken);
                    if (await write(locked, cancellationToken) is { } refused)
                    {
                        db.ChangeTracker.Clear();
                        return refused;
                    }

                    await arrivals.AfterAsync(cancellationToken, opened: isNew ? orderId : null);
                    await notifications.SaveAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    notifications.Publish();
                    db.ChangeTracker.Clear();
                    return null;
                }
                catch (OrderMoved)
                {
                    attempts++;
                }
                catch (DbUpdateException exception) when (
                    ApiProblems.IsUniqueViolation(exception, OrderModel.EventKeyIndex) || ApiProblems.IsUniqueViolation(exception, OrderModel.PrimaryKey)
                    || ApiProblems.IsUniqueViolation(exception, TransferModel.PrimaryKey))
                {
                    // The same form, sent twice at once: the other one won.
                    db.ChangeTracker.Clear();
                    return Busy();
                }
                catch (Exception exception) when (StockPosting.IsDeadlock(exception))
                {
                    attempts++;
                }
                catch (Exception exception) when (ArrivalNotifications.StartsOver(exception))
                {
                    overtaken++;
                }
            }

            db.ChangeTracker.Clear();
            await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * Math.Min(attempts + overtaken, StockPosting.MaxAttempts)), cancellationToken);
        }

        return Busy();
    }

    private static OperationProblem Busy() => new(StatusCodes.Status409Conflict, StockPosting.BusyMessage);
}
