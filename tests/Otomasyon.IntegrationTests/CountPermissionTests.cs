using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Every count endpoint (issue 12, acceptance 8) is closed without its permission, at a location the user may only look
/// at (the writes), and on a channel the permission was not given for; nothing a refused call touches changes.
/// </summary>
public sealed class CountPermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] All =
        [InventoryPermissions.CountsView, InventoryPermissions.CountsPerform, InventoryPermissions.CountsApprove, InventoryPermissions.CountsDifferences];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A counting count on AA01 with a line, a count waiting for approval on AA02, AA03 free: every call below is valid there.</summary>
    private sealed record Setup(StockWorld World, Guid Counting, Guid Pending, IReadOnlyList<(HttpMethod Method, string Url, Func<object?> Body)> Writes, IReadOnlyList<string> Reads);

    private async Task<Setup> SetupAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03");
        var product = await world.GreaseAsync();
        await world.ReceiveAsync(product.Id, "AA02", 3);
        var counting = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        var line = CountTestData.Pile(product.Id, 1);
        await world.Admin.CountedAsync(counting.Header.Id, line);
        var pending = await world.Admin.StartedAsync(world.Bin("AA02").Id);
        await world.Admin.CountedAsync(pending.Header.Id, CountTestData.Pile(product.Id, 2));
        await world.Admin.SubmittedAsync(pending.Header.Id);
        var stamp = (await world.Admin.ReviewAsync(pending.Header.Id)).Stamp;
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        var (c, p) = (counting.Header.Id, pending.Header.Id);

        (HttpMethod, string, Func<object?>)[] writes =
        [
            (HttpMethod.Post, "/api/counts", () => new StartCountRequest(StockOperationTestData.NewKey(), world.Bin("AA03").Id)),
            (HttpMethod.Post, $"/api/counts/{c}/lines", () => new AddCountLinesRequest([CountTestData.Pile(product.Id, 1)])),
            (HttpMethod.Put, $"/api/counts/{c}/lines/{line.LineId}", () => new ChangeCountLineRequest(2)),
            (HttpMethod.Delete, $"/api/counts/{c}/lines/{line.LineId}", () => null),
            (HttpMethod.Post, $"/api/counts/{c}/submit", () => new SubmitCountRequest()),
            (HttpMethod.Post, $"/api/counts/{p}/approve", () => new ApproveCountRequest(StockOperationTestData.NewKey(), stamp, reason.Id)),
            (HttpMethod.Post, $"/api/counts/{p}/return", () => new ReturnCountRequest("tekrar")),
            (HttpMethod.Post, $"/api/counts/{c}/cancel", () => new CancelCountRequest()),
        ];
        string[] reads =
        [
            $"/api/counts?branchId={world.Branch.Id}",
            "/api/counts/summary",
            $"/api/counts/uncounted?branchId={world.Branch.Id}",
            $"/api/counts/{c}",
            $"/api/counts/{p}/review",
            "/api/counts/differences",
        ];
        return new Setup(world, c, p, writes, reads);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, (HttpMethod Method, string Url, Func<object?> Body) call, Channels? channel = null)
    {
        var request = new HttpRequestMessage(call.Method, call.Url);
        if (call.Body() is { } body)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        if (channel is { } named)
        {
            request.Headers.Add(HeaderRequestChannel.Header, named.ToString());
        }

        return client.SendAsync(request, Ct);
    }

    /// <summary>What the calls could have changed: the counts' states and lines, the locks, the movements.</summary>
    private async Task<string> SnapshotAsync(Setup setup)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var counts = await db.CountSessions.AsNoTracking().Where(s => s.BranchId == setup.World.Branch.Id)
            .OrderBy(s => s.Code).Select(s => s.Code + ":" + (byte)s.Status + ":" + s.ReturnNote).ToListAsync(Ct);
        var lines = await db.CountLines.AsNoTracking().Where(l => l.SessionId == setup.Counting || l.SessionId == setup.Pending)
            .OrderBy(l => l.Id).Select(l => l.Id + ":" + l.Quantity).ToListAsync(Ct);
        var locks = await db.Bins.AsNoTracking().Where(b => b.BranchId == setup.World.Branch.Id).OrderBy(b => b.Code)
            .Select(b => b.Code + ":" + b.CountLockId).ToListAsync(Ct);
        return string.Join("|", counts.Concat(lines).Concat(locks)) + "|" + await setup.World.MovementCountAsync();
    }

    [Fact]
    public async Task Every_write_is_403_without_its_permission_and_changes_nothing()
    {
        var setup = await SetupAsync();
        using var viewer = await setup.World.OperatorAsync([InventoryPermissions.CountsView]);
        var before = await SnapshotAsync(setup);

        foreach (var call in setup.Writes)
        {
            using var response = await SendAsync(viewer, call);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{call.Method} {call.Url}: {(int)response.StatusCode}");
        }

        Assert.Equal(before, await SnapshotAsync(setup));
    }

    [Fact]
    public async Task Every_write_is_403_at_a_location_the_user_may_only_look_at()
    {
        var setup = await SetupAsync();
        using var looker = await setup.World.OperatorAsync(All, BranchAccessLevel.View);
        var before = await SnapshotAsync(setup);

        foreach (var call in setup.Writes)
        {
            using var response = await SendAsync(looker, call);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{call.Method} {call.Url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        }

        Assert.Equal(before, await SnapshotAsync(setup));
        foreach (var url in setup.Reads)
        {
            using var response = await looker.GetAsync(url, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task A_permission_given_only_on_the_phone_does_not_work_from_a_computer()
    {
        var setup = await SetupAsync();
        var name = "sayim.telefon." + Guid.NewGuid().ToString("N")[..6];
        var (user, client) = await InventoryTestData.UserAsync(factory, setup.World.Admin, name, [], new UserBranchAccessEntry(setup.World.Branch.Id, BranchAccessLevel.Operate));
        using var phoneUser = client;
        using var grant = await setup.World.Admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
             .. All.Select(key => new UserPermissionGrant(key, Channels.Phone, UserPermissionEffect.Grant))]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        var before = await SnapshotAsync(setup);

        foreach (var call in setup.Writes)
        {
            using var response = await SendAsync(phoneUser, call);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{call.Method} {call.Url}: {(int)response.StatusCode}");
        }

        foreach (var url in setup.Reads)
        {
            using var response = await phoneUser.GetAsync(url, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {(int)response.StatusCode}");
        }

        Assert.Equal(before, await SnapshotAsync(setup));
        using var fromPhone = await SendAsync(phoneUser, setup.Writes[0], Channels.Phone);
        Assert.Equal(HttpStatusCode.Created, fromPhone.StatusCode);
    }

    [Fact]
    public async Task The_reads_need_their_permissions()
    {
        var setup = await SetupAsync();
        using var counterOnly = await setup.World.OperatorAsync([InventoryPermissions.CountsPerform]);
        using var counter = await setup.World.OperatorAsync(CountTestData.Counter);

        foreach (var url in setup.Reads)
        {
            using var response = await counterOnly.GetAsync(url, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {(int)response.StatusCode}");
        }

        using var review = await counter.GetAsync(setup.Reads[4], Ct);
        using var report = await counter.GetAsync(setup.Reads[5], Ct);
        using var list = await counter.GetAsync(setup.Reads[0], Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.OK), (review.StatusCode, report.StatusCode, list.StatusCode));
    }
}
