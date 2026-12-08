using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Every write endpoint of issue 11 is closed without its permission, at a location the user may only look at, and on
/// a channel the permission was not given for; the reads need theirs (issue 11, acceptance 6).
/// </summary>
public sealed class StockOperationPermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] OperationPermissions =
    [
        InventoryPermissions.StockEntryCreate, InventoryPermissions.StockEntryAdjust, InventoryPermissions.StockExitSell,
        InventoryPermissions.StockExitWaste, InventoryPermissions.StockExitInternalUse, InventoryPermissions.StockMoveMove,
        InventoryPermissions.StockMoveCorrect, InventoryPermissions.StockConditionChange, InventoryPermissions.DamagedMark,
        InventoryPermissions.DamagedRestore, InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate,
        InventoryPermissions.ReservationsDeliver, InventoryPermissions.ReservationsCancel, InventoryPermissions.ReservationsExtend,
        InventoryPermissions.ReasonsManage,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A location with stock on a shelf and in Hasarlı, a customer, and one open reservation: every form below is valid there.</summary>
    private sealed record Setup(StockWorld World, Guid ProductId, Guid CustomerId, Guid ReservationId, IReadOnlyList<(string Url, Func<object> Body)> Writes);

    private async Task<Setup> SetupAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 50, condition: world.Boxed);
        await world.PostedAsync(new PostingRequest(MovementKind.MarkDamaged,
            [new PostingLine(product.Id, 5, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 5)))).Reservation.Header.Id;
        var waste = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kayıp");
        var correction = await world.Admin.ReasonAsync(StockReasonScope.Correction, "Yanlış rafa konmuş");
        var adjustment = await world.Admin.ReasonAsync(StockReasonScope.Adjustment, "Rafta bulundu, sistemde yoktu");
        var aa01 = world.Bin("AA01").Id;
        var aa02 = world.Bin("AA02").Id;
        var branch = world.Branch.Id;
        StockOperationRequest Form(OperationLine line, Guid? branchId = null, Guid? party = null, Guid? supplier = null, Guid? reason = null) =>
            new(StockOperationTestData.NewKey(), [line], branchId, party, supplier, reason);

        (string, Func<object>)[] writes =
        [
            ("/api/stock/entries", () => Form(new OperationLine(product.Id, 1, ToBinId: aa01), supplier: world.Supplier.Id)),
            ("/api/stock/entries/adjustments", () => Form(new OperationLine(product.Id, 1, ToBinId: aa01), reason: adjustment.Id)),
            ("/api/stock/sales", () => Form(new OperationLine(product.Id, 1), branch, customer.Id)),
            ("/api/stock/waste", () => Form(new OperationLine(product.Id, 1), branch, reason: waste.Id)),
            ("/api/stock/internal-use", () => Form(new OperationLine(product.Id, 1), branch)),
            ("/api/stock/moves", () => Form(new OperationLine(product.Id, 1, FromBinId: aa01, ToBinId: aa02))),
            ("/api/stock/corrections", () => Form(new OperationLine(product.Id, 1, FromBinId: aa01, ToBinId: aa02), reason: correction.Id)),
            ("/api/stock/condition-changes", () => Form(new OperationLine(product.Id, 1, FromBinId: aa01, FromConditionId: world.Boxed, ToConditionId: world.Open))),
            ("/api/stock/damaged", () => Form(new OperationLine(product.Id, 1), branch)),
            ("/api/stock/damaged/restore", () => Form(new OperationLine(product.Id, 1, ToBinId: aa01), branch)),
            ("/api/reservations", () => new CreateReservationRequest(StockOperationTestData.NewKey(), branch, customer.Id, null, null, [new OperationLine(product.Id, 1)])),
            ($"/api/reservations/{reservation}/lines", () => new AddReservationLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)])),
            ($"/api/reservations/{reservation}/deliver", () => new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 1)])),
            ($"/api/reservations/{reservation}/cancel", () => new CancelReservationRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 1)])),
            ($"/api/reservations/{reservation}/extend", () => new ExtendReservationRequest(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30))),
        ];
        return new Setup(world, product.Id, customer.Id, reservation, writes);
    }

    [Fact]
    public async Task Every_write_goes_through_for_the_administrator()
    {
        var setup = await SetupAsync();

        foreach (var (url, body) in setup.Writes)
        {
            using var response = await setup.World.Admin.PostAsJsonAsync(url, body(), Ct);
            Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        }

        await setup.World.AssertLedgerMatchesBalancesAsync(setup.ProductId);
    }

    [Fact]
    public async Task Every_write_is_403_without_its_permission()
    {
        var setup = await SetupAsync();
        using var viewer = await setup.World.OperatorAsync([InventoryPermissions.StockView, InventoryPermissions.ReservationsView]);
        var before = await setup.World.MovementCountAsync();

        foreach (var (url, body) in setup.Writes)
        {
            using var response = await viewer.PostAsJsonAsync(url, body(), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {(int)response.StatusCode}");
        }

        Assert.Equal(before, await setup.World.MovementCountAsync());
    }

    [Fact]
    public async Task Every_write_is_403_at_a_location_the_user_may_only_look_at()
    {
        var setup = await SetupAsync();
        using var looker = await setup.World.OperatorAsync([.. OperationPermissions, InventoryPermissions.StockView], BranchAccessLevel.View);
        var before = await setup.World.MovementCountAsync();

        foreach (var (url, body) in setup.Writes)
        {
            using var response = await looker.PostAsJsonAsync(url, body(), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        }

        Assert.Equal(before, await setup.World.MovementCountAsync());
        var list = (await setup.World.Admin.GetFromJsonAsync<ReservationList>($"/api/reservations?branchId={setup.World.Branch.Id}&state=all", Ct))!;
        Assert.Equal(setup.ReservationId, Assert.Single(list.Items).Id);
    }

    [Fact]
    public async Task A_permission_given_only_on_the_phone_does_not_work_from_a_computer()
    {
        var setup = await SetupAsync();
        var name = "telefon." + Guid.NewGuid().ToString("N")[..6];
        var (user, client) = await InventoryTestData.UserAsync(factory, setup.World.Admin, name, [], new UserBranchAccessEntry(setup.World.Branch.Id, BranchAccessLevel.Operate));
        using var phoneUser = client;
        using var grant = await setup.World.Admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
             .. OperationPermissions.Select(key => new UserPermissionGrant(key, Channels.Phone, UserPermissionEffect.Grant))]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);

        foreach (var (url, body) in setup.Writes)
        {
            using var response = await phoneUser.PostAsJsonAsync(url, body(), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {(int)response.StatusCode}");
        }

        using var phone = new HttpRequestMessage(HttpMethod.Post, "/api/stock/sales") { Content = JsonContent.Create(setup.Writes[2].Body()) };
        phone.Headers.Add(HeaderRequestChannel.Header, nameof(Channels.Phone));
        using var fromPhone = await phoneUser.SendAsync(phone, Ct);
        Assert.Equal(HttpStatusCode.OK, fromPhone.StatusCode);
    }

    [Fact]
    public async Task The_reads_need_their_permissions()
    {
        var setup = await SetupAsync();
        using var stranger = await setup.World.OperatorAsync([InventoryPermissions.StockExitSell, InventoryPermissions.ReservationsCreate]);
        string[] reads =
        [
            $"/api/stock/suggest?productId={setup.ProductId}&quantity=1&branchId={setup.World.Branch.Id}",
            $"/api/stock/products/{setup.ProductId}/form",
            "/api/stock/reasons",
            $"/api/stock/last-sale-price?partyId={setup.CustomerId}&productId={setup.ProductId}",
            "/api/reservations",
            "/api/reservations/summary",
            $"/api/reservations/{setup.ReservationId}",
        ];

        foreach (var url in reads)
        {
            using var response = await stranger.GetAsync(url, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {(int)response.StatusCode}");
        }
    }
}
