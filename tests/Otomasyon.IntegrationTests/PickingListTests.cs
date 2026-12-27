using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>T2-04, K1 to K10 and K22: opening a pick list, picking its lines the worker's way, closing it, and what a read repairs.</summary>
public sealed class PickingListTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static async Task<string> FieldAsync(HttpResponseMessage response) => (await StockOperationTestData.FieldErrorAsync(response)).Field;

    [Fact]
    public async Task A_list_plans_what_the_order_has_allocated_in_shelf_order_with_the_oldest_goods_first()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-02", "A-10", "B-01");
        var (first, second) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(first.Id, "A-10", 3, OrderTestData.Today.AddDays(-30));
        await world.ReceiveAsync(first.Id, "A-02", 5, OrderTestData.Today.AddDays(-2));
        await world.ReceiveAsync(second.Id, "B-01", 2);
        var order = await world.OrderedAsync((first.Id, 4), (second.Id, 6));

        using var opened = await world.Admin.OpenPickListAsync(order.Header.Id, note: " Acele ");
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        var list = await PickingTestData.ReadAsync<PickListDetail>(opened);

        Assert.Matches("^TL-[0-9]{6}$", list.Header.Code);
        Assert.Equal((order.Header.Code, order.Header.PartyName, true, "Acele"), (list.Header.SourceCode, list.Header.PartyName, list.Header.IsOpen, list.Header.Note));
        Assert.Equal([("A-02", first.Id, 1m), ("A-10", first.Id, 3m), ("B-01", second.Id, 2m)],
            list.Lines.Select(l => (l.SuggestedBinCode!, l.ProductId, l.Planned)));
        Assert.Equal([1, 2, 3], list.Lines.Select(l => l.LineNo));
        Assert.All(list.Lines, l => Assert.Equal((l.Planned, 0m, true, 0), (l.Remaining, l.Picked, l.OnSuggested >= l.Planned, l.Current.Count)));
        Assert.True(list.CanPick);
        // Nothing moved and nothing is locked: the list only names places.
        Assert.Equal((4m, 0m, 0m, 4m, 0m, 4m), (await world.Admin.ReservationAsync(order.Header.Id)).State(first.Id));
        Assert.Equal((list.Header.Id, list.Header.Code), ((await world.Admin.ReservationAsync(order.Header.Id)).OpenPickList!.Id, (await world.Admin.ReservationAsync(order.Header.Id)).OpenPickList!.Code));
    }

    /// <summary>The paper form asks the phone for a comma only where the unit takes one (T2-04, P-6).</summary>
    [Fact]
    public async Task A_line_says_whether_its_unit_takes_fractions()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (grease, bearing) = (await world.GreaseAsync(fractional: true), await world.BearingAsync());
        await world.ReceiveAsync(grease.Id, "A-01", 2.5m);
        await world.ReceiveAsync(bearing.Id, "A-01", 2);

        var list = await world.Admin.PickListOpenedAsync((await world.OrderedAsync((grease.Id, 1.5m), (bearing.Id, 1))).Header.Id);

        Assert.Equal([(grease.Id, true), (bearing.Id, false)], list.Lines.OrderBy(l => l.ProductId != grease.Id).Select(l => (l.ProductId, l.BaseUnitAllowsFraction)));
    }

    [Fact]
    public async Task What_only_a_counted_shelf_holds_gets_a_line_without_a_shelf()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        await world.ReceiveAsync(product.Id, "A-02", 5);
        var order = await world.OrderedAsync((product.Id, 6));
        await world.SetCountLockAsync("A-02", Guid.NewGuid());

        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);

        Assert.Equal([("A-01", 2m), (null, 4m)], list.Lines.Select(l => (l.SuggestedBinCode, l.Planned)));
        await world.SetCountLockAsync("A-02", null);
        // The count is over: the line now says where the goods are.
        var after = await world.Admin.PickListAsync(list.Header.Id);
        Assert.Equal(["A-02"], after.Lines[1].Current.Select(c => c.BinCode));
        Assert.Null(after.Lines[1].SuggestedBinCode);
    }

    [Fact]
    public async Task An_order_with_nothing_allocated_a_reservation_and_a_closed_order_get_no_list()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var waiting = await world.OrderedAsync((product.Id, 3));
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)))).Order.Header.Id;
        var cancelled = await world.OrderedAsync((product.Id, 1));
        await world.Admin.ActedAsync(cancelled.Header.Id, "cancel", new CancelOrderRequest(Key, cancelled.Header.Version));

        using var nothing = await world.Admin.OpenPickListAsync(waiting.Header.Id);
        using var reserved = await world.Admin.OpenPickListAsync(reservation);
        using var closed = await world.Admin.OpenPickListAsync(cancelled.Header.Id);
        using var unknown = await world.Admin.OpenPickListAsync(Guid.NewGuid());
        using var noKey = await world.Admin.OpenPickListAsync(waiting.Header.Id, " ");

        Assert.Equal(("orderId", PickRules.NothingAllocatedMessage), await StockOperationTestData.FieldErrorAsync(nothing));
        Assert.Equal("orderId", await FieldAsync(reserved));
        Assert.Equal("orderId", await FieldAsync(closed));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("idempotencyKey", await FieldAsync(noKey));
    }

    [Fact]
    public async Task An_order_has_one_open_list_and_a_form_sent_again_finds_its_own()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var (order, other) = (await world.OrderedAsync((product.Id, 3)), await world.OrderedAsync((product.Id, 3)));
        var key = Key;
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id, key);

        using var again = await world.Admin.OpenPickListAsync(order.Header.Id, key);
        using var second = await world.Admin.OpenPickListAsync(order.Header.Id);
        using var reused = await world.Admin.OpenPickListAsync(other.Header.Id, key);

        Assert.Equal((HttpStatusCode.OK, list.Header.Id), (again.StatusCode, (await PickingTestData.ReadAsync<PickListDetail>(again)).Header.Id));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var problem = await StockOperationTestData.ProblemAsync(second);
        Assert.Equal((list.Header.Id, list.Header.Code), (problem.GetProperty("list").GetProperty("id").GetGuid(), problem.GetProperty("list").GetProperty("code").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
    }

    [Fact]
    public async Task The_worker_picks_another_shelf_batch_and_quantity_and_the_list_says_so()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5, OrderTestData.Today.AddDays(-9), world.Open);
        await world.ReceiveAsync(product.Id, "A-02", 5, OrderTestData.Today.AddDays(-1), world.Boxed);
        var order = await world.OrderedAsync((product.Id, 5));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var line = Assert.Single(list.Lines);
        var other = (await world.QuantsAsync(product.Id)).Single(q => q.BinId == world.Bin("A-02").Id);

        var picked = await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, world.Bin("A-02").Id, 2, other.BatchId, world.Boxed));

        var after = Assert.Single(picked.List.Lines);
        Assert.Equal(("A-01", 5m, 2m, 3m), (after.SuggestedBinCode, after.Planned, after.Picked, after.Remaining));
        var part = Assert.Single(after.Parts);
        Assert.Equal(("A-02", "Kutulu", 2m, picked.Operation.MovementId, false), (part.BinCode, part.ConditionName, part.Quantity, part.MovementId, part.IsReversed));
        Assert.True(picked.List.Header.IsOpen);
    }

    [Fact]
    public async Task Raf_Sorgula_and_the_movement_history_name_the_order_of_what_was_picked()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 3));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var picked = await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 2));

        var outgoing = await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{world.Area(BinKind.Outgoing).Id}/contents", Ct);
        var movement = (await world.Admin.MovementsAsync($"?productId={product.Id}")).Items.Single(m => m.Id == picked.Operation.MovementId);

        Assert.Equal((2m, (string?)order.Header.Code), Assert.Single(outgoing!.Rows.Select(r => (r.Quantity, r.DocumentCode))));
        Assert.Equal($"/siparisler/{order.Header.Id}", movement.DocumentLink);
        Assert.Contains(order.Header.Code, movement.Document, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_paper_list_is_entered_in_one_movement_with_a_line_from_two_shelves_and_a_box()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var (first, second) = (await world.BearingAsync(), await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]));
        await world.ReceiveAsync(first.Id, "A-01", 5);
        await world.ReceiveAsync(first.Id, "A-02", 5);
        await world.ReceiveAsync(second.Id, "A-02", 24);
        var order = await world.OrderedAsync((first.Id, 5), (second.Id, 24));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var (one, two) = (list.Lines.Single(l => l.ProductId == first.Id), list.Lines.Single(l => l.ProductId == second.Id));

        var picked = await world.Admin.PickedAsync(list.Header.Id,
            new PickLineRequest(two.Id, world.Bin("A-02").Id, 2, UnitId: box.Id),
            new PickLineRequest(one.Id, world.Bin("A-01").Id, 2),
            new PickLineRequest(one.Id, world.Bin("A-02").Id, 3));

        Assert.Equal((false, (PickCloseKind?)PickCloseKind.Completed, 29m), (picked.List.Header.IsOpen, picked.List.Header.CloseKind, picked.List.Header.Picked));
        Assert.Equal([("A-01", 2m), ("A-02", 3m)], picked.List.Lines.Single(l => l.Id == one.Id).Parts.Select(p => (p.BinCode, p.Quantity)).Order());
        Assert.Equal(1, await world.InventoryAsync(db => Task.FromResult(db.StockMovements.Count(m => m.DocumentId == order.Header.Id && m.Kind == MovementKind.Pick))));
        Assert.Null((await world.Admin.ReservationAsync(order.Header.Id)).OpenPickList);
        await world.AssertOrderHoldsAsync(order.Header.Id, first.Id, second.Id);
    }

    [Fact]
    public async Task A_picking_sent_again_is_the_same_picking_and_another_body_under_its_key_a_conflict()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.ReceiveAsync(product.Id, "A-02", 5);
        var order = await world.OrderedAsync((product.Id, 5));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var line = list.Lines[0];
        var form = new PickRequest(Key, [new PickLineRequest(line.Id, world.Bin("A-01").Id, 5)]);

        var first = await PickingTestData.ReadAsync<PickResult>(await world.Admin.PickAsync(list.Header.Id, form));
        // The list is complete by now; the form is still answered, and with the same movement.
        var again = await PickingTestData.ReadAsync<PickResult>(await world.Admin.PickAsync(list.Header.Id, form));
        using var other = await world.Admin.PickAsync(list.Header.Id, form with { Lines = [form.Lines![0] with { Quantity = 4 }] });
        using var shelf = await world.Admin.PickAsync(list.Header.Id, form with { Lines = [form.Lines![0] with { FromBinId = world.Bin("A-02").Id }] });
        using var new1 = await world.Admin.PickAsync(list.Header.Id, form with { IdempotencyKey = Key });

        Assert.Equal((first.Operation.MovementId, true), (again.Operation.MovementId, again.Operation.AlreadyPosted));
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict), (other.StatusCode, shelf.StatusCode, new1.StatusCode));
        Assert.Equal(5m, await world.InAreaAsync(order.Header.Id, BinKind.Outgoing));
    }

    [Fact]
    public async Task A_line_takes_no_more_than_planned_and_only_from_a_place_of_the_location_that_gives()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 9);
        await world.ReceiveAsync(product.Id, "A-02", 9);
        var order = await world.OrderedAsync((product.Id, 5));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var line = list.Lines[0].Id;
        await world.SetCountLockAsync("A-02", Guid.NewGuid());

        async Task<string> Refused(params PickLineRequest[] lines)
        {
            using var response = await world.Admin.PickAsync(list.Header.Id, lines);
            return await FieldAsync(response);
        }

        var shelf = world.Bin("A-01").Id;
        Assert.Equal("lines", await Refused());
        Assert.Equal("lines[0].quantity", await Refused(new PickLineRequest(line, shelf, 6)));
        Assert.Equal("lines[1].quantity", await Refused(new PickLineRequest(line, shelf, 3), new PickLineRequest(line, shelf, 3)));
        Assert.Equal("lines[0].quantity", await Refused(new PickLineRequest(line, shelf, 0)));
        Assert.Equal("lines[0].quantity", await Refused(new PickLineRequest(line, shelf, 1.5m)));
        Assert.Equal("lines[0].lineId", await Refused(new PickLineRequest(Guid.NewGuid(), shelf, 1)));
        Assert.Equal("lines[0].unitId", await Refused(new PickLineRequest(line, shelf, 1, UnitId: Guid.NewGuid())));
        Assert.Equal("lines[0].fromBinId", await Refused(new PickLineRequest(line, elsewhere.Bin("A-01").Id, 1)));
        Assert.Equal("lines[0].fromBinId", await Refused(new PickLineRequest(line, world.Area(BinKind.Damaged).Id, 1)));
        Assert.Equal("lines[0].fromBinId", await Refused(new PickLineRequest(line, world.Bin("A-02").Id, 1)));
        Assert.Equal(0m, await world.InAreaAsync(order.Header.Id, BinKind.Outgoing));
    }

    [Fact]
    public async Task When_the_shelf_changed_the_line_shows_what_is_there_and_where_to_go_instead()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 5));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        Assert.Empty(list.Lines[0].Current);

        await world.MoveAsync(product.Id, "A-01", "A-02", 4);

        var line = (await world.Admin.PickListAsync(list.Header.Id)).Lines[0];
        Assert.Equal(("A-01", 1m, 5m), (line.SuggestedBinCode, line.OnSuggested, line.Remaining));
        Assert.Equal([("A-01", 1m), ("A-02", 4m)], line.Current.Select(c => (c.BinCode, c.Take)).Order());
    }

    [Fact]
    public async Task A_list_closes_with_a_reason_and_only_an_undone_picking_opens_one_the_system_closed()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 20);
        var order = await world.OrderedAsync((product.Id, 5));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var line = new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 2);
        var picked = await world.Admin.PickedAsync(list.Header.Id, line);

        using var noReason = await world.Admin.ClosePickListAsync(list.Header.Id, " ");
        using var closed = await world.Admin.ClosePickListAsync(list.Header.Id, "Yarın devam");
        using var again = await world.Admin.ClosePickListAsync(list.Header.Id, "Yarın devam");
        using var late = await world.Admin.PickAsync(list.Header.Id, line);

        Assert.Equal("reason", await FieldAsync(noReason));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Conflict), (closed.StatusCode, again.StatusCode, late.StatusCode));
        var after = await PickingTestData.ReadAsync<PickListDetail>(closed);
        Assert.Equal((false, (PickCloseKind?)PickCloseKind.Manual, "Yarın devam"), (after.Header.IsOpen, after.Header.CloseKind, after.Header.CloseReason));
        Assert.Equal(2m, await world.InAreaAsync(order.Header.Id, BinKind.Outgoing));

        // Closed by hand stays closed even when its picking is undone; the rest goes on a new list.
        await world.ReverseByApiAsync(picked.Operation.MovementId);
        Assert.False((await world.Admin.PickListAsync(list.Header.Id)).Header.IsOpen);
        var second = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var done = await world.Admin.PickedAsync(second.Header.Id, new PickLineRequest(second.Lines[0].Id, world.Bin("A-01").Id, 5));
        Assert.Equal(PickCloseKind.Completed, done.List.Header.CloseKind);

        await world.ReverseByApiAsync(done.Operation.MovementId);
        Assert.True((await world.Admin.PickListAsync(second.Header.Id)).Header.IsOpen);
    }

    [Fact]
    public async Task A_completed_list_whose_picking_is_undone_stays_closed_while_the_order_has_another_open_one()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 20);
        var order = await world.OrderedAsync((product.Id, 3));
        var first = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var picked = await world.Admin.PickedAsync(first.Header.Id, new PickLineRequest(first.Lines[0].Id, world.Bin("A-01").Id, 3));
        await world.Admin.ActedAsync(order.Header.Id, "quantities",
            new ChangeOrderQuantitiesRequest(Key, (await world.Admin.ReservationAsync(order.Header.Id)).Header.Version, [new OrderQuantity(product.Id, 5)]));
        var second = await world.Admin.PickListOpenedAsync(order.Header.Id);

        await world.ReverseByApiAsync(picked.Operation.MovementId);

        Assert.False((await world.Admin.PickListAsync(first.Header.Id)).Header.IsOpen);
        Assert.True((await world.Admin.PickListAsync(second.Header.Id)).Header.IsOpen);
        Assert.Equal([second.Header.Id], (await world.Admin.PickListsAsync($"orderId={order.Header.Id}")).Items.Select(l => l.Id));
    }

    [Fact]
    public async Task A_list_whose_order_is_done_another_way_closes_when_it_is_read()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 5));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);

        await world.Admin.ActedAsync(order.Header.Id, "deliver",
            new DeliverOrderRequest(Key, [new DeliverLine(product.Id, 5) { FromBinId = world.Bin("A-01").Id }]));

        Assert.Empty((await world.Admin.PickListsAsync($"orderId={order.Header.Id}")).Items);
        var after = await world.Admin.PickListAsync(list.Header.Id);
        Assert.Equal((false, (PickCloseKind?)PickCloseKind.SourceDone, 0m), (after.Header.IsOpen, after.Header.CloseKind, after.Header.Remaining));
    }

    [Fact]
    public async Task The_lists_are_filtered_and_paged_and_their_lines_read_one_by_one()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 20);
        var (first, second) = (await world.OrderedAsync((product.Id, 3)), await world.OrderedAsync((product.Id, 4)));
        var (one, two) = (await world.Admin.PickListOpenedAsync(first.Header.Id), await world.Admin.PickListOpenedAsync(second.Header.Id));
        using var closed = await world.Admin.ClosePickListAsync(one.Header.Id, "Vazgeçildi");
        Task<PickListPage> Page(string more) => world.Admin.PickListsAsync($"branchId={world.Branch.Id}{more}");

        Assert.Equal([two.Header.Id], (await Page(string.Empty)).Items.Select(l => l.Id));
        Assert.Equal([one.Header.Id], (await Page("&state=closed")).Items.Select(l => l.Id));
        Assert.Equal([two.Header.Id, one.Header.Id], (await Page("&state=all")).Items.Select(l => l.Id));
        Assert.Equal((2, 1), ((await Page("&state=all&take=1")).Total, (await Page("&state=all&take=1")).Items.Count));
        Assert.Equal([one.Header.Id], (await Page($"&state=all&q={first.Header.Code.ToLowerInvariant()}")).Items.Select(l => l.Id));
        Assert.Equal([two.Header.Id], (await Page($"&state=all&q={two.Header.Code}")).Items.Select(l => l.Id));
        var lines = (await world.Admin.GetFromJsonAsync<PickListLinePage>($"/api/picking/lines?branchId={world.Branch.Id}&state=all", Ct))!;
        Assert.Equal([(two.Header.Code, 4m, "A-01"), (one.Header.Code, 3m, "A-01")], lines.Items.Select(l => (l.Code, l.Planned, l.SuggestedBinCode!)));
        using var wrong = await world.Admin.GetAsync("/api/picking?state=belki", Ct);
        Assert.Equal("state", await FieldAsync(wrong));
    }

    [Fact]
    public async Task Every_step_asks_for_its_permission_and_for_access_at_the_location()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 20);
        var (order, another) = (await world.OrderedAsync((product.Id, 3)), await world.OrderedAsync((product.Id, 3)));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var line = new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 1);
        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "A-01");
        using var viewer = await world.OperatorAsync([PickListPermissions.View]);
        using var looker = await world.OperatorAsync(PickingTestData.Picker, BranchAccessLevel.View);
        using var stranger = await elsewhere.OperatorAsync(PickingTestData.Picker);
        using var nobody = await world.OperatorAsync([InventoryPermissions.StockView]);

        async Task<HttpStatusCode> Status(Task<HttpResponseMessage> sent)
        {
            using var response = await sent;
            return response.StatusCode;
        }

        foreach (var client in new[] { viewer, looker, stranger, nobody })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await Status(client.OpenPickListAsync(another.Header.Id)));
            Assert.Equal(HttpStatusCode.Forbidden, await Status(client.PickAsync(list.Header.Id, line)));
            Assert.Equal(HttpStatusCode.Forbidden, await Status(client.ClosePickListAsync(list.Header.Id, "Neden")));
        }

        Assert.False((await viewer.PickListAsync(list.Header.Id)).CanPick);
        Assert.False((await looker.PickListAsync(list.Header.Id)).CanPick);
        Assert.Equal(HttpStatusCode.Forbidden, await Status(stranger.GetAsync($"/api/picking/{list.Header.Id}", Ct)));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(nobody.GetAsync($"/api/picking/{list.Header.Id}", Ct)));
        Assert.Empty((await stranger.PickListsAsync("state=all")).Items);
        Assert.Equal(HttpStatusCode.NotFound, await Status(world.Admin.GetAsync($"/api/picking/{Guid.NewGuid()}", Ct)));

        // Picking and closing need no right to see orders, and an order's screen shows its list only to who may see lists.
        using var picker = await world.OperatorAsync(PickingTestData.Picker);
        Assert.True((await picker.PickedAsync(list.Header.Id, line)).List.CanPick);
        using var seller = await world.OperatorAsync([InventoryPermissions.ReservationsView]);
        Assert.Null((await seller.ReservationAsync(order.Header.Id)).OpenPickList);
    }

    [Theory]
    [InlineData(PickListPermissions.View, true, true, true)]
    [InlineData(PickListPermissions.Execute, true, false, true)]
    [InlineData(PickListPermissions.Export, true, false, false)]
    public async Task The_permissions_reach_the_starting_roles(string key, bool manager, bool sales, bool warehouse)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var roles = (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!;

        bool Has(string name) => roles.Single(r => r.Name == name).Permissions.Any(p => p.Key == key);

        Assert.Equal((manager, sales, warehouse, true),
            (Has(StartingRoles.BranchManager), Has(StartingRoles.Sales), Has(StartingRoles.Warehouse), Has(StartingRoles.Administrator)));
    }

    /// <summary>An order may have 500 products: opening, reading and picking read their places in one go (engine review, E-7).</summary>
    [Fact]
    public async Task A_list_is_opened_read_and_picked_in_as_many_queries_whatever_its_length()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        async Task<(int Open, int Read, int Pick)> CommandsAsync(int products)
        {
            var ids = new List<Guid>();
            for (var i = 0; i < products; i++)
            {
                var product = (await world.BearingAsync()).Id;
                await world.ReceiveAsync(product, "A-01", 2);
                await world.ReceiveAsync(product, "A-02", 3);
                ids.Add(product);
            }

            var order = (await world.OrderedAsync([.. ids.Select(id => (id, 5m))])).Header.Id;
            using var counter = new CommandCounter(factory, "InventoryDbContext");
            var list = await world.Admin.PickListOpenedAsync(order);
            var opened = counter.Count;
            Assert.Equal(products * 2, (await world.Admin.PickListAsync(list.Header.Id)).Lines.Count);
            var read = counter.Count - opened;
            await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, list.Lines[0].SuggestedBinId!.Value, 1));
            return (opened, read, counter.Count - opened - read);
        }

        Assert.Equal(await CommandsAsync(2), await CommandsAsync(8));
    }
}
