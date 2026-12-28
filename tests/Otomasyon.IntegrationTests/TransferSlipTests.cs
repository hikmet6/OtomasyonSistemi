using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Transfers;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Sevk fişi (T2-06, K5, K12, S31): every "Araç çıktı" writes one slip with a number of its own, together with its movement;
/// what was refused or sent again uses up no number; both sides read it and it says nothing of the sender's shelves.
/// </summary>
public sealed class TransferSlipTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private async Task<(TransferRoute Route, Guid Product)> PickedAsync(TransferRoute? shared = null)
    {
        var route = shared ?? await TransferRoute.CreateAsync(factory);
        var product = await route.Source.BearingAsync();
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, 5)));
        await route.PickedAsync(product.Id, 5, receive: true);
        return (route, product.Id);
    }

    /// <summary>The last number of the series; nothing else in this class's database draws one.</summary>
    private Task<int> LastNumberAsync() => ReportingModuleTests.ScalarAsync(
        factory, "SELECT CAST(ISNULL(last_used_value, 0) AS int) FROM sys.sequences WHERE name = 'DispatchSlipCodes'");

    private static string Address(TransferRoute route, Guid slip) => $"/api/transfers/{route.Document.Id}/slips/{slip}";

    [Fact]
    public async Task Every_vehicle_that_leaves_gets_a_slip_with_the_next_number()
    {
        var (first, _) = await PickedAsync();
        Assert.Empty((await first.ReadAsync()).Slips);

        var sent = await first.Source.Admin.DispatchedAsync(first.Document.Id);
        var number = await LastNumberAsync();

        Assert.Equal(TransferRules.SlipCodeFor(number), sent.Slip!.Code);
        Assert.Matches("^SF-[0-9]{6}$", sent.Slip.Code);
        Assert.Equal([sent.Slip], sent.Transfer.Slips);
        var row = await first.Source.InventoryAsync(db => db.TransferDispatchSlips.AsNoTracking().SingleAsync(s => s.TransferId == first.Document.Id, Ct));
        Assert.Equal((sent.Slip.Id, sent.Operation.MovementId, true), (row.Id, row.MovementId, row.CreatedBy is not null));

        var (second, _) = await PickedAsync(first);
        Assert.Equal(TransferRules.SlipCodeFor(number + 1), (await second.Source.Admin.DispatchedAsync(second.Document.Id)).Slip!.Code);
        Assert.Equal([sent.Slip], (await first.ReadAsync()).Slips);

        // The other steps write none.
        var taken = await first.Source.Admin.TakenOverAsync(first.Document.Id);
        Assert.Null(taken.Slip);
        Assert.Equal([sent.Slip], taken.Transfer.Slips);
    }

    [Fact]
    public async Task What_is_refused_or_sent_again_uses_up_no_number_and_writes_no_slip()
    {
        var (route, product) = await PickedAsync();
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var departure = (await route.ReadAsync()).Departure();
        TransferGoodsLine line = departure.Lines![0];
        var before = await LastNumberAsync();

        // Less than what waits is refused last of all, in the document step; more, by the balances.
        foreach (var quantity in new[] { 4m, 6m })
        {
            using var refused = await admin.DispatchTransferAsync(id, new DispatchTransferRequest(Key, [line with { Quantity = quantity }]));
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        }

        Assert.Equal(before, await LastNumberAsync());
        Assert.False(await route.Source.InventoryAsync(db => db.TransferDispatchSlips.AnyAsync(s => s.TransferId == id, Ct)));

        async Task<TransferOperationResult> SendAsync()
        {
            using var response = await admin.DispatchTransferAsync(id, departure);
            return await PickingTestData.ReadAsync<TransferOperationResult>(response);
        }

        var sent = await SendAsync();
        var again = await SendAsync();
        using var late = await admin.DispatchTransferAsync(id, departure with { IdempotencyKey = Key });

        Assert.Equal((true, sent.Slip), (again.Operation.AlreadyPosted, again.Slip));
        Assert.NotNull(sent.Slip);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal(before + 1, await LastNumberAsync());
        Assert.Single((await route.ReadAsync()).Slips);
        Assert.Equal(5m, await route.AtSourceAsync(product, BinKind.InTransit));
    }

    [Fact]
    public async Task Both_sides_read_what_left_and_neither_a_shelf_nor_a_price()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var source = route.Source;
        var (bearing, grease) = (await source.BearingAsync(), await source.GreaseAsync());
        await source.ReceiveAsync(bearing.Id, "A-01", 3, new DateOnly(2026, 1, 5), source.Boxed, lot: "L-7");
        await source.ReceiveAsync(bearing.Id, "A-01", 2, new DateOnly(2026, 2, 5), source.Boxed, lot: "L-7");
        await source.ReceiveAsync(bearing.Id, "A-01", 1, new DateOnly(2026, 3, 5), source.Open);
        await source.ReceiveAsync(grease.Id, "A-01", 4);
        route = route.For(await route.OpenedAsync(new TransferProduct(bearing.Id, 6), new TransferProduct(grease.Id, 4)));
        await route.PickedAsync(bearing.Id, 6);
        await route.PickedAsync(grease.Id, 4);
        var sent = (await source.Admin.DispatchedAsync(route.Document.Id)).Slip!;
        using var here = await source.OperatorAsync([TransferPermissions.View], BranchAccessLevel.View);
        using var there = await route.Target.OperatorAsync([TransferPermissions.View], BranchAccessLevel.View);

        foreach (var client in new[] { here, there })
        {
            Assert.Equal([sent], (await client.TransferAsync(route.Document.Id)).Slips);
            var text = await client.GetStringAsync(Address(route, sent.Id), Ct);
            var slip = JsonSerializer.Deserialize<DispatchSlip>(text, JsonSerializerOptions.Web)!;

            Assert.Equal(
                (sent.Code, (await route.ReadAsync()).Header.Code, source.Branch.Code, source.Branch.Name, route.Target.Branch.Code, route.Target.Branch.Name),
                (slip.Code, slip.TransferCode, slip.SourceBranchCode, slip.SourceBranchName, slip.TargetBranchCode, slip.TargetBranchName));
            await using var scope = factory.Services.CreateAsyncScope();
            Assert.Equal(await scope.ServiceProvider.GetRequiredService<ICompanyDirectory>().GetCompanyNameAsync(Ct), slip.CompanyName);
            Assert.False(string.IsNullOrEmpty(slip.CreatedByName));

            // Two batches of one lot are one line of the paper; what is opened is another.
            Assert.Equal(
                new[] { (bearing.InternalCode, (string?)"L-7", 5m), (bearing.InternalCode, null, 1m), (grease.InternalCode, null, 4m) }.Order(),
                slip.Lines.Select(l => (l.InternalCode, l.LotNo, l.Quantity)).Order());
            Assert.Equal("Kutulu", slip.Lines.Single(l => l.LotNo == "L-7").ConditionName);
            Assert.All(slip.Lines, l => Assert.All([l.Designation, l.BrandName, l.BaseUnitName, l.ConditionName], part => Assert.NotEmpty(part)));
            Assert.All(["A-01", "\"bin", "price", "cost", "supplier", "batch", "party"], word => Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>T2-08, K14: goods for an order travel under its number, and the paper says neither whose it is nor for how much.</summary>
    [Fact]
    public async Task The_slip_of_bound_goods_names_the_order_and_not_the_customer()
    {
        var (order, route, _) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(5, 2);
        var (unbound, _) = await PickedAsync(route);
        var plain = (await unbound.Source.Admin.DispatchedAsync(unbound.Document.Id)).Slip!;
        using var here = await route.Source.OperatorAsync([TransferPermissions.View], BranchAccessLevel.View);

        var text = await here.GetStringAsync(Address(route, (await route.ReadAsync()).Slips[0].Id), Ct);
        Assert.Equal(order.Header.Code, JsonSerializer.Deserialize<DispatchSlip>(text, JsonSerializerOptions.Web)!.OrderCode);
        Assert.All([order.Header.PartyName, "price", "party"], word => Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase));
        Assert.Null(JsonSerializer.Deserialize<DispatchSlip>(await here.GetStringAsync(Address(unbound, plain.Id), Ct), JsonSerializerOptions.Web)!.OrderCode);
    }

    [Fact]
    public async Task A_slip_is_read_under_its_own_transfer_by_who_sees_the_transfer()
    {
        var (route, _) = await PickedAsync();
        var slip = (await route.Source.Admin.DispatchedAsync(route.Document.Id)).Slip!;
        var (other, _) = await PickedAsync(route);
        var third = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "C-01");
        using var elsewhere = await third.OperatorAsync([TransferPermissions.View]);
        using var without = await route.Source.OperatorAsync([InventoryPermissions.StockView]);

        async Task<HttpStatusCode> StatusAsync(HttpClient client, string address)
        {
            using var response = await client.GetAsync(address, Ct);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(route.Source.Admin, Address(route, slip.Id)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(elsewhere, Address(route, slip.Id)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(without, Address(route, slip.Id)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(route.Source.Admin, Address(other, slip.Id)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(route.Source.Admin, Address(route, Guid.NewGuid())));
    }

    /// <summary>A vehicle that left before slips were written (only in development data) has none; the transfer goes on without it.</summary>
    [Fact]
    public async Task A_transfer_that_left_without_a_slip_is_taken_over_all_the_same()
    {
        var (route, product) = await PickedAsync();
        await route.SentAsync(product, 5);
        await route.Source.InventoryAsync(db => db.Transfers.Where(t => t.Id == route.Document.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.Status, TransferStatus.OnTheWay), Ct));

        Assert.Empty((await route.ReadAsync()).Slips);
        Assert.Equal(TransferStatus.Received, (await route.Source.Admin.TakenOverAsync(route.Document.Id)).Transfer.Header.Status);
    }
}
