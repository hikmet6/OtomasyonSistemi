using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Counting Gelenler and Hasarlı (T2-10, K1, K4): they are locked like a shelf while they are counted, each step that would
/// pass one is refused with a message that names the place (F-8), and only a count's own difference is written into them.
/// </summary>
public sealed class CountAreaTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string IntoIncoming = "Gelenler sayımda; sayım bitene kadar Gelenler'e mal konamaz.";

    private const string OutOfIncoming = "Gelenler sayımda; sayım bitene kadar Gelenler'den mal çıkamaz.";

    private const string IntoDamaged = "Hasarlı sayımda; sayım bitene kadar Hasarlı'ya mal konamaz.";

    private const string OutOfDamaged = "Hasarlı sayımda; sayım bitene kadar Hasarlı'dan mal çıkamaz.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>The step is refused with this message, whichever field carries it.</summary>
    private static async Task RefusedAsync(string message, Task<HttpResponseMessage> call)
    {
        using var response = await call;
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.False(response.IsSuccessStatusCode, "Written, but it should have been refused: " + message);
        var problem = JsonDocument.Parse(text).RootElement;
        Assert.Equal(message, problem.TryGetProperty("errors", out var errors)
            ? errors.EnumerateObject().First().Value[0].GetString()
            : problem.GetProperty("title").GetString());
    }

    /// <summary>A reason of the scope that asks for no note.</summary>
    private static async Task<StockReasonInfo> ReasonAsync(StockWorld world, StockReasonScope scope) =>
        (await world.Admin.GetFromJsonAsync<List<StockReasonInfo>>($"/api/stock/reasons?scope={scope}", Ct))!.First(r => !r.RequiresNote);

    private static Task<Guid?> LockAsync(StockWorld world, BinKind area)
    {
        var id = world.Area(area).Id;
        return world.InventoryAsync(db => db.Bins.AsNoTracking().Where(b => b.Id == id).Select(b => b.CountLockId).SingleAsync(Ct));
    }

    /// <summary>What lies where, of these products; a refused step leaves it as it was.</summary>
    private static async Task<List<string>> StockAsync(StockWorld world, params Guid[] products)
    {
        var rows = new List<string>();
        foreach (var product in products)
        {
            rows.AddRange((await world.QuantsAsync(product)).Where(q => q.Quantity != 0)
                .Select(q => $"{product:N} {q.BinId:N} {q.ConditionId:N} {q.DocumentId:N} {q.Quantity}").Order());
        }

        return rows;
    }

    [Theory]
    [InlineData(BinKind.Incoming)]
    [InlineData(BinKind.Damaged)]
    public async Task An_area_is_counted_blind_and_locked_like_a_shelf(BinKind kind)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var area = world.Area(kind);
        var key = Key;

        var count = await world.Admin.StartedAsync(area.Id, key);
        using var again = await world.Admin.StartCountAsync(area.Id, key);
        using var other = await world.Admin.StartCountAsync(area.Id);
        using var unconfirmed = await world.Admin.SubmitCountAsync(count.Header.Id);

        Assert.Equal((CountStatus.Counting, area.Code, kind), (count.Header.Status, count.Header.BinCode, count.Header.BinKind));
        Assert.Empty(count.Lines);
        Assert.Equal(count.Header.Id, await LockAsync(world, kind));
        Assert.Equal(("confirmEmpty", CountRules.ConfirmEmptyAreaMessage), await StockOperationTestData.FieldErrorAsync(unconfirmed));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(
            (HttpStatusCode.Conflict, $"{(kind == BinKind.Incoming ? "Gelenler" : "Hasarlı")} {count.Header.Code} sayımında."),
            await CountTestData.RefusedAsync(other));
    }

    [Theory]
    [InlineData(BinKind.Outgoing)]
    [InlineData(BinKind.Reserved)]
    [InlineData(BinKind.InTransit)]
    public async Task The_other_areas_are_not_counted(BinKind kind)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");

        using var refused = await world.Admin.StartCountAsync(world.Area(kind).Id);

        Assert.Equal(("binId", CountRules.NotCountableMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Null(await LockAsync(world, kind));
    }

    [Fact]
    public async Task While_Gelenler_is_counted_no_goods_come_into_it()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var world = route.Target;
        var (product, moved) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.ReceiveAsync(moved, "B-01", 5);
        var sound = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 4, 4, 0));
        var excess = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 2, 3, 0)));
        var transfer = await route.OpenedAsync(new TransferProduct(moved, 2));
        var bound = route.For(transfer);
        await bound.PickedAsync(moved, 2, receive: true);
        await world.Admin.DispatchedAsync(transfer.Header.Id);
        await world.DamageAsync(moved, "B-01", 1);
        var order = (await world.OrderedAsync((moved, 1))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("B-01").Id, 1));
        await world.Admin.StartedAsync(world.Incoming());
        var before = await StockAsync(world, product, moved);

        await RefusedAsync(IntoIncoming, world.Admin.ControlAsync(sound));
        await RefusedAsync(IntoIncoming, world.Admin.DecideAsync(excess.Id, excess.Of(DiscrepancyType.Excess), DiscrepancyDecision.Accept));
        await RefusedAsync(IntoIncoming, world.Admin.ReceiveTransferAsync(transfer.Header.Id, (await bound.ReadAsync()).Arrival()));
        await RefusedAsync(IntoIncoming, world.Admin.OrderActionAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(moved, 1, world.Incoming())])));
        await RefusedAsync(IntoIncoming, world.Admin.OperateAsync("/stock/moves", new StockOperationRequest(Key,
            [new OperationLine(moved, 1, FromBinId: world.Bin("B-01").Id, ToBinId: world.Incoming())])));
        await RefusedAsync(IntoIncoming, world.Admin.OperateAsync("/stock/damaged/restore", new StockOperationRequest(Key,
            [new OperationLine(moved, 1, FromBinId: world.Area(BinKind.Damaged).Id, ToBinId: world.Incoming())])));
        await RefusedAsync(IntoIncoming, world.Admin.OperateAsync("/stock/entries", new StockOperationRequest(Key,
            [new OperationLine(moved, 1, ToBinId: world.Incoming())], SupplierId: world.Supplier.Id)));

        Assert.Equal(before, await StockAsync(world, product, moved));
        await world.AssertLedgerMatchesBalancesAsync(moved);
    }

    [Fact]
    public async Task While_Gelenler_is_counted_no_goods_go_out_of_it()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var world = route.Source;
        var (product, came) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.ReceiveIntoIncomingAsync(product, 20, world.Boxed);
        var putaway = await world.Admin.OpenedAsync(PutawayTestData.Open(world, new PutawayLineRequest(product, world.Boxed, 3)));
        var list = await world.ListedAsync((product, 2));
        var order = await world.OrderedAsync((product, 2));
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var receipt = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(came, 2, 3, 0)));
        receipt = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Excess), DiscrepancyDecision.Accept);
        var plain = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(came, 2, 2, 0)));
        var (damage, waste, reversal) = (
            await ReasonAsync(world, StockReasonScope.Damage), await ReasonAsync(world, StockReasonScope.Waste), await ReasonAsync(world, StockReasonScope.Reversal));
        await world.Admin.StartedAsync(world.Incoming());
        var before = await StockAsync(world, product, came);
        OperationLine Named(decimal quantity = 1) => new(product, quantity, FromBinId: world.Incoming());

        await RefusedAsync(OutOfIncoming, world.Admin.ShelveAsync(putaway.Header.Id, putaway.Lines[0].Id, world.Bin("A-01").Id, 1));
        await RefusedAsync(OutOfIncoming, world.Admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Incoming(), 1)));
        await RefusedAsync(OutOfIncoming, world.Admin.SendIncomingAsync(new SendIncomingRequest(
            Key, world.Branch.Id, route.Target.Branch.Id, [new TransferIncomingLine(product, 1)])));
        await RefusedAsync(OutOfIncoming, world.Admin.OperateAsync("/stock/sales", new StockOperationRequest(Key, [Named()], PartyId: customer.Id)));
        await RefusedAsync(OutOfIncoming, world.Admin.OrderActionAsync(order.Header.Id, "deliver",
            new DeliverOrderRequest(Key, [new DeliverLine(product, 1) { FromBinId = world.Incoming() }])));
        await RefusedAsync(OutOfIncoming, world.Admin.ReserveAsync(StockOperationTestData.Reservation(world, customer.Id, Named())));
        await RefusedAsync(OutOfIncoming, world.Admin.OperateAsync("/stock/waste", new StockOperationRequest(Key, [Named()], ReasonId: waste.Id)));
        await RefusedAsync(OutOfIncoming, world.Admin.OperateAsync("/stock/damaged", new StockOperationRequest(Key, [Named()], ReasonId: damage.Id)));
        await RefusedAsync(OutOfIncoming, world.Admin.OperateAsync("/stock/moves", new StockOperationRequest(Key,
            [Named() with { ToBinId = world.Bin("A-01").Id }])));
        await RefusedAsync(IntoIncoming, world.Admin.OperateAsync("/stock/condition-changes", new StockOperationRequest(Key,
            [Named() with { FromConditionId = world.Boxed, ToConditionId = world.Open }])));
        await RefusedAsync(OutOfIncoming, world.Admin.CancelReceiptAsync(plain.Id, new CancelReceiptRequest(reversal.Id)));
        var decided = receipt.Of(DiscrepancyType.Excess);
        await RefusedAsync(OutOfIncoming, world.Admin.StepAsync(receipt.Id, decided, "undo", new UndoDiscrepancyRequest(decided.Version, reversal.Id)));

        Assert.Equal(before, await StockAsync(world, product, came));
        await world.AssertLedgerMatchesBalancesAsync(product);
    }

    [Fact]
    public async Task A_pick_that_names_no_place_passes_by_Gelenler_while_it_is_counted()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.BearingAsync()).Id;
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveIntoIncomingAsync(product, 5, date: new DateOnly(2020, 1, 1));
        await world.ReceiveAsync(product, "AA01", 2);
        await world.Admin.StartedAsync(world.Incoming());

        await world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(Key, [new OperationLine(product, 2)], world.Branch.Id, customer.Id));
        using var more = await world.Admin.OperateAsync("/stock/sales", new StockOperationRequest(Key, [new OperationLine(product, 1)], world.Branch.Id, customer.Id));

        Assert.Equal((5m, 0m), (await world.QuantityAsync(product, BinAreas.IncomingCode), await world.QuantityAsync(product, "AA01")));
        Assert.Equal(HttpStatusCode.Conflict, more.StatusCode);
    }

    [Fact]
    public async Task What_a_transfer_brings_for_an_order_goes_to_Gidecekler_and_does_not_wait_for_the_count_of_Gelenler()
    {
        var start = await TransferRoute.CreateAsync(factory);
        var (order, route, product) = await start.BoundAsync(stock: 3, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await route.Target.Admin.StartedAsync(route.Target.Incoming());

        await route.Target.Admin.TakenOverAsync(route.Document.Id, (await route.ReadAsync()).Arrival().Lines!.ToArray());

        Assert.Equal(3m, await route.Target.InAreaAsync(order.Header.Id, BinKind.Outgoing));
    }

    [Fact]
    public async Task While_Hasarli_is_counted_nothing_passes_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (product, came) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.ReceiveAsync(product, "AA01", 5);
        await world.DamageAsync(product, "AA01", 2);
        var held = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(came, 4, 4, 2)));
        var pending = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(came, 3, 2, 1)));
        pending = await world.Admin.DecidedAsync(pending.Id, pending.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Return);
        var (withDamaged, withExcess) = (
            await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(came, 5, 4, 1), ReceiptTestData.Line(product, 7, 7, 0)),
            await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(came, 5, 6, 0)));
        var damage = await ReasonAsync(world, StockReasonScope.Damage);
        await world.Admin.StartedAsync(world.Area(BinKind.Damaged).Id);
        var before = await StockAsync(world, product, came);

        await RefusedAsync(IntoDamaged, world.Admin.ControlAsync(withDamaged));
        await RefusedAsync(IntoDamaged, world.Admin.ControlAsync(withExcess));
        await RefusedAsync(IntoDamaged, world.Admin.OperateAsync("/stock/damaged", new StockOperationRequest(Key,
            [new OperationLine(product, 1, FromBinId: world.Bin("AA01").Id)], ReasonId: damage.Id)));
        await RefusedAsync(OutOfDamaged, world.Admin.OperateAsync("/stock/damaged/restore", new StockOperationRequest(Key,
            [new OperationLine(product, 1, FromBinId: world.Area(BinKind.Damaged).Id, ToBinId: world.Bin("AA01").Id)])));
        await RefusedAsync(OutOfDamaged, world.Admin.OperateAsync("/stock/damaged/restore", new StockOperationRequest(Key,
            [new OperationLine(product, 1, ToBinId: world.Bin("AA01").Id)], world.Branch.Id)));
        await RefusedAsync(OutOfDamaged, world.Admin.DecideAsync(held.Id, held.Of(DiscrepancyType.Excess), DiscrepancyDecision.Accept));
        await RefusedAsync(IntoDamaged, world.Admin.DecideAsync(held.Id, held.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Accept));
        await RefusedAsync(OutOfDamaged, world.Admin.StepAsync(pending.Id, pending.Of(DiscrepancyType.Damaged), "returned"));

        Assert.Equal(before, await StockAsync(world, product, came));
        await world.AssertLedgerMatchesBalancesAsync(came);
    }

    [Theory]
    [InlineData(BinKind.Incoming)]
    [InlineData(BinKind.Damaged)]
    public async Task A_correction_entry_still_does_not_write_into_an_area(BinKind kind)
    {
        // K4: the areas open for a count's own difference, not for everything written with its kind.
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.BearingAsync()).Id;
        var reason = await ReasonAsync(world, StockReasonScope.Adjustment);

        using var refused = await world.Admin.OperateAsync("/stock/entries/adjustments", new StockOperationRequest(Key,
            [new OperationLine(product, 1, ToBinId: world.Area(kind).Id)], ReasonId: reason.Id));
        var posted = await world.PostAsync(new PostingRequest(MovementKind.CountAdjustment,
            [new PostingLine(product, 1, To: new StockTarget(world.Area(kind).Id))], Reason: "Sayım farkı"));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("olamaz", posted.Failure!.Message, StringComparison.Ordinal);
        Assert.Empty(await world.QuantsAsync(product));
    }
}
