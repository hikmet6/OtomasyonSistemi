using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Every keyed write of issue 11 is written once per key: the same form again answers with the first movement, another
/// form under the same key is a 409, and 16 copies sent at once leave one movement (issue 11, acceptance 7).
/// </summary>
public sealed class StockEndpointIdempotencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Copies = 16;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>One keyed route and its form for a key and a quantity; every form is valid in the world below.</summary>
    private sealed record Route(string Url, Func<string, decimal, object> Body);

    private async Task<(StockWorld World, Guid ProductId, Route[] Routes)> SetupAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 200, condition: world.Boxed);
        await world.PostedAsync(new PostingRequest(MovementKind.MarkDamaged,
            [new PostingLine(product.Id, 20, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 40)))).Order.Header.Id;
        var waste = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kayıp");
        var correction = await world.Admin.ReasonAsync(StockReasonScope.Correction, "Yanlış rafa konmuş");
        var adjustment = await world.Admin.ReasonAsync(StockReasonScope.Adjustment, "Rafta bulundu, sistemde yoktu");
        var (aa01, aa02, branch) = (world.Bin("AA01").Id, world.Bin("AA02").Id, world.Branch.Id);

        Route[] routes =
        [
            new("/api/stock/entries", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q, ToBinId: aa01)], SupplierId: world.Supplier.Id)),
            new("/api/stock/entries/adjustments", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q, ToBinId: aa01)], ReasonId: adjustment.Id)),
            new("/api/stock/sales", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q)], branch, customer.Id)),
            new("/api/stock/waste", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q)], branch, ReasonId: waste.Id)),
            new("/api/stock/internal-use", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q)], branch)),
            new("/api/stock/moves", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q, FromBinId: aa01, ToBinId: aa02)])),
            new("/api/stock/corrections", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q, FromBinId: aa01, ToBinId: aa02)], ReasonId: correction.Id)),
            new("/api/stock/condition-changes", (key, q) => new StockOperationRequest(key,
                [new OperationLine(product.Id, q, FromBinId: aa01, FromConditionId: world.Boxed, ToConditionId: world.Open)])),
            new("/api/stock/damaged", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q)], branch)),
            new("/api/stock/damaged/restore", (key, q) => new StockOperationRequest(key, [new OperationLine(product.Id, q, ToBinId: aa01)], branch)),
            new("/api/orders", (key, q) => new CreateOrderRequest(key, branch, customer.Id, null, null, [new OperationLine(product.Id, q)])),
            new($"/api/orders/{reservation}/lines", (key, q) => new AddOrderLinesRequest(key, [new OperationLine(product.Id, q)])),
            new($"/api/orders/{reservation}/deliver", (key, q) => new DeliverOrderRequest(key, [new DeliverLine(product.Id, q)])),
            new($"/api/orders/{reservation}/return", (key, q) => new ReturnOrderRequest(key, [new ReturnLine(product.Id, q)])),
        ];
        return (world, product.Id, routes);
    }

    /// <summary>The movement a response names and whether it was already there: a stock operation or a reservation answer.</summary>
    private static async Task<(Guid MovementId, bool AlreadyPosted)> PostedAsync(HttpResponseMessage response, string url)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {body}");
        var root = JsonDocument.Parse(body).RootElement;
        var operation = root.TryGetProperty("operation", out var inner) ? inner : root;
        return (operation.GetProperty("movementId").GetGuid(), operation.GetProperty("alreadyPosted").GetBoolean());
    }

    [Fact]
    public async Task The_same_form_twice_is_one_movement_and_another_form_under_the_key_is_a_conflict()
    {
        var (world, productId, routes) = await SetupAsync();

        foreach (var route in routes)
        {
            var key = StockOperationTestData.NewKey();
            var before = await world.MovementCountAsync();

            using var first = await world.Admin.PostAsJsonAsync(route.Url, route.Body(key, 1), Ct);
            var written = await PostedAsync(first, route.Url);
            using var again = await world.Admin.PostAsJsonAsync(route.Url, route.Body(key, 1), Ct);
            var repeated = await PostedAsync(again, route.Url);
            using var changed = await world.Admin.PostAsJsonAsync(route.Url, route.Body(key, 2), Ct);

            Assert.False(written.AlreadyPosted, route.Url);
            Assert.Equal((written.MovementId, true), repeated);
            Assert.True(changed.StatusCode == HttpStatusCode.Conflict, $"{route.Url}: {(int)changed.StatusCode}");
            Assert.Equal(StockPosting.KeyReusedMessage, (await StockOperationTestData.ProblemAsync(changed)).GetProperty("detail").GetString());
            Assert.Equal(before + 1, await world.MovementCountAsync());
        }

        await world.AssertLedgerMatchesBalancesAsync(productId);
    }

    /// <summary>Without a key a form sent twice (a lost answer, a double click) would be two movements (T1-18).</summary>
    [Fact]
    public async Task A_form_without_a_key_is_refused_and_writes_nothing()
    {
        var (world, _, routes) = await SetupAsync();
        var before = await world.MovementCountAsync();
        (string? Key, string Message)[] refusals =
        [
            (null, PickRules.KeyRequiredMessage),
            (" ", PickRules.KeyRequiredMessage),
            (new string('a', MovementRules.KeyLength + 1), $"İşlem anahtarı en çok {MovementRules.KeyLength} karakter olabilir."),
        ];

        foreach (var route in routes)
        {
            foreach (var (key, message) in refusals)
            {
                using var refused = await world.Admin.PostAsJsonAsync(route.Url, route.Body(key!, 1), Ct);
                Assert.Equal(("idempotencyKey", message), await StockOperationTestData.FieldErrorAsync(refused));
            }
        }

        Assert.Equal(before, await world.MovementCountAsync());
    }

    [Fact]
    public async Task Sixteen_copies_sent_at_once_leave_one_movement()
    {
        var (world, productId, routes) = await SetupAsync();

        foreach (var route in routes)
        {
            var key = StockOperationTestData.NewKey();
            var before = await world.MovementCountAsync();

            var answers = await StartLine.RunAsync(Copies, async _ =>
            {
                using var response = await world.Admin.PostAsJsonAsync(route.Url, route.Body(key, 1), Ct);
                return await PostedAsync(response, route.Url);
            });

            Assert.Single(answers.Select(a => a.MovementId).Distinct());
            Assert.Single(answers, a => !a.AlreadyPosted);
            Assert.Equal(before + 1, await world.MovementCountAsync());
        }

        await world.AssertLedgerMatchesBalancesAsync(productId);
    }
}
