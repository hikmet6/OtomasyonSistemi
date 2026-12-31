using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Reading the notifications (T2-13): who sees which is decided when they are asked for, by the right on the device's channel and the
/// location; what is read is a person's, whatever the device; finished work stays in the list and leaves the number.
/// </summary>
public sealed class NotificationReadTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    public static TheoryData<string> Cases => [.. NotificationCases.Names];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01");

    private static readonly string[] Orders = [InventoryPermissions.ReservationsView, PickListPermissions.Execute];

    private static async Task SetPermissionsAsync(StockWorld world, Guid userId, Channels channels, params string[] permissions)
    {
        UserPermissionGrant[] grants = [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant), .. permissions.Select(p => new UserPermissionGrant(p, channels, UserPermissionEffect.Grant))];
        using var response = await world.Admin.PutAsJsonAsync($"/api/users/{userId}/permissions", new SetUserPermissionsRequest(grants), Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task SetAccessAsync(StockWorld world, Guid userId, params UserBranchAccessEntry[] access)
    {
        using var response = await world.Admin.PutAsJsonAsync($"/api/users/{userId}/branch-access", new SetUserBranchAccessRequest(access), Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<(Guid Id, HttpClient Client)> UserAsync(StockWorld world, params string[] permissions)
    {
        var client = await world.OperatorAsync(permissions);
        return ((await client.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct))!.Id, client);
    }

    /// <summary>Every permission of any kind, so what is missing is the one a test leaves out.</summary>
    private static readonly string[] Everything =
    [
        InventoryPermissions.ReservationsView, PickListPermissions.Execute, TransferPermissions.View, TransferPermissions.Receive, InventoryPermissions.ReceivingView,
        InventoryPermissions.ReceivingApprove, InventoryPermissions.CountsView, InventoryPermissions.CountsApprove, InventoryPermissions.ReservationsCreate,
        InventoryPermissions.ReservationsDeliver, InventoryPermissions.BinsView, InventoryPermissions.StockView,
    ];

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Only_a_holder_of_permission_and_location_gets_each_kind(string name)
    {
        var told = await NotificationCases.CreateAsync(factory, name);
        var row = (await told.At.NotificationsAsync()).Last(n => n.DocumentId == told.DocumentId && n.Kind == told.Kind && (n.Kind != NotificationKind.ArrivedGoods || n.MovementId is null != told.Fetched));

        using var holder = await told.ReaderAsync(level: told.Works ? BranchAccessLevel.Operate : BranchAccessLevel.View);
        var item = Assert.Single((await holder.NotificationPageAsync()).Items);
        Assert.Equal((row.Id, told.Kind, row.DocumentKind, told.DocumentId, false, null), (item.Id, item.Kind, item.DocumentKind, item.DocumentId, item.Read, item.DoneText));
        Assert.Equal(row.CreatedAt, item.CreatedAt);
        Assert.Equal(new NotificationSummary(1, row.Id), await holder.NotificationSummaryAsync());

        // Who only looks at the location where the work has to be done there, like the counters of Bekleyen İşler.
        if (told.Works)
        {
            using var looks = await told.ReaderAsync(level: BranchAccessLevel.View);
            await AssertNothingAsync(looks, row.Id);
        }

        foreach (var missing in told.Permissions)
        {
            using var without = await told.ReaderAsync([.. Everything.Where(p => p != missing)]);
            Assert.DoesNotContain((await without.NotificationPageAsync("?take=50")).Items, i => i.Id == row.Id);
            Assert.Equal(HttpStatusCode.NotFound, await without.ReadNotificationAsync(row.Id));
        }

        var elsewhere = await WorldAsync();
        using var other = await elsewhere.OperatorAsync(Everything);
        await AssertNothingAsync(other, row.Id);
    }

    private static async Task AssertNothingAsync(HttpClient client, long id)
    {
        var page = await client.NotificationPageAsync();
        Assert.Empty(page.Items);
        Assert.Null(page.Next);
        Assert.Equal(new NotificationSummary(0, 0), await client.NotificationSummaryAsync());
        Assert.Equal(HttpStatusCode.NotFound, await client.ReadNotificationAsync(id));
        Assert.Equal(HttpStatusCode.NoContent, await client.ReadAllNotificationsAsync(long.MaxValue));
    }

    [Fact]
    public async Task The_right_counts_on_the_channel_of_the_device()
    {
        var world = await WorldAsync();
        var (id, client) = await UserAsync(world);
        await SetPermissionsAsync(world, id, Channels.Computer, Orders);
        await world.UrgentAsync(((await world.BearingAsync()).Id, 1));
        async Task<int> SeenAsync(Channels channel)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/notifications");
            request.Headers.Add(HeaderRequestChannel.Header, channel.ToString());
            using var response = await client.SendAsync(request, Ct);
            return (await response.Content.ReadFromJsonAsync<NotificationPage>(Ct))!.Items.Count;
        }

        Assert.Equal((1, 0), (await SeenAsync(Channels.Computer), await SeenAsync(Channels.Phone)));
        client.Dispose();
    }

    [Fact]
    public async Task Without_a_session_nothing_is_answered()
    {
        using var stranger = factory.CreateClient();

        using var list = await stranger.GetAsync("/api/notifications", Ct);
        using var summary = await stranger.GetAsync("/api/notifications/summary", Ct);

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (list.StatusCode, summary.StatusCode));
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.ReadNotificationAsync(1));
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.ReadAllNotificationsAsync(1));
    }

    [Fact]
    public async Task A_lost_right_hides_the_row_and_reading_it_answers_404_and_a_regained_one_shows_it_as_it_was_read()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        var (read, _) = await world.UrgentAsync((product, 1));
        var (unread, _) = await world.UrgentAsync((product, 1));
        var (id, client) = await UserAsync(world, Orders);
        var rows = (await client.NotificationPageAsync()).Items;
        Assert.Equal([unread.Header.Id, read.Header.Id], rows.Select(r => r.DocumentId));
        Assert.Equal(HttpStatusCode.NoContent, await client.ReadNotificationAsync(rows[1].Id));

        await SetPermissionsAsync(world, id, Channels.All, InventoryPermissions.ReservationsView);
        await AssertNothingAsync(client, rows[0].Id);
        await SetPermissionsAsync(world, id, Channels.All, Orders);
        await SetAccessAsync(world, id);
        await AssertNothingAsync(client, rows[0].Id);
        await SetAccessAsync(world, id, new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));

        Assert.Equal([(rows[0].Id, false), (rows[1].Id, true)], (await client.NotificationPageAsync()).Items.Select(i => (i.Id, i.Read)));
        Assert.Equal(1, (await client.NotificationSummaryAsync()).Unread);
        client.Dispose();
    }

    [Fact]
    public async Task The_one_who_caused_it_does_not_get_it_and_a_colleague_does()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        var (order, _) = await world.UrgentAsync((product, 1));
        // Nobody caused this one: everybody entitled gets it.
        var (other, _) = await world.UrgentAsync((product, 1));
        await world.InventoryAsync(db => db.Notifications.Where(n => n.DocumentId == other.Header.Id).ExecuteUpdateAsync(set => set.SetProperty(n => n.CreatedBy, (Guid?)null), Ct));
        var row = (await world.NotificationsAsync()).Single(n => n.DocumentId == order.Header.Id);
        using var colleague = await world.OperatorAsync(Orders);

        Assert.Empty(await world.Admin.NotedOfAsync(order.Header.Id));
        Assert.Equal(HttpStatusCode.NotFound, await world.Admin.ReadNotificationAsync(row.Id));
        Assert.Single(await world.Admin.NotedOfAsync(other.Header.Id));
        Assert.Equal(2, (await colleague.NotificationPageAsync()).Items.Count);
    }

    /// <summary>They usually do not know that an order waits for what they shelve.</summary>
    [Theory]
    [InlineData("arrived")]
    [InlineData("fetched")]
    public async Task The_one_who_booked_the_goods_in_gets_the_arrival(string name)
    {
        var told = await NotificationCases.CreateAsync(factory, name);

        var item = (await told.At.Admin.NotedOfAsync(told.DocumentId)).First(i => i.Text == told.Text);

        Assert.Equal((false, null), (item.Read, item.DoneText));
        Assert.Equal(HttpStatusCode.NoContent, await told.At.Admin.ReadNotificationAsync(item.Id));
        Assert.True((await told.At.Admin.NotedOfAsync(told.DocumentId)).Single(i => i.Id == item.Id).Read);
    }

    [Fact]
    public async Task What_a_person_reads_is_read_on_all_their_devices_and_stays_unread_for_another()
    {
        var world = await WorldAsync();
        await world.UrgentAsync(((await world.BearingAsync()).Id, 1));
        var name = "iki.cihaz." + Guid.NewGuid().ToString("N")[..6];
        var (_, desk) = await InventoryTestData.UserAsync(factory, world.Admin, name, Orders, new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        using var phone = await factory.SignedInAsync(name, TestUsers.Password);
        using var colleague = await world.OperatorAsync(Orders);
        var id = Assert.Single((await desk.NotificationPageAsync()).Items).Id;

        Assert.Equal(HttpStatusCode.NoContent, await desk.ReadNotificationAsync(id));

        Assert.True(Assert.Single((await phone.NotificationPageAsync()).Items).Read);
        Assert.Equal(new NotificationSummary(0, id), await phone.NotificationSummaryAsync());
        Assert.False(Assert.Single((await colleague.NotificationPageAsync()).Items).Read);
        Assert.Equal(new NotificationSummary(1, id), await colleague.NotificationSummaryAsync());
        desk.Dispose();
    }

    [Fact]
    public async Task Reading_twice_or_at_once_leaves_one_row_with_the_first_time()
    {
        var world = await WorldAsync();
        await world.UrgentAsync(((await world.BearingAsync()).Id, 1));
        using var client = await world.OperatorAsync(Orders);
        var id = Assert.Single((await client.NotificationPageAsync()).Items).Id;

        var answers = await StartLine.RunAsync(6, _ => client.ReadNotificationAsync(id));
        var first = await world.InventoryAsync(db => db.NotificationReads.AsNoTracking().SingleAsync(r => r.NotificationId == id, Ct));
        Assert.Equal(HttpStatusCode.NoContent, await client.ReadNotificationAsync(id));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a));
        Assert.Equal(first.ReadAt, (await world.InventoryAsync(db => db.NotificationReads.AsNoTracking().SingleAsync(r => r.NotificationId == id, Ct))).ReadAt);
        Assert.Equal(HttpStatusCode.NotFound, await client.ReadNotificationAsync(id + 1_000_000));
    }

    /// <summary>Several people press "Tümünü okundu say" on several devices at the same moment, over the same rows.</summary>
    [Fact]
    public async Task Everybody_reads_all_at_once_without_a_conflict()
    {
        var world = await WorldAsync();
        var (order, _) = await world.UrgentAsync(((await world.BearingAsync()).Id, 1));
        for (var i = 0; i < 40; i++)
        {
            await world.NoteAsync(NotificationKind.IncomingTransfer, DocumentKind.Transfer, order.Header.Id, movementId: Guid.NewGuid());
        }

        var people = new List<HttpClient>();
        for (var i = 0; i < 4; i++)
        {
            people.Add(await world.OperatorAsync([TransferPermissions.View, TransferPermissions.Receive]));
        }

        var answers = await StartLine.RunAsync(12, i => people[i % 4].ReadAllNotificationsAsync(long.MaxValue));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a));
        Assert.Equal(160, await world.InventoryAsync(db => db.NotificationReads.CountAsync(r => db.Set<Notification>().Any(n => n.Id == r.NotificationId && n.BranchId == world.Branch.Id), Ct)));
        people.ForEach(p => p.Dispose());
    }

    [Fact]
    public async Task Read_all_leaves_what_arrived_after_the_seen_one_unread()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.UrgentAsync((product, 1));
        await world.UrgentAsync((product, 1));
        using var client = await world.OperatorAsync(Orders);
        var seen = await client.NotificationSummaryAsync();
        Assert.Equal(2, seen.Unread);
        var (later, _) = await world.UrgentAsync((product, 1));

        Assert.Equal(HttpStatusCode.NoContent, await client.ReadAllNotificationsAsync(0));
        Assert.Equal(3, (await client.NotificationSummaryAsync()).Unread);
        Assert.Equal(HttpStatusCode.NoContent, await client.ReadAllNotificationsAsync(seen.Newest));

        Assert.Equal([later.Header.Id], (await client.NotificationPageAsync()).Items.Where(i => !i.Read).Select(i => i.DocumentId));
        Assert.Equal(1, (await client.NotificationSummaryAsync()).Unread);
        Assert.Equal(HttpStatusCode.BadRequest, await client.ReadAllNotificationsAsync(-1));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Finished_work_is_muted_with_its_word_and_not_unread(string name)
    {
        var told = await NotificationCases.CreateAsync(factory, name);
        using var client = await told.ReaderAsync();
        var before = Assert.Single((await client.NotificationPageAsync()).Items);
        Assert.Equal((told.Text, (string?)null), (before.Text, before.DoneText));

        await told.FinishAsync();

        var after = (await client.NotificationPageAsync()).Items.Single(i => i.Id == before.Id);
        Assert.Equal(before with { DoneText = told.Done }, after);
        Assert.Equal(0, (await client.NotificationSummaryAsync()).Unread);
        Assert.Equal(before.Id, (await client.NotificationSummaryAsync()).Newest);
    }

    /// <summary>The words of an order and of what a depot is asked for, by how the work ended.</summary>
    [Theory]
    [InlineData("deliver", "Tamamlandı", "Tamamlandı")]
    [InlineData("lower", "Acil değil", "Acil değil")]
    [InlineData("cancel", "İptal edildi", "İptal edildi")]
    [InlineData("withdraw", null, "İptal edildi")]
    [InlineData("nothing", null, null)]
    public async Task The_word_says_how_an_urgent_order_ended(string step, string? order, string? request)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var (opened, _) = await route.Target.UrgentAsync((product, 3));
        (_, route) = await route.FetchedAsync(opened, (product, 3));
        var id = opened.Header.Id;
        switch (step)
        {
            case "deliver":
                await route.Source.PostedAsync(route.Picking(product, 3));
                await route.Source.Admin.DispatchedAsync(route.Document.Id);
                await route.Source.Admin.TakenOverAsync(route.Document.Id);
                await route.Target.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()));
                break;
            case "lower":
                await route.Target.PrioritizedAsync(id, OrderPriority.Normal);
                break;
            case "cancel":
                await route.Target.CancelledAsync(id);
                break;
            case "withdraw":
                await route.WithdrawnAsync(id, route.Document.Id);
                break;
        }

        using var shop = await route.Target.OperatorAsync(Orders);
        using var depot = await route.Source.OperatorAsync([TransferPermissions.View, PickListPermissions.Execute]);

        Assert.Equal(order, Assert.Single(await shop.NotedOfAsync(id)).DoneText);
        Assert.Equal(request, Assert.Single(await depot.NotedOfAsync(route.Document.Id)).DoneText);
        Assert.Equal((order is null ? 1 : 0, request is null ? 1 : 0), ((await shop.NotificationSummaryAsync()).Unread, (await depot.NotificationSummaryAsync()).Unread));
        // An order that is not urgent any more is picked all the same; else the row is unread while the transfer is in "Toplanacak transfer".
        Assert.Equal(request is null || step == "lower" ? 1 : 0, (await depot.TransferSummaryAsync()).ToPick);
    }

    /// <summary>Sent back, the count is not finished: it is being counted again, and told of anew when it is.</summary>
    [Fact]
    public async Task A_count_sent_back_says_that_it_is_counted_again()
    {
        var told = await NotificationCases.CreateAsync(factory, "count");
        using var client = await told.ReaderAsync();

        using (var returned = await told.At.Admin.ReturnCountAsync(told.DocumentId, "Yeniden sayın"))
        {
            Assert.True(returned.IsSuccessStatusCode);
        }

        Assert.Equal("Yeniden sayılıyor", Assert.Single(await client.NotedOfAsync(told.DocumentId)).DoneText);
        Assert.Equal(0, (await client.NotificationSummaryAsync()).Unread);
    }

    /// <summary>Somebody bought the goods an order waits for: nothing of the order is completed. Once it is delivered or cancelled the word says so.</summary>
    [Theory]
    [InlineData("sold", "Artık beklemiyor")]
    [InlineData("delivered", "Tamamlandı")]
    [InlineData("cancelled", "İptal edildi")]
    public async Task Arrived_goods_that_do_not_wait_any_more_say_how_that_came(string how, string word)
    {
        var told = await NotificationCases.CreateAsync(factory, "arrived");
        var (shop, id) = (told.At, told.DocumentId);
        using var client = await told.ReaderAsync();
        var product = (await shop.Admin.ReservationAsync(id)).Lines[0].ProductId;
        switch (how)
        {
            case "sold":
                await shop.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 2, shop.Bin("B-01").Id)]));
                break;
            case "cancelled":
                await shop.CancelledAsync(id);
                break;
            default:
                await shop.InventoryAsync(db => db.CustomerOrders.Where(o => o.Id == id).ExecuteUpdateAsync(set => set.SetProperty(o => o.ClosedAt, DateTimeOffset.UtcNow), Ct));
                break;
        }

        Assert.Equal(word, Assert.Single(await client.NotedOfAsync(id)).DoneText);
    }

    /// <summary>A second vehicle is a second notification: what the first brought is taken over, the second is still in "Gelecek transfer".</summary>
    [Fact]
    public async Task Each_vehicle_of_a_transfer_is_told_and_finished_apart()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        await route.PickedAsync(product, 4, receive: true);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await route.Source.Admin.TakenOverAsync(route.Document.Id);
        await route.Source.ReceiveAsync(product, "A-01", 5);
        using var reported = await route.Source.Admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(StockOperationTestData.NewKey(), product, 2));
        var surplus = (await PickingTestData.ReadAsync<TransferDetail>(reported)).Surpluses[0].Id;
        using var added = await route.Source.Admin.AddSurplusAsync(route.Document.Id, surplus, new AddSurplusRequest(StockOperationTestData.NewKey(), route.Source.Bin("A-01").Id));
        Assert.True(added.IsSuccessStatusCode);
        using var client = await route.Target.OperatorAsync([TransferPermissions.View, TransferPermissions.Receive]);

        Assert.Equal([null, "Tamamlandı"], (await client.NotedOfAsync(route.Document.Id)).Select(i => i.DoneText));
        Assert.Equal(1, (await client.NotificationSummaryAsync()).Unread);
        Assert.Equal(1, (await client.TransferSummaryAsync()).Incoming);
    }

    [Fact]
    public async Task A_superseded_row_is_not_listed_and_not_read()
    {
        var world = await WorldAsync();
        var (order, _) = await world.UrgentAsync(((await world.BearingAsync()).Id, 1));
        using var client = await world.OperatorAsync(Orders);
        var old = Assert.Single((await client.NotificationPageAsync()).Items);
        await client.ReadNotificationAsync(old.Id);

        await world.PrioritizedAsync(order.Header.Id, OrderPriority.Normal);
        await world.PrioritizedAsync(order.Header.Id, OrderPriority.Urgent);

        var item = Assert.Single((await client.NotificationPageAsync()).Items);
        Assert.NotEqual(old.Id, item.Id);
        Assert.False(item.Read);
        Assert.Equal(new NotificationSummary(1, item.Id), await client.NotificationSummaryAsync());
        Assert.Equal(HttpStatusCode.NotFound, await client.ReadNotificationAsync(old.Id));
    }

    /// <summary>Goods that became free and goods the depot sent are two tellings of one order: neither hides the other, and each hides its own older one.</summary>
    [Fact]
    public async Task Arrived_and_fetched_goods_of_one_order_stand_next_to_each_other()
    {
        var told = await NotificationCases.CreateAsync(factory, "arrived");
        var fetched = await told.At.NoteAsync(NotificationKind.ArrivedGoods, DocumentKind.CustomerOrder, told.DocumentId, movementId: Guid.NewGuid());
        var again = await told.At.NoteAsync(NotificationKind.ArrivedGoods, DocumentKind.CustomerOrder, told.DocumentId);
        using var client = await told.ReaderAsync([.. told.Permissions, InventoryPermissions.ReservationsDeliver]);

        // Nothing of it lies in Gidecekler, so only the free goods still wait for somebody.
        Assert.Equal([(again.Id, null), (fetched.Id, "Tamamlandı")], (await client.NotificationPageAsync()).Items.Select(i => (i.Id, i.DoneText)));
        Assert.Equal(new NotificationSummary(1, again.Id), await client.NotificationSummaryAsync());
    }

    [Fact]
    public async Task The_list_and_the_number_stop_at_30_days()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        var (old, _) = await world.UrgentAsync((product, 1));
        var (young, _) = await world.UrgentAsync((product, 1));
        Task<int> AgeAsync(Guid order, int days) => world.InventoryAsync(db =>
            db.Notifications.Where(n => n.DocumentId == order).ExecuteUpdateAsync(set => set.SetProperty(n => n.CreatedAt, DateTimeOffset.UtcNow.AddDays(-days)), Ct));
        await AgeAsync(old.Header.Id, 31);
        await AgeAsync(young.Header.Id, 29);
        using var client = await world.OperatorAsync(Orders);

        var item = Assert.Single((await client.NotificationPageAsync()).Items);
        Assert.Equal(young.Header.Id, item.DocumentId);
        Assert.Equal(new NotificationSummary(1, item.Id), await client.NotificationSummaryAsync());
        Assert.Equal(HttpStatusCode.NotFound, await client.ReadNotificationAsync((await world.NotificationsAsync()).Single(n => n.DocumentId == old.Header.Id).Id));
        await AgeAsync(young.Header.Id, 31);
        Assert.Equal(new NotificationSummary(0, 0), await client.NotificationSummaryAsync());
    }

    [Fact]
    public async Task Paging_by_id_gives_each_row_once()
    {
        var route = await TransferRoute.CreateAsync(factory);
        route = route.For(await route.OpenedAsync(new TransferProduct((await route.Source.BearingAsync()).Id, 4)));
        Task<Notification> VehicleAsync() => route.Target.NoteAsync(NotificationKind.IncomingTransfer, DocumentKind.Transfer, route.Document.Id, movementId: Guid.NewGuid());
        var ids = new List<long>();
        for (var i = 0; i < 55; i++)
        {
            ids.Add((await VehicleAsync()).Id);
        }

        ids.Reverse();
        using var client = await route.Target.OperatorAsync([TransferPermissions.View, TransferPermissions.Receive]);

        var first = await client.NotificationPageAsync();
        await VehicleAsync();
        var second = await client.NotificationPageAsync($"?before={first.Next}&take=20");
        var third = await client.NotificationPageAsync($"?before={second.Next}&take=20");

        Assert.Equal(20, first.Items.Count);
        Assert.Equal(ids, first.Items.Concat(second.Items).Concat(third.Items).Select(i => i.Id));
        Assert.Null(third.Next);
        Assert.Equal(50, (await client.NotificationPageAsync("?take=1000")).Items.Count);
        Assert.Single((await client.NotificationPageAsync("?take=0")).Items);
        Assert.Null((await client.NotificationPageAsync($"?before={ids[14]}&take=40")).Next);
        foreach (var wrong in new[] { "0", "-3" })
        {
            using var refused = await client.GetAsync($"/api/notifications?before={wrong}", Ct);
            Assert.Equal("before", (await StockOperationTestData.FieldErrorAsync(refused)).Field);
        }
    }

    /// <summary>A count of an area is named by the area, and one that found nothing names no products.</summary>
    [Fact]
    public async Task Texts_name_the_document_and_carry_no_money()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        await world.ReceiveAsync(product, BinAreas.IncomingCode, 5);
        var shelf = (await world.Admin.StartedAsync(world.Bin("A-01").Id)).Header;
        await world.Admin.SubmittedAsync(shelf.Id, confirmEmpty: true);
        var area = (await world.Admin.StartedAsync(world.Area(BinKind.Incoming).Id)).Header;
        await world.Admin.CountedAsync(area.Id, CountTestData.Pile(product, 4, world.Boxed));
        await world.Admin.SubmittedAsync(area.Id);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var priced = OrderTestData.Order(world, customer.Id, new OperationLine(product, 7) { UnitPrice = 1234.5m }) with { Priority = OrderPriority.Urgent };
        var order = (await world.Admin.ReservedAsync(priced)).Order.Header;
        using var client = await world.OperatorAsync([.. Orders, InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsApprove, InventoryPermissions.PriceView]);
        using var raw = await client.GetAsync("/api/notifications", Ct);

        Assert.Equal(
            [$"Acil sipariş: {order.Code} · {customer.Title} · 1 ürün", $"Onay bekleyen sayım: {area.Code} · Gelenler · 1 ürün", $"Onay bekleyen sayım: {shelf.Code} · A-01"],
            (await client.NotificationPageAsync()).Items.Select(i => i.Text));
        Assert.DoesNotContain("1234", await raw.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>
    /// The number is read at every navigation: how many queries it takes does not follow how many notifications there are, and goods an
    /// order waits for are looked at only while such a notification is unread.
    /// </summary>
    [Fact]
    public async Task The_queries_do_not_grow_with_the_notifications()
    {
        var told = await NotificationCases.CreateAsync(factory, "arrived");
        var world = told.At;
        await world.UrgentAsync(((await world.BearingAsync()).Id, 1));
        using var client = await world.OperatorAsync(Everything);
        await client.NotificationPageAsync();
        async Task<(int Summary, int Page)> CountAsync()
        {
            using var counter = new CommandCounter(factory, nameof(InventoryDbContext));
            await client.NotificationSummaryAsync();
            var summary = counter.Count;
            await client.NotificationPageAsync();
            return (summary, counter.Count - summary);
        }

        var few = await CountAsync();
        for (var i = 0; i < 8; i++)
        {
            var product = (await world.BearingAsync()).Id;
            await world.UrgentAsync((product, 1));
            var order = await world.OrderedAsync((product, 5));
            await world.ReceiveAsync(product, "B-01", 2);
            await world.NoteAsync(NotificationKind.ArrivedGoods, DocumentKind.CustomerOrder, order.Header.Id);
        }

        Assert.Equal(few, await CountAsync());
        TestContext.Current.TestOutputHelper?.WriteLine($"With unread arrivals: summary {few.Summary}, page {few.Page}.");
        await client.ReadAllNotificationsAsync(long.MaxValue);
        var read = await CountAsync();
        TestContext.Current.TestOutputHelper?.WriteLine($"Without: summary {read.Summary}, page {read.Page}.");
        Assert.Equal(1, read.Summary);
    }
}
