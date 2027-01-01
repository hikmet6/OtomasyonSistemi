using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Pages;
using Otomasyon.IntegrationTests;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pending;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>Bekleyen İşler on the home view of the desktop app. What is counted is the web's service and has its tests there; here is what a row says.</summary>
public sealed class PendingPanelTests
{
    private static readonly string[] Counting = [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsApprove];

    [Fact]
    public async Task A_row_says_what_waits_how_much_and_where_it_leads()
    {
        await using var screen = Stage(new CountSummary(Open: 4, PendingApproval: 1, Stale: 1));

        var html = await screen.HtmlAsync(await ShowAsync(screen, Counting));

        Assert.Equal(["Onay bekleyen sayım rafı kilitli tutar 1", "Açık sayım 3", "24 saati geçen açık sayım açık sayımların içinde 1"], Rows(html));
        // What locks shelves is red; the icon is the one of the screen.
        Assert.Matches("""<li data-group="Stok" class="desk-red">\s*<a class="desk-row" href="/sayim\?sekme=onay">""", html);
        Assert.Matches("""<li data-group="Stok">\s*<a class="desk-row" href="/sayim">""", html);
        Assert.Contains($"<span class=\"desk-count\">{screen.Service<PendingWork>().Total}</span>", html, StringComparison.Ordinal);
        Assert.Contains(ShellLocation.AllLocations, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sum_is_written_as_the_counts_below_it()
    {
        await using var screen = Stage(new CountSummary(Open: 1234, PendingApproval: 0, Stale: 0));

        var html = await screen.HtmlAsync(await ShowAsync(screen, Counting));

        Assert.Equal(["1.234", "1.234"], Regex.Matches(html, "<span class=\"desk-count\">([^<]*)</span>").Select(count => count.Groups[1].Value));
    }

    [Fact]
    public async Task Work_of_every_location_says_so()
    {
        await using var screen = Stage(affixes: 2);

        Assert.Equal(["Tanımsız ek tüm lokasyonlar 2"], Rows(await screen.HtmlAsync(await ShowAsync(screen, [CatalogPermissions.EquivalenceView]))));
    }

    [Fact]
    public async Task When_nothing_can_be_read_the_reason_stands_there_once()
    {
        var answers = new Queue<ApiResult<CountSummary>>([ApiResult<CountSummary>.Failed(["Sunucuya ulaşılamadı."]), ApiResult<CountSummary>.Success(new(Open: 2, PendingApproval: 0, Stale: 0))]);
        await using var screen = PageStage.At("/", add: services => services.AddSingleton(Fake.Of<ICountsClient>((_, _) => Task.FromResult<object>(answers.Dequeue()))));

        var panel = await ShowAsync(screen, [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView]);
        var html = await screen.HtmlAsync(panel);

        Assert.Equal($"Sunucuya ulaşılamadı. {PageTexts.TryAgain}", Body(html));

        await screen.PressAsync(PageTexts.TryAgain);
        Assert.Equal(["Açık sayım 2"], Rows(await screen.HtmlAsync(panel)));
    }

    [Fact]
    public async Task What_could_not_be_read_among_the_rest_says_why_leads_nowhere_and_can_be_asked_for_again()
    {
        var counts = new Queue<ApiResult<CountSummary>>([ApiResult<CountSummary>.Failed(["Sunucuya ulaşılamadı."]), ApiResult<CountSummary>.Success(new(Open: 2, PendingApproval: 0, Stale: 0))]);
        await using var screen = PageStage.At("/", add: services => services
            .AddSingleton(Fake.Of<ICountsClient>((_, _) => Task.FromResult<object>(counts.Dequeue())))
            .AddSingleton(Fake.Of<IEquivalenceClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<UndefinedAffix>>.Success([null!])))));

        var panel = await ShowAsync(screen, [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, CatalogPermissions.EquivalenceView]);
        var html = await screen.HtmlAsync(panel);

        var failed = Rows(html).Where(row => row.Contains("ulaşılamadı", StringComparison.Ordinal));
        Assert.Equal([$"Açık sayım Sunucuya ulaşılamadı. {PageTexts.TryAgain}", $"24 saati geçen açık sayım Sunucuya ulaşılamadı. {PageTexts.TryAgain}"], failed);
        Assert.Single(Regex.Matches(html, "<a "));

        await screen.PressAsync(PageTexts.TryAgain, nth: 1);
        Assert.Contains("Açık sayım 2", Rows(await screen.HtmlAsync(panel)));
    }

    [Fact]
    public async Task Work_the_chosen_location_refuses_leaves_a_note()
    {
        await using var screen = PageStage.At("/", add: services =>
            services.AddSingleton(Fake.Of<ICountsClient>((_, _) => Task.FromResult<object>(new ApiResult<CountSummary> { Errors = ["Yetkiniz yok."], Forbidden = true }))));

        Assert.Equal($"{PendingTexts.Nothing} {PendingTexts.Refused}", Body(await screen.HtmlAsync(await ShowAsync(screen, Counting))));
    }

    [Fact]
    public async Task Nothing_waiting_is_said()
    {
        await using var screen = Stage(new CountSummary(Open: 0, PendingApproval: 0, Stale: 0));

        var html = await screen.HtmlAsync(await ShowAsync(screen, Counting));

        Assert.Equal(PendingTexts.Nothing, Body(html));
        Assert.DoesNotContain("desk-count", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Until_the_first_counts_it_shows_that_they_are_on_their_way()
    {
        await using var screen = Stage();

        var html = await screen.HtmlAsync(await screen.ShowAsync<PendingPanel>([]));

        Assert.Contains("mud-progress-linear", html, StringComparison.Ordinal);
        Assert.Equal(string.Empty, Body(html));
    }

    private static ComponentRenderer Stage(CountSummary? counts = null, int affixes = 0) => PageStage.At("/", add: services =>
    {
        services.AddSingleton(Fake.Of<ICountsClient>((_, _) => Task.FromResult<object>(ApiResult<CountSummary>.Success(counts!))));
        services.AddSingleton(Fake.Of<IEquivalenceClient>((_, _) => Task.FromResult<object>(
            ApiResult<IReadOnlyList<UndefinedAffix>>.Success([.. Enumerable.Repeat<UndefinedAffix>(null!, affixes)]))));
    });

    private static async Task<HtmlRootComponent> ShowAsync(ComponentRenderer screen, string[] permissions)
    {
        await screen.Service<PendingWork>().UseAsync(permissions.Contains, null);
        return await screen.ShowAsync<PendingPanel>([]);
    }

    private static IEnumerable<string> Rows(string html) => Regex.Matches(html, "(?s)<li [^>]*>(.*?)</li>").Select(row => PageStage.Words(row.Groups[1].Value));

    private static string Body(string html) => PageStage.Words(html.Split("""<div class="desk-panel-rows">""")[1]);
}
