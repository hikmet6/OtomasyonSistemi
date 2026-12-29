using System.Reflection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using static Otomasyon.IntegrationTests.CountTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The web client's full count calls against the real API (T2-10), made by reflection as in <see cref="TransferClientTests"/>, and its Excel file.</summary>
public sealed class CountRoundClientTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_call_reaches_its_endpoint()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.HttpCountRoundsClient", throwOnError: true)!;
        var client = (ICountRoundsClient)Activator.CreateInstance(type, world.Admin)!;

        var first = (await client.StartAsync(new(StockOperationTestData.NewKey(), world.Branch.Id, "yıl sonu"))).Value!;
        Assert.Equal(("yıl sonu", 3), (first.Header.Note, first.Places.Count));
        Assert.Equal(CountRoundTexts.Uncounted(3), (await client.CloseAsync(first.Header.Id, new())).ErrorText);
        Assert.False((await client.CloseAsync(first.Header.Id, new(ConfirmUncounted: true))).Value!.Header.IsOpen);
        var second = (await client.StartAsync(new(StockOperationTestData.NewKey(), world.Branch.Id))).Value!;

        Assert.Equal(second.Header.Code, (await client.GetAsync(second.Header.Id)).Value!.Header.Code);
        Assert.Equal("Tam sayım bulunamadı.", (await client.GetAsync(Guid.NewGuid())).ErrorText);
        Assert.Equal([second.Header.Id, first.Header.Id], await IdsAsync(new(world.Branch.Id)));
        Assert.Equal([first.Header.Id], await IdsAsync(new(world.Branch.Id, Skip: 1, Take: 1)));

        async Task<IEnumerable<Guid>> IdsAsync(CountRoundQuery query) => (await client.ListAsync(query)).Value!.Items.Select(r => r.Id);
    }

    [Fact]
    public async Task Its_Excel_file_has_a_row_for_each_place_as_the_screen_shows_them()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = (await world.BearingAsync()).Id;
        var round = await world.RoundStartedAsync();
        var count = await world.Admin.FinishedAsync(world.Bin("A-02").Id, Pile(product, 1, world.Unspecified));

        using var file = await world.Admin.GetAsync($"/api/excel/exports/tam-sayim?roundId={round.Header.Id}", Ct);
        var rows = ExcelTestData.ReadSheet(await file.Content.ReadAsByteArrayAsync(Ct));

        var shown = (await world.Admin.RoundAsync(round.Header.Id)).Place("A-02");
        Assert.Equal(["Tam sayım no", "Lokasyon kodu", "Yer", "Tür", "Durum", "Sayan", "Sayım no"], rows[0]);
        string[] Row(string bin, string kind, string state, string? counter = null, string? code = null) => [round.Header.Code, world.Branch.Code, bin, kind, state, counter ?? string.Empty, code ?? string.Empty];
        Assert.Equal(
            [
                Row("A-01", "Raf", "Sayılmadı"), Row("A-02", "Raf", "Onay bekliyor", shown.CounterName, count.Header.Code),
                Row(BinAreas.IncomingCode, "Gelenler", "Sayılmadı"), Row(BinAreas.DamagedCode, "Hasarlı", "Sayılmadı"),
            ],
            rows.Skip(1));

        using var none = await world.Admin.GetAsync($"/api/excel/exports/tam-sayim?roundId={Guid.NewGuid()}", Ct);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, none.StatusCode);
    }
}
