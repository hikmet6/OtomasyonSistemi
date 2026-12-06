using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The content of bin labels: the QR text and its SVG, in the order asked for.</summary>
public sealed class BinLabelEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_bin_gets_its_label_text_and_qr_code_in_the_order_asked_for()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "ETIKET-1", name: "Etiket Mağaza");
        var second = await CreateBinAsync(admin, branch.Id, "AB02");
        var first = await CreateBinAsync(admin, branch.Id, "AB01");
        var incoming = (await ListAsync(admin, branch.Id)).Single(b => b.Kind == BinKind.Incoming);

        var labels = await LabelsAsync(admin, second.Id, first.Id, incoming.Id, second.Id);

        Assert.Equal(["B:ETIKET-1:AB02", "B:ETIKET-1:AB01", "B:ETIKET-1:GELENLER"], labels.Select(l => l.Payload));
        Assert.Equal([second.Id, first.Id, incoming.Id], labels.Select(l => l.BinId));
        Assert.All(labels, l => Assert.StartsWith("<svg", l.Svg, StringComparison.Ordinal));
        Assert.Equal(("ETIKET-1", "Etiket Mağaza", "AB02"), (labels[0].BranchCode, labels[0].BranchName, labels[0].Code));
        Assert.Equal(BinKind.Incoming, labels[2].Kind);
    }

    [Fact]
    public async Task The_in_transit_area_and_a_closed_reserved_area_get_no_label()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "ETIKET-2", hasReservedArea: false);
        var open = await CreateBranchAsync(admin, "ETIKET-3", hasReservedArea: true);
        var areas = await ListAsync(admin, branch.Id);
        var openReserved = (await ListAsync(admin, open.Id)).Single(b => b.Kind == BinKind.Reserved);

        using var inTransit = await PostLabelsAsync(admin, areas.Single(b => b.Kind == BinKind.InTransit).Id);
        using var closed = await PostLabelsAsync(admin, areas.Single(b => b.Kind == BinKind.Reserved).Id);
        var reserved = await LabelsAsync(admin, openReserved.Id);

        await BranchTests.AssertValidationAsync(inTransit, "binIds");
        await BranchTests.AssertValidationAsync(closed, "binIds");
        Assert.Equal("B:ETIKET-3:AYRILANLAR", Assert.Single(reserved).Payload);
    }

    [Fact]
    public async Task At_most_five_hundred_bins_and_at_least_one_known_bin()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var tooMany = await PostLabelsAsync(admin, [.. Enumerable.Range(0, 501).Select(_ => Guid.NewGuid())]);
        using var none = await PostLabelsAsync(admin);
        using var unknown = await PostLabelsAsync(admin, Guid.NewGuid());

        await BranchTests.AssertValidationAsync(tooMany, "binIds");
        await BranchTests.AssertValidationAsync(none, "binIds");
        await BranchTests.AssertValidationAsync(unknown, "binIds");
    }

    [Fact]
    public async Task Printing_needs_the_print_permission_and_view_access_to_every_bins_location()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var seen = await CreateBranchAsync(admin, "ETIKET-G");
        var hidden = await CreateBranchAsync(admin, "ETIKET-H");
        var seenBin = await CreateBinAsync(admin, seen.Id, "G1");
        var hiddenBin = await CreateBinAsync(admin, hidden.Id, "H1");
        var (_, printer) = await UserAsync(factory, admin, "etiket.basar", [InventoryPermissions.BinsView, InventoryPermissions.BinsPrintLabels],
            new UserBranchAccessEntry(seen.Id, BranchAccessLevel.View));
        var (_, viewer) = await UserAsync(factory, admin, "etiket.gorur", [InventoryPermissions.BinsView],
            new UserBranchAccessEntry(seen.Id, BranchAccessLevel.Operate));
        using var printerClient = printer;
        using var viewerClient = viewer;

        using var allowed = await PostLabelsAsync(printer, seenBin.Id);
        using var mixed = await PostLabelsAsync(printer, seenBin.Id, hiddenBin.Id);
        using var unknown = await PostLabelsAsync(printer, seenBin.Id, Guid.NewGuid());
        using var withoutPermission = await PostLabelsAsync(viewer, seenBin.Id);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        // A bin at a closed location answers like a bin that does not exist, so ids reveal nothing.
        await BranchTests.AssertValidationAsync(mixed, "binIds");
        await BranchTests.AssertValidationAsync(unknown, "binIds");
        Assert.Equal(await ErrorsAsync(unknown), await ErrorsAsync(mixed));
        Assert.Equal(HttpStatusCode.Forbidden, withoutPermission.StatusCode);
    }

    private static async Task<string> ErrorsAsync(HttpResponseMessage response)
    {
        using var problem = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return problem.RootElement.GetProperty("errors").GetRawText();
    }

    private static Task<HttpResponseMessage> PostLabelsAsync(HttpClient client, params Guid[] binIds) =>
        client.PostAsJsonAsync("/api/bins/labels", new BinLabelRequest(binIds), Ct);

    private static async Task<List<BinLabelInfo>> LabelsAsync(HttpClient client, params Guid[] binIds)
    {
        using var response = await PostLabelsAsync(client, binIds);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<BinLabelInfo>>(Ct))!;
    }
}
