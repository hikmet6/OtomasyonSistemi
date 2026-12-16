using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Hareket Geçmişi, Ayrıntılı Liste and a movement's detail (issue 15, step 4): one row per ledger line saying where
/// from and where to (K3) for every kind, the quantity as entered, the line-level card and bin filters, the detail
/// paged over an opening part's 500 lines, location access (K1).
/// </summary>
public sealed class MovementLineTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_kind_says_where_from_and_where_to()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var at = world.Branch.Code;
        var bearing = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var receipt = await world.ReceiveAsync(bearing.Id, "AA01", 20, condition: world.Boxed, lot: "L-7");
        var sale = await world.SellAsync(bearing.Id, "AA01", 3, customer.Id);
        var move = await world.MoveAsync(bearing.Id, "AA01", "AA02", 4);
        var change = await world.PostedAsync(new PostingRequest(MovementKind.ConditionChange,
            [new PostingLine(bearing.Id, 1, From: new StockSource(null, world.Bin("AA02").Id, ConditionId: world.Boxed), To: new StockTarget(world.Bin("AA02").Id, world.Open))]));
        var damaged = await world.PostedAsync(new PostingRequest(MovementKind.MarkDamaged,
            [new PostingLine(bearing.Id, 1, From: new StockSource(null, world.Bin("AA01").Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));
        var reservation = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(
            world, customer.Id, new OperationLine(bearing.Id, 2, FromBinId: world.Bin("AA01").Id)));
        using var deliver = await world.Admin.PostAsJsonAsync(
            $"/api/reservations/{reservation.Reservation.Header.Id}/deliver", new DeliverReservationRequest(StockOperationTestData.NewKey()), Ct);
        Assert.Equal(HttpStatusCode.OK, deliver.StatusCode);
        var (_, approval) = await world.CountedAndApprovedAsync("AA02",
            CountTestData.Pile(bearing.Id, 2, world.Boxed), CountTestData.Pile(bearing.Id, 1, world.Open));
        var reversal = (await world.ReverseAsync(sale.MovementId, "Yanlış girildi")).Posted!;
        var code = reservation.Reservation.Header.Code;

        async Task<MovementLineRow> LineAsync(Guid movementId) => Assert.Single((await world.Admin.MovementAsync(movementId)).Lines);

        var lines = await world.Admin.MovementLinesAsync($"?productId={bearing.Id}&kind=Deliver");
        var delivered = Assert.Single(lines.Items);
        Assert.Equal(("—", $"AA01 · {at} · Kutulu"), Places(await LineAsync(receipt.MovementId)));
        Assert.Equal(($"AA01 · {at} · Kutulu", "—"), Places(await LineAsync(sale.MovementId)));
        Assert.Equal(($"AA01 · {at} · Kutulu", $"AA02 · {at} · Kutulu"), Places(await LineAsync(move.MovementId)));
        Assert.Equal(($"AA02 · {at} · Kutulu", $"AA02 · {at} · Açık"), Places(await LineAsync(change.MovementId)));
        Assert.Equal(($"AA01 · {at} · Kutulu", $"Hasarlı · {at} · Kutulu"), Places(await LineAsync(damaged.MovementId)));
        Assert.Equal(($"AA01 · {at} · Kutulu", $"Ayrılanlar {code} · {at} · Kutulu"), Places(await LineAsync(reservation.Operation.MovementId)));
        Assert.Equal(($"Ayrılanlar {code} · {at} · Kutulu", "—"), Places(delivered));
        Assert.Equal(($"AA02 · {at} · Kutulu", "—"), Places(await LineAsync(approval!.MovementId!.Value)));
        Assert.Equal(("—", $"AA01 · {at} · Kutulu"), Places(await LineAsync(reversal.MovementId)));
        var received = await LineAsync(receipt.MovementId);
        Assert.Equal((bearing.InternalCode, bearing.Designation, "L-7", "Kutulu", at), (received.InternalCode, received.Designation, received.LotNo, received.Condition, received.BranchCode));
        Assert.Equal(($"Ayırma · {code}", "Teslim", customer.Title), (delivered.Document, delivered.KindName, delivered.PartyName));
        Assert.Equal(sale.MovementId, (await LineAsync(reversal.MovementId)).ReversesMovementId);
        Assert.Equal(reversal.MovementId, (await LineAsync(sale.MovementId)).ReversedByMovementId);
    }

    [Fact]
    public async Task A_card_that_does_not_track_conditions_names_it_in_its_column_only_and_shows_the_unit_as_entered()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var bearing = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var grease = await world.GreaseAsync();
        var boxes = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(bearing.Id, 2, box.Id, To: new StockTarget(world.Bin("AA01").Id, world.Boxed), Batch: world.Bought())]));
        var pieces = await world.ReceiveAsync(grease.Id, "AA01", 24);

        var inBoxes = Assert.Single((await world.Admin.MovementAsync(boxes.MovementId)).Lines);
        var inPieces = Assert.Single((await world.Admin.MovementAsync(pieces.MovementId)).Lines);

        Assert.Equal($"2 {box.Name} (= 24 {world.Piece.Name})", inBoxes.QuantityText);
        Assert.Equal((24m, 2m, box.Name, world.Piece.Name), (inBoxes.Quantity, inBoxes.EnteredQuantity!.Value, inBoxes.EnteredUnit, inBoxes.BaseUnit));
        Assert.Equal($"24 {world.Piece.Name}", inPieces.QuantityText);
        Assert.Equal(("—", $"AA01 · {world.Branch.Code}"), Places(inPieces));
        Assert.Equal("Belirtilmemiş", inPieces.Condition);
    }

    [Fact]
    public async Task The_card_and_bin_filters_keep_lines_not_whole_movements()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var one = await world.GreaseAsync();
        var two = await world.GreaseAsync();
        var both = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
        [
            new PostingLine(one.Id, 1, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought()),
            new PostingLine(two.Id, 2, To: new StockTarget(world.Bin("AA02").Id), Batch: world.Bought()),
            new PostingLine(one.Id, 3, To: new StockTarget(world.Bin("AA02").Id), Batch: world.Bought()),
        ]));
        var later = await world.ReceiveAsync(two.Id, "AA01", 4);
        var at = $"?branchId={world.Branch.Id}";

        async Task<IEnumerable<(Guid, int)>> KeysAsync(string query) =>
            (await world.Admin.MovementLinesAsync(at + query)).Items.Select(l => (l.MovementId, l.LineNo));

        Assert.Equal([(later.MovementId, 1), (both.MovementId, 1), (both.MovementId, 2), (both.MovementId, 3)], await KeysAsync(string.Empty));
        Assert.Equal([(both.MovementId, 1), (both.MovementId, 3)], await KeysAsync($"&productId={one.Id}"));
        Assert.Equal([(both.MovementId, 2), (both.MovementId, 3)], await KeysAsync($"&binId={world.Bin("AA02").Id}"));
        Assert.Equal([(both.MovementId, 3)], await KeysAsync($"&binId={world.Bin("AA02").Id}&productId={one.Id}"));
        Assert.Equal([(both.MovementId, 2), (both.MovementId, 3)], await KeysAsync("&skip=2&take=2"));
        var counted = await world.Admin.MovementLinesAsync(at + "&take=1");
        Assert.Equal((4, false), (counted.Total, counted.TotalIsCapped));
        Assert.Equal(HttpStatusCode.BadRequest, (await world.Admin.RefusedAsync("/reports/movement-lines?binId=x")).Status);
    }

    [Fact]
    public async Task An_opening_parts_detail_is_paged_over_its_five_hundred_lines()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var opening = await world.OpeningAsync(grease.Id, "AA01", 500);

        var first = await world.Admin.MovementAsync(opening.MovementId);
        var middle = await world.Admin.MovementAsync(opening.MovementId, "?skip=200&take=200");
        var last = await world.Admin.MovementAsync(opening.MovementId, "?skip=400&take=200");

        Assert.Equal((500, 500, ReportLimits.DefaultTake), (first.LineTotal, first.Header.LineCount, first.Lines.Count));
        Assert.Equal(Enumerable.Range(201, 200), middle.Lines.Select(l => l.LineNo));
        Assert.Equal(Enumerable.Range(401, 100), last.Lines.Select(l => l.LineNo));
        Assert.Equal("Açılış stoğu", first.Header.KindName);
    }

    [Fact]
    public async Task The_detail_keeps_to_the_users_locations_and_says_when_a_movement_is_not_there()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var grease = await world.GreaseAsync();
        var mine = await world.ReceiveAsync(grease.Id, "AA01", 1);
        var theirs = await other.ReceiveAsync(grease.Id, "BB01", 1);
        var reader = await world.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);

        var seen = await reader.MovementAsync(mine.MovementId);
        var refused = await reader.RefusedAsync($"/reports/movements/{theirs.MovementId}");
        var missing = await reader.RefusedAsync($"/reports/movements/{Guid.NewGuid()}");
        var lines = await reader.MovementLinesAsync($"?productId={grease.Id}");

        Assert.Equal(mine.MovementId, seen.Header.Id);
        Assert.False(seen.CanReverse);
        Assert.Equal((HttpStatusCode.Forbidden, "Bu lokasyonun stoğuna erişiminiz yok."), (refused.Status, refused.Message));
        Assert.Equal((HttpStatusCode.NotFound, "Hareket bulunamadı."), (missing.Status, missing.Message));
        Assert.Equal([mine.MovementId], lines.Items.Select(l => l.MovementId));
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.RefusedAsync($"/reports/movement-lines?branchId={other.Branch.Id}")).Status);
        Assert.True((await world.Admin.MovementAsync(mine.MovementId)).CanReverse);
    }

    private static (string Source, string Target) Places(MovementLineRow line) => (line.Source, line.Target);
}
