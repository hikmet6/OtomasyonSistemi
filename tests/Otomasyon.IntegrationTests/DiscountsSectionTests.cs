using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>"İskontolar" of the company card (CRM-11).</summary>
public sealed class DiscountsSectionTests
{
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly BrandSummary Skf = new(Guid.NewGuid(), "SKF", true);
    private static readonly BrandSummary Fag = new(Guid.NewGuid(), "FAG", true);
    private static readonly byte[] Opened = [1, 2, 3, 4, 5, 6, 7, 8];

    private static readonly CustomerDiscountsInfo Stored = new(
        10.00m, [new(Skf.Id, null, "SKF", 5.00m), new(null, Guid.NewGuid(), "Kayış", 0.00m)], new(2027, 1, 1, 11, 30, 0, TimeSpan.Zero), "Ayşe Kaya", Opened);

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, false, false)]
    public async Task The_section_is_for_customers_and_for_who_manages_discounts(bool customer, bool candidate, bool allowed, bool shown)
    {
        await using var desk = new Desk(customer, candidate, allowed);
        var html = await desk.OpenAsync();

        Assert.Equal(shown, html.Contains("İskontolar", StringComparison.Ordinal));
        Assert.Equal(shown, desk.Asked > 0);
        if (shown)
        {
            Assert.All(["Genel iskonto: ", "%10", "Marka: SKF", "%5", "Kategori: Kayış", "%0", "01.01.2027 14:30 · Ayşe Kaya"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task The_window_saves_the_whole_under_the_version_it_opened()
    {
        await using var desk = new Desk();
        await desk.OpenAsync();
        await desk.EditAsync();
        await desk.Screen.TypeAsync("Genel iskonto %", "12,5");
        await desk.Screen.TypeAsync("İsk. %", "7", nth: 0);
        await desk.Screen.ClickAsync("Marka istisnası");
        await desk.Screen.ClickAsync("Kaydet");
        Assert.Empty(desk.Sent);
        Assert.All(["Marka seçin.", "Oranı yazın; yoksa 0."], text => Assert.Contains(text, desk.Window(), StringComparison.Ordinal));

        var select = desk.Screen.Parts<MudSelect<Guid?>>().Single();
        await desk.Screen.RunAsync(() => select.ValueChanged.InvokeAsync(Fag.Id));
        await desk.Screen.TypeAsync("İsk. %", "3", nth: 2);
        await desk.Screen.ClickAsync("Kaydet");

        var sent = Assert.Single(desk.Sent);
        Assert.Equal((12.5m, Opened), (sent.GeneralPercent, sent.RowVersion));
        Assert.Equal([new(Skf.Id, null, 7), new(null, Stored.Exceptions[1].CategoryId, 0), new SaveCustomerDiscountException(Fag.Id, null, 3)], sent.Exceptions!);
        Assert.Empty(desk.Screen.Parts<DiscountsDialog>());
    }

    [Fact]
    public async Task A_number_nobody_can_read_is_not_saved_and_a_refusal_keeps_the_window()
    {
        await using var desk = new Desk();
        desk.Answers.Enqueue(ApiResult<CustomerDiscountsInfo>.Failed(new ApiResult
        {
            Errors = ["Marka bulunamadı."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["exceptions[0].brandId"] = ["Marka bulunamadı."] },
        }));
        desk.Answers.Enqueue(ApiResult<CustomerDiscountsInfo>.Failed(["Başka biri değiştirdi."]));
        await desk.OpenAsync();
        await desk.EditAsync();
        await desk.Screen.TypeAsync("Genel iskonto %", "1x");
        await desk.Screen.ClickAsync("Kaydet");
        Assert.Empty(desk.Sent);

        await desk.Screen.TypeAsync("Genel iskonto %", "1");
        await desk.Screen.ClickAsync("Kaydet");
        Assert.Contains("Marka bulunamadı.", desk.Window(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync("Kaydet");
        Assert.Contains("Başka biri değiştirdi.", desk.Window(), StringComparison.Ordinal);
        Assert.Equal([1m, 1m], desk.Sent.Select(s => s.GeneralPercent));
    }

    private sealed class Desk : IAsyncDisposable
    {
        private HtmlRootComponent page;
        private HtmlRootComponent windows;
        private Task editing = Task.CompletedTask;

        public Desk(bool customer = true, bool candidate = false, bool allowed = true) => Screen = ComponentRenderer.CreateFor(
            allowed ? [PartiesPermissions.PartiesView, CrmPermissions.DiscountsManage] : [PartiesPermissions.PartiesView], services =>
            {
                services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
                services.AddSingleton(Fake.Of<IPartiesClient>((_, _) => Task.FromResult<object>(ApiResult<PartySummary>.Success(
                    new(Party, "C-000007", "Çelik Rulman", PartyKind.Company, null, null, null, null, null, customer, !customer && !candidate, true, DateTimeOffset.UnixEpoch, null, Opened, IsCandidate: candidate)))));
                services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => Task.FromResult<object>(name == nameof(ICatalogClient.GetBrandsAsync)
                    ? ApiResult<IReadOnlyList<BrandSummary>>.Success([Skf, Fag]) : ApiResult<IReadOnlyList<CategorySummary>>.Success([]))));
                services.AddSingleton(Fake.Of<ICrmClient>((name, args) =>
                {
                    if (name == nameof(ICrmClient.GetCustomerDiscountsAsync))
                    {
                        Asked++;
                        return Task.FromResult<object>(ApiResult<CustomerDiscountsInfo>.Success(Stored));
                    }

                    Sent.Add((SaveCustomerDiscountsRequest)args[1]!);
                    return Task.FromResult<object>(Answers.TryDequeue(out var answer) ? answer : ApiResult<CustomerDiscountsInfo>.Success(Stored));
                }));
            });

        public ComponentRenderer Screen { get; }

        public int Asked { get; private set; }

        public List<SaveCustomerDiscountsRequest> Sent { get; } = [];

        public Queue<ApiResult<CustomerDiscountsInfo>> Answers { get; } = [];

        public async Task<string> OpenAsync()
        {
            await Screen.ShowAsync<MudPopoverProvider>([]);
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            page = await Screen.ShowAsync<PartyCardPage>(new() { [nameof(PartyCardPage.Id)] = Party });
            return await Screen.HtmlAsync(page);
        }

        public async Task EditAsync()
        {
            editing = Screen.ClickAsync("İskontoları düzenle");
            for (var i = 0; i < 200 && Screen.Parts<DiscountsDialog>().Count == 0; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.False(editing.IsFaulted);
        }

        public string Window() => Screen.HtmlAsync(windows).GetAwaiter().GetResult();

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
