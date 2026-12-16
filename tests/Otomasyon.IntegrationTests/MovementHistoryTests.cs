using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Hareket Geçmişi, Liste (issue 15, step 3): one row per movement, the latest first, answering who, when, with which
/// document and what; every filter alone and in pairs; paging and the capped total; location access (K1), the
/// permission and its channel.
/// </summary>
public sealed class MovementHistoryTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_row_says_who_when_with_which_document_and_what()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var bearing = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var receipt = await world.ReceiveAsync(bearing.Id, "AA01", 10, condition: world.Boxed);
        var sale = await world.SellAsync(bearing.Id, "AA01", 2, customer.Id);
        var reservation = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(
            world, customer.Id, new OperationLine(bearing.Id, 1, FromBinId: world.Bin("AA01").Id)));

        var list = await world.Admin.MovementsAsync($"?branchId={world.Branch.Id}");

        Assert.Equal([reservation.Operation.MovementId, sale.MovementId, receipt.MovementId], list.Items.Select(r => r.Id));
        Assert.Equal((3, false), (list.Total, list.TotalIsCapped));
        var sold = list.Items[1];
        Assert.Equal(("Satış", "Test Yönetici", customer.Code, customer.Title, world.Branch.Code, 1, string.Empty),
            (sold.KindName, sold.UserName, sold.PartyCode, sold.PartyName, sold.BranchCode, sold.LineCount, sold.Document));
        Assert.Equal($"{bearing.Designation} (2 {world.Piece.Name})", sold.Products);
        var reserved = list.Items[0];
        Assert.Equal(($"Ayırma · {reservation.Reservation.Header.Code}", $"/ayrilanlar/{reservation.Reservation.Header.Id}", (int)DocumentKind.Reservation),
            (reserved.Document, reserved.DocumentLink, reserved.DocumentKind));
        Assert.Equal("Stok girişi", list.Items[2].KindName);
        Assert.InRange(list.Items[2].CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task The_card_bin_document_user_party_and_kind_filters_keep_only_their_movements()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03");
        var one = await world.BearingAsync();
        var two = await world.GreaseAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var receiptOne = await world.ReceiveAsync(one.Id, "AA01", 10, condition: world.Boxed);
        var receiptTwo = await world.ReceiveAsync(two.Id, "AA02", 10);
        var move = await world.MoveAsync(one.Id, "AA01", "AA03", 4);
        var sale = await world.SellAsync(two.Id, "AA02", 1, customer.Id);
        var (count, approval) = await world.CountedAndApprovedAsync("AA03", CountTestData.Pile(one.Id, 3, world.Boxed));
        var worker = await world.OperatorAsync([InventoryPermissions.StockEntryCreate, InventoryPermissions.MovementsView]);
        await worker.OperatedAsync("/stock/entries", new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(two.Id, 5, ToBinId: world.Bin("AA03").Id)], SupplierId: world.Supplier.Id));
        var workerMovement = (await world.Admin.MovementsAsync($"?branchId={world.Branch.Id}&take=1")).Items.Single();
        var at = $"?branchId={world.Branch.Id}";

        async Task<IEnumerable<Guid>> IdsAsync(string query) => (await world.Admin.MovementsAsync(at + query)).Items.Select(r => r.Id);

        Assert.Equal([approval!.MovementId!.Value, move.MovementId, receiptOne.MovementId], await IdsAsync($"&productId={one.Id}"));
        Assert.Equal([workerMovement.Id, approval.MovementId.Value, move.MovementId], await IdsAsync($"&binId={world.Bin("AA03").Id}"));
        Assert.Equal([move.MovementId, receiptOne.MovementId], await IdsAsync($"&binId={world.Bin("AA01").Id}"));
        Assert.Equal([approval.MovementId.Value], await IdsAsync($"&document={count.Header.Code.ToLowerInvariant()}"));
        Assert.Equal([approval.MovementId.Value], await IdsAsync($"&documentKind=CountSession&documentId={count.Header.Id}"));
        Assert.Empty(await IdsAsync("&document=SAY-999999"));
        Assert.Equal([workerMovement.Id], await IdsAsync($"&userId={workerMovement.UserId}"));
        Assert.Equal([sale.MovementId], await IdsAsync($"&partyId={customer.Id}"));
        Assert.Equal([sale.MovementId], await IdsAsync("&kind=Sale"));
        Assert.Equal([move.MovementId], await IdsAsync($"&kind=Move&productId={one.Id}"));
        Assert.Empty(await IdsAsync($"&kind=Sale&productId={one.Id}"));
        Assert.Equal([sale.MovementId, receiptTwo.MovementId], await IdsAsync($"&productId={two.Id}&binId={world.Bin("AA02").Id}"));
        Assert.Equal([workerMovement.Id], await IdsAsync($"&productId={two.Id}&userId={workerMovement.UserId}"));
        Assert.NotEqual(world.AdminId, workerMovement.UserId);
    }

    [Fact]
    public async Task Bad_filters_are_refused_in_Turkish()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal((HttpStatusCode.BadRequest, "productId", "Süzgeç geçersiz; sayfayı yenileyip yeniden deneyin."),
            await world.Admin.RefusedAsync("/reports/movements?productId=abc"));
        Assert.Equal((HttpStatusCode.BadRequest, "kind", "Süzgeç geçersiz; sayfayı yenileyip yeniden deneyin."),
            await world.Admin.RefusedAsync("/reports/movements?kind=Uçuş"));
        Assert.Equal(HttpStatusCode.BadRequest, (await world.Admin.RefusedAsync("/reports/movements?from=31.12.2026")).Status);
        Assert.Equal((HttpStatusCode.BadRequest, "to", "Bitiş tarihi başlangıçtan önce olamaz."),
            await world.Admin.RefusedAsync($"/reports/movements?from={today}&to={yesterday}"));
        Assert.Equal((HttpStatusCode.BadRequest, "to", "Tarih 01.01.2000 ile 31.12.2100 arasında olmalı."),
            await world.Admin.RefusedAsync("/reports/movements?to=9999-12-31"));
        Assert.Equal((HttpStatusCode.BadRequest, "from", "Tarih 01.01.2000 ile 31.12.2100 arasında olmalı."),
            await world.Admin.RefusedAsync("/reports/movements?from=0001-01-01"));
        Assert.Equal("receiptFrom", (await world.Admin.RefusedAsync("/reports/stock-balances?receiptFrom=0001-01-01")).Field);
        Assert.Equal("take", (await world.Admin.RefusedAsync("/reports/movements?take=201")).Field);
        Assert.Equal("skip", (await world.Admin.RefusedAsync("/reports/movements?skip=-1")).Field);
        Assert.Equal("document", (await world.Admin.RefusedAsync("/reports/movements?document=" + new string('A', 21))).Field);
    }

    [Fact]
    public async Task Pages_follow_one_another_without_repeats_or_gaps_the_latest_first()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var posted = new List<Guid>();
        for (var i = 0; i < 7; i++)
        {
            posted.Add((await world.ReceiveAsync(grease.Id, "AA01", i + 1)).MovementId);
        }

        var at = $"?branchId={world.Branch.Id}&productId={grease.Id}";
        var whole = (await world.Admin.MovementsAsync(at)).Items.Select(r => r.Id).ToList();
        var paged = new List<Guid>();
        for (var skip = 0; skip < 9; skip += 3)
        {
            paged.AddRange((await world.Admin.MovementsAsync($"{at}&skip={skip}&take=3")).Items.Select(r => r.Id));
        }

        Assert.Equal(Enumerable.Reverse(posted), whole);
        Assert.Equal(whole, paged);
        Assert.Equal(whole, (await world.Admin.MovementsAsync(at)).Items.Select(r => r.Id));
        Assert.Equal(7, (await world.Admin.MovementsAsync($"{at}&take=2")).Total);
    }

    [Fact]
    public async Task Past_ten_thousand_movements_the_total_is_capped()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var writer = Guid.NewGuid();
        await using (var connection = new SqlConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT INTO [inventory].[StockMovements] ([Id], [CompanyId], [Kind], [DocumentKind], [DocumentId], [CreatedAt], [CreatedBy]) " +
                "SELECT TOP (10001) NEWID(), NEWID(), 1, 0, '00000000-0000-0000-0000-000000000000', SYSDATETIMEOFFSET(), @writer " +
                "FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b";
            command.Parameters.AddWithValue("@writer", writer);
            await command.ExecuteNonQueryAsync(Ct);
        }

        var capped = await admin.MovementsAsync($"?userId={writer}&take=5");
        var deep = await admin.MovementsAsync($"?userId={writer}&skip=10000&take=5");

        Assert.Equal((10_000, true, 5), (capped.Total, capped.TotalIsCapped, capped.Items.Count));
        Assert.Single(deep.Items);
    }

    [Fact]
    public async Task A_user_sees_only_the_locations_it_may_and_is_refused_another()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var grease = await world.GreaseAsync();
        var mine = await world.ReceiveAsync(grease.Id, "AA01", 2);
        await other.ReceiveAsync(grease.Id, "BB01", 3);
        var reader = await world.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);
        var (_, stranger) = await InventoryTestData.UserAsync(
            factory, world.Admin, "hicbir." + Guid.NewGuid().ToString("N")[..8], [InventoryPermissions.MovementsView]);

        var seen = await reader.MovementsAsync($"?productId={grease.Id}");
        var refused = await reader.RefusedAsync($"/reports/movements?branchId={other.Branch.Id}");
        var nothing = await stranger.MovementsAsync($"?productId={grease.Id}");

        Assert.Equal([mine.MovementId], seen.Items.Select(r => r.Id));
        Assert.Equal((HttpStatusCode.Forbidden, "Bu lokasyonun stoğuna erişiminiz yok."), (refused.Status, refused.Message));
        Assert.Empty(nothing.Items);
        Assert.Equal(2, (await world.Admin.MovementsAsync($"?productId={grease.Id}")).Total);
    }

    [Fact]
    public async Task The_list_needs_its_permission_on_the_requests_channel()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var nobody = await world.OperatorAsync([InventoryPermissions.StockView], BranchAccessLevel.View);
        var phone = await world.PhoneOnlyAsync(InventoryPermissions.MovementsView);

        Assert.Equal(HttpStatusCode.Forbidden, (await nobody.RefusedAsync("/reports/movements")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.RefusedAsync("/reports/movements")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.RefusedAsync("/reports/movements/users")).Status);
        foreach (var url in new[] { "/reports/movement-lines", $"/reports/movements/{Guid.NewGuid()}" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await nobody.RefusedAsync(url)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await phone.RefusedAsync(url)).Status);
        }

        using var fromPhone = new HttpRequestMessage(HttpMethod.Get, "/api/reports/movements");
        fromPhone.Headers.Add(HeaderRequestChannel.Header, nameof(Channels.Phone));
        using var answer = await phone.SendAsync(fromPhone, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
    }

    [Fact]
    public async Task An_opening_part_is_one_row_of_five_hundred_lines_named_by_its_import()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var importId = Guid.NewGuid();
        var opening = await world.OpeningAsync(grease.Id, "AA01", 500, importId);

        var row = (await world.Admin.MovementsAsync($"?branchId={world.Branch.Id}")).Items.Single();

        Assert.Equal((opening.MovementId, "Açılış stoğu", 500), (row.Id, row.KindName, row.LineCount));
        Assert.Equal($"Açılış aktarımı · {importId.ToString("N")[..8].ToUpperInvariant()}", row.Document);
        Assert.Null(row.DocumentLink);
        Assert.EndsWith("+497 kalem", row.Products, StringComparison.Ordinal);
        Assert.Equal([opening.MovementId], (await world.Admin.MovementsAsync($"?documentKind=OpeningImport&documentId={importId}")).Items.Select(r => r.Id));
    }

    [Fact]
    public async Task A_reversed_movement_and_its_reversal_point_at_each_other()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.ReceiveAsync(grease.Id, "AA01", 2);
        var reversal = (await world.ReverseAsync(receipt.MovementId, "Yanlış girildi")).Posted!;

        var list = await world.Admin.MovementsAsync($"?branchId={world.Branch.Id}");
        var reversals = await world.Admin.MovementsAsync($"?branchId={world.Branch.Id}&kind=Reversal");

        Assert.Equal([reversal.MovementId, receipt.MovementId], list.Items.Select(r => r.Id));
        Assert.Equal((receipt.MovementId, "Ters hareket", "Yanlış girildi"), (list.Items[0].ReversesMovementId, list.Items[0].KindName, list.Items[0].Reason));
        Assert.Equal(reversal.MovementId, list.Items[1].ReversedByMovementId);
        Assert.Equal([reversal.MovementId], reversals.Items.Select(r => r.Id));
    }

    [Fact]
    public async Task The_user_filter_offers_the_users_who_wrote_movements()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 2);

        var users = await world.Admin.ReportAsync<List<MovementUserInfo>>("/reports/movements/users");

        Assert.Contains(users, u => u.Id == world.AdminId && u.UserName == OtomasyonApiFactory.AdminUserName && u.FullName == "Test Yönetici");
    }

    [Fact]
    public async Task The_user_filter_offers_only_writers_at_the_readers_locations_and_their_sign_in_names_only_to_user_viewers()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var grease = await world.GreaseAsync();
        var (writer, _) = await InventoryTestData.UserAsync(
            factory, world.Admin, "yazan." + Guid.NewGuid().ToString("N")[..8], [], new UserBranchAccessEntry(other.Branch.Id, BranchAccessLevel.Operate));
        await other.PostedAsync(
            new PostingRequest(MovementKind.Receipt, [new PostingLine(grease.Id, 1, To: new StockTarget(other.Bin("BB01").Id), Batch: other.Bought())]),
            new PostingActor(writer.Id));
        await world.ReceiveAsync(grease.Id, "AA01", 2);
        var reader = await world.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);

        var seen = await reader.ReportAsync<List<MovementUserInfo>>("/reports/movements/users");
        var all = await world.Admin.ReportAsync<List<MovementUserInfo>>("/reports/movements/users");

        Assert.DoesNotContain(seen, u => u.Id == writer.Id);
        Assert.Contains(seen, u => u.Id == world.AdminId && u.UserName == null && u.FullName == "Test Yönetici");
        Assert.Contains(all, u => u.Id == writer.Id && u.UserName == writer.UserName);
    }

    [Fact]
    public async Task The_location_box_offers_the_users_locations_and_says_where_it_may_post()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var reader = await world.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);
        var worker = await world.OperatorAsync([InventoryPermissions.MovementsView]);

        var read = await reader.ReportAsync<List<ReportBranchInfo>>("/reports/branches");
        var work = await worker.ReportAsync<List<ReportBranchInfo>>("/reports/branches");
        var all = await world.Admin.ReportAsync<List<ReportBranchInfo>>("/reports/branches");

        Assert.Equal([(world.Branch.Id, world.Branch.Code, false)], read.Select(b => (b.Id, b.Code, b.CanOperate)));
        Assert.Equal([(world.Branch.Id, true)], work.Select(b => (b.Id, b.CanOperate)));
        Assert.Contains(all, b => b.Id == world.Branch.Id && b.CanOperate);
        Assert.Equal(all.Select(b => b.Code).Order(StringComparer.Ordinal), all.Select(b => b.Code));
    }
}
