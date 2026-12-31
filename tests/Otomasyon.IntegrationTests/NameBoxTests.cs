using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;
using CardBox = Otomasyon.Web.Ui.Pages.Equivalence.ProductPicker;
using StockCardBox = Otomasyon.Web.Ui.Operations.ProductPicker;

namespace Otomasyon.IntegrationTests;

/// <summary>The boxes that find a card or a party while its name is typed: they draw the first few, and say so when there are more.</summary>
public sealed class NameBoxTests
{
    private const string MoreParties = "İlk 10 cari gösteriliyor; aramayı daraltın.";
    private const string MoreCards = "İlk 50 kart gösteriliyor; aramayı daraltın.";
    private const string MoreStockCards = "İlk 8 kart gösteriliyor; aramayı daraltın.";

    [Theory]
    [InlineData(10, false)]
    [InlineData(11, true)]
    public async Task The_party_box_says_when_there_are_more(int found, bool cut)
    {
        List<object?[]> asked = [];
        await using var screen = Boxes(services => services.AddSingleton(Parties(found, asked)));
        var html = await OpenAsync<PartyPicker, PartyListItem>(screen, new() { ["Role"] = PartyRoles.Customer });

        Assert.Equal((10, cut), (Count(html, "Cari 0"), html.Contains(MoreParties, StringComparison.Ordinal)));
        Assert.Equal(["cari", PartyRoles.Customer, true], asked[^1]);
    }

    /// <summary>A report looks back at parties closed since: it asks for the passive ones too, and for no mere candidates.</summary>
    [Fact]
    public async Task The_party_box_of_a_report_asks_for_passive_parties_too()
    {
        List<object?[]> asked = [];
        await using var screen = Boxes(services => services.AddSingleton(Parties(1, asked)));
        await OpenAsync<PartyPicker, PartyListItem>(screen, new() { ["Role"] = null, ["IncludeInactive"] = true });

        Assert.Equal(["cari", PartyRoles.Recorded, false], asked[^1]);
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(51, true)]
    public async Task The_card_box_says_when_there_are_more(int found, bool cut)
    {
        await using var screen = Boxes(services => services.AddSingleton(Fake.Of<ICatalogClient>((_, _) => Of<IReadOnlyList<ProductSummary>>(
            [.. Enumerable.Range(1, found).Select(n => Card($"Kart {n:D3}"))]))));
        var html = await OpenAsync<CardBox, ProductChoice>(screen, []);

        Assert.Equal((50, cut), (Count(html, "Kart 0"), html.Contains(MoreCards, StringComparison.Ordinal)));
    }

    /// <summary>The product box of the stock forms asks for one card more than it draws: that one says that there are more.</summary>
    [Theory]
    [InlineData(8, false)]
    [InlineData(9, true)]
    public async Task The_card_box_of_the_stock_forms_says_when_there_are_more(int found, bool cut)
    {
        List<SearchCard> cards = [.. Enumerable.Range(1, found).Select(n => new SearchCard(
            Guid.NewGuid(), $"RLM-{n}", $"Kart {n:D3}", "Rulman", Guid.NewGuid(), "SKF", Guid.NewGuid(), "Rulman", null, "ad", true, ParseStatus.Parsed, [], null,
            default, false, false, null, null, null))];
        await using var screen = Boxes(services =>
        {
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((name, args) => name == nameof(ISearchClient.SearchAsync)
                ? Of(new SearchResponse("6205", default, null, [new SearchGroup(null, [new SearchLayerResult(default, found, false, [.. cards.Take(((SearchQuery)args[0]!).Take!.Value)], found)])], [], [], [], false, 1))
                : Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
        });
        var page = await screen.ShowAsync<StockCardBox>([]);
        await screen.RunAsync(() => screen.Parts<ProductSearchBox>().Single().OnSearch.InvokeAsync("6205"));

        var html = await screen.HtmlAsync(page);
        Assert.Equal((8, cut), (Count(html, "Kart 0"), html.Contains(MoreStockCards, StringComparison.Ordinal)));
    }

    private static ComponentRenderer Boxes(Action<IServiceCollection> clients) => ComponentRenderer.CreateFor([], clients);

    /// <summary>Draws the box, types "cari" into it and opens its list.</summary>
    private static async Task<string> OpenAsync<TBox, T>(ComponentRenderer screen, Dictionary<string, object?> parameters) where TBox : IComponent
    {
        var lists = await screen.ShowAsync<MudPopoverProvider>([]);
        await screen.ShowAsync<TBox>(parameters);
        return await OpenListAsync<T>(screen, lists, screen.Parts<MudAutocomplete<T>>().Single());
    }

    private static async Task<string> OpenListAsync<T>(ComponentRenderer screen, HtmlRootComponent lists, MudAutocomplete<T> box)
    {
        await screen.SendAsync("oninput", new ChangeEventArgs { Value = "cari" });
        await screen.RunAsync(box.OpenMenuAsync);
        return await screen.HtmlAsync(lists);
    }

    private static int Count(string html, string text) => html.Split(text).Length - 1;

    private static IPartiesClient Parties(int found, List<object?[]> asked) => Fake.Of<IPartiesClient>((_, args) =>
    {
        asked.Add(args);
        return Of<IReadOnlyList<PartyListItem>>([.. Enumerable.Range(1, found).Select(n =>
            new PartyListItem(Guid.NewGuid(), $"C-{n}", $"Cari {n:D3}", PartyKind.Company, true, true, true))]);
    });

    private static ProductSummary Card(string designation) => new(
        Guid.NewGuid(), "RLM-1", Guid.NewGuid(), null, Guid.NewGuid(), designation, designation, designation, Guid.NewGuid(), TrackingType.None,
        null, null, null, null, true, [], [], [], [], DateTimeOffset.UnixEpoch, null, [1]);

    private static Task<object> Of<T>(T value) => Task.FromResult<object>(ApiResult<T>.Success(value));
}
