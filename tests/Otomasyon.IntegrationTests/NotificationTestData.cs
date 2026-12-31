using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>Reads of the stored notifications (T2-13) for the tests.</summary>
internal static class NotificationTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The notifications of the world's location, the oldest first.</summary>
    public static Task<List<Notification>> NotificationsAsync(this StockWorld world) =>
        world.InventoryAsync(db => db.Notifications.AsNoTracking().Where(n => n.BranchId == world.Branch.Id).OrderBy(n => n.Id).ToListAsync(Ct));

    /// <summary>The same as (kind, document, sequence).</summary>
    public static async Task<List<(NotificationKind Kind, Guid DocumentId, int Sequence)>> NotedAsync(this StockWorld world) =>
        [.. (await world.NotificationsAsync()).Select(n => (n.Kind, n.DocumentId, n.Sequence))];
}

/// <summary>
/// The API with a live publisher that only keeps what it was told, and how many notifications of the signal's locations were
/// committed at that moment.
/// </summary>
public sealed class NotificationApiFactory : OtomasyonApiFactory
{
    private readonly List<(LiveSignal Signal, LivePace Pace, int Committed)> signals = [];
    private readonly Lock gate = new();

    /// <summary>The notification signals so far.</summary>
    internal IReadOnlyList<(LiveSignal Signal, LivePace Pace, int Committed)> Signals
    {
        get
        {
            lock (gate)
            {
                return [.. signals];
            }
        }
    }

    internal int SignalsAt(StockWorld world) => Signals.Count(s => s.Signal.BranchIds.Contains(world.Branch.Id));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<ILiveSignals>(new Recorder(this))));
    }

    private int Committed(IReadOnlyList<Guid> branches)
    {
        using var connection = new SqlConnection(Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon"));
        connection.Open();
        using var command = connection.CreateCommand();
        // Rows of a transaction that is still open are locked, and skipped.
        command.CommandText = $"SELECT COUNT(*) FROM inventory.Notifications WITH (READCOMMITTEDLOCK, READPAST) WHERE BranchId IN ({string.Join(", ", branches.Select(b => $"'{b}'"))})";
        return (int)command.ExecuteScalar()!;
    }

    private sealed class Recorder(NotificationApiFactory owner) : ILiveSignals
    {
        public void Publish(LiveSignal signal, LivePace pace = LivePace.Normal)
        {
            if (signal.Topic != LiveTopic.Notifications)
            {
                return;
            }

            var committed = owner.Committed(signal.BranchIds);
            lock (owner.gate)
            {
                owner.signals.Add((signal, pace, committed));
            }
        }
    }
}

/// <summary>
/// One event that writes a notification, standing: the location told, what its reader holds and whether they must work there, the text
/// after the kind's word, and the step that finishes the work with the word shown afterwards.
/// </summary>
internal sealed record NotificationCase(StockWorld At, NotificationKind Kind, Guid DocumentId, string[] Permissions, bool Works, string Text, Func<Task> FinishAsync, string Done)
{
    /// <summary>Whether the goods an order waits for came by its own transfer; the two tellings of an order stand apart.</summary>
    public bool Fetched { get; init; }

    /// <summary>A user at the location with what this notification asks for, or with these permissions.</summary>
    public async Task<HttpClient> ReaderAsync(string[]? permissions = null, BranchAccessLevel level = BranchAccessLevel.Operate) =>
        await At.OperatorAsync(permissions ?? Permissions, level);
}

/// <summary>The kinds of notification (T2-13), each as its event writes it, and the calls of their endpoints.</summary>
internal static class NotificationCases
{
    public static readonly string[] Names = ["order", "request", "incoming", "discrepancy", "count", "arrived", "fetched"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    public static async Task<NotificationPage> NotificationPageAsync(this HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<NotificationPage>("/api/notifications" + query, Ct))!;

    public static async Task<NotificationSummary> NotificationSummaryAsync(this HttpClient client) =>
        (await client.GetFromJsonAsync<NotificationSummary>("/api/notifications/summary", Ct))!;

    /// <summary>What the client sees of a document, the newest first.</summary>
    public static async Task<List<NotificationItem>> NotedOfAsync(this HttpClient client, Guid documentId) =>
        [.. (await client.NotificationPageAsync("?take=50")).Items.Where(i => i.DocumentId == documentId)];

    public static async Task<HttpStatusCode> ReadNotificationAsync(this HttpClient client, long id)
    {
        using var response = await client.PostAsync($"/api/notifications/{id}/read", null, Ct);
        return response.StatusCode;
    }

    public static async Task<HttpStatusCode> ReadAllNotificationsAsync(this HttpClient client, long upTo)
    {
        using var response = await client.PostAsJsonAsync("/api/notifications/read-all", new ReadAllNotificationsRequest(upTo), Ct);
        return response.StatusCode;
    }

    /// <summary>Writes a notification behind the application, under the next sequence.</summary>
    public static Task<Notification> NoteAsync(
        this StockWorld world, NotificationKind kind, DocumentKind documentKind, Guid documentId, Guid? movementId = null, Guid? by = null, DateTimeOffset? at = null) =>
        world.InventoryAsync(async db =>
        {
            var last = await db.Notifications.Where(n => n.Kind == kind && n.DocumentId == documentId && n.BranchId == world.Branch.Id).MaxAsync(n => (int?)n.Sequence, Ct);
            var row = new Notification
            {
                Kind = kind, BranchId = world.Branch.Id, DocumentKind = documentKind, DocumentId = documentId, Sequence = (last ?? 0) + 1,
                MovementId = movementId, CreatedAt = at ?? DateTimeOffset.UtcNow, CreatedBy = by,
            };
            db.Add(row);
            await db.SaveChangesAsync(Ct);
            return row;
        });

    /// <summary>Opens an urgent order of these products.</summary>
    public static async Task<(OrderDetail Order, string Customer)> UrgentAsync(this StockWorld world, params (Guid Product, decimal Quantity)[] lines)
    {
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var form = OrderTestData.Order(world, customer.Id, [.. lines.Select(l => new OperationLine(l.Product, l.Quantity))]) with { Priority = OrderPriority.Urgent };
        return ((await world.Admin.ReservedAsync(form)).Order, customer.Title);
    }

    public static async Task PrioritizedAsync(this StockWorld world, Guid orderId, OrderPriority priority)
    {
        var header = (await world.Admin.ReservationAsync(orderId)).Header;
        using var response = await world.Admin.PutAsJsonAsync($"/api/orders/{orderId}", new UpdateOrderRequest(Key, header.Version, priority, header.DeliveryDate, header.Note), Ct);
        await StockOperationTestData.ReservationResultAsync(response);
    }

    public static async Task<NotificationCase> CreateAsync(OtomasyonApiFactory factory, string name)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, shop) = (route.Source, route.Target);
        var (first, second) = ((await depot.BearingAsync()).Id, (await depot.BearingAsync()).Id);
        switch (name)
        {
            case "order":
            {
                var (order, customer) = await shop.UrgentAsync((first, 3), (second, 1));
                return new(shop, NotificationKind.UrgentOrder, order.Header.Id, [InventoryPermissions.ReservationsView, PickListPermissions.Execute], false,
                    $"Acil sipariş: {order.Header.Code} · {customer} · 2 ürün", () => shop.CancelledAsync(order.Header.Id), "İptal edildi");
            }

            case "request":
            {
                await depot.ReceiveAsync(first, "A-01", 5);
                var (order, _) = await shop.UrgentAsync((first, 3));
                (_, route) = await route.FetchedAsync(order, (first, 3));
                return new(depot, NotificationKind.UrgentOrder, route.Document.Id, [TransferPermissions.View, PickListPermissions.Execute], true,
                    $"Acil depo isteği: {(await route.ReadAsync()).Header.Code} · {shop.Branch.Name} · 1 ürün", () => depot.PostedAsync(route.Picking(first, 3)), "Tamamlandı");
            }

            case "incoming":
            {
                var opened = await route.OpenedAsync(new TransferProduct(first, 4), new TransferProduct(second, 2));
                route = route.For(opened);
                await route.PickedAsync(first, 4, receive: true);
                await depot.Admin.DispatchedAsync(opened.Header.Id);
                return new(shop, NotificationKind.IncomingTransfer, opened.Header.Id, [TransferPermissions.View, TransferPermissions.Receive], true,
                    $"Gelen transfer: {opened.Header.Code} · {depot.Branch.Name} · 1 ürün", () => depot.Admin.TakenOverAsync(opened.Header.Id), "Tamamlandı");
            }

            case "discrepancy":
            {
                var receipt = await shop.Admin.ControlledAsync(
                    await shop.Admin.ReceiptWithAsync(shop, ReceiptTestData.Line(first, 5, 3, 0), ReceiptTestData.Line(second, 2, 2, 0)));
                return new(shop, NotificationKind.ReceiptDiscrepancy, receipt.Id, [InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingApprove], false,
                    $"Mal kabul uyuşmazlığı: {receipt.Code} · {shop.Supplier.Title} · 1 ürün",
                    () => shop.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Short), DiscrepancyDecision.Accept), "Tamamlandı");
            }

            case "count":
            {
                var count = (await shop.Admin.StartedAsync(shop.Bin("B-01").Id)).Header;
                await shop.Admin.CountedAsync(count.Id, CountTestData.Pile(first, 1, shop.Boxed), CountTestData.Pile(first, 1, shop.Open), CountTestData.Pile(second, 1, shop.Boxed));
                await shop.Admin.SubmittedAsync(count.Id);
                return new(shop, NotificationKind.CountApproval, count.Id, [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsApprove], false,
                    $"Onay bekleyen sayım: {count.Code} · B-01 · 2 ürün", ApprovedAsync, "Tamamlandı");

                async Task ApprovedAsync()
                {
                    var review = await shop.Admin.ReviewAsync(count.Id);
                    var reason = await shop.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
                    await shop.Admin.ApprovedAsync(count.Id, new ApproveCountRequest(Key, review.Stamp, reason.Id));
                }
            }

            case "arrived":
            {
                var order = await shop.OrderedAsync((first, 5));
                var (id, version) = (order.Header.Id, order.Header.Version);
                await shop.ReceiveAsync(first, "B-01", 2);
                await shop.NoteAsync(NotificationKind.ArrivedGoods, DocumentKind.CustomerOrder, id, by: shop.AdminId);
                return new(shop, NotificationKind.ArrivedGoods, id, [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate], false,
                    $"Beklenen mal geldi: {order.Header.Code} · {order.Header.PartyName}",
                    () => shop.Admin.ActedAsync(id, "allocate", new AllocateOrderRequest(Key, version)), "Artık beklemiyor");
            }

            case "fetched":
            {
                await shop.ReceiveAsync(first, "B-01", 3);
                var order = await shop.OrderedAsync((first, 3));
                var id = order.Header.Id;
                var list = await shop.Admin.PickListOpenedAsync(id);
                await shop.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, shop.Bin("B-01").Id, 3));
                await shop.NoteAsync(NotificationKind.ArrivedGoods, DocumentKind.CustomerOrder, id, movementId: Guid.NewGuid(), by: shop.AdminId);
                return new(shop, NotificationKind.ArrivedGoods, id, [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver], false,
                    $"Depodan istenen mal geldi: {order.Header.Code} · {order.Header.PartyName}",
                    () => shop.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key)), "Tamamlandı") { Fetched = true };
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }
}
