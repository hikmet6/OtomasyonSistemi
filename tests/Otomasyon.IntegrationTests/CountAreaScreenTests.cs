using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The screen of one count, drawn whole, when an area is counted (T2-10, K1, K2, K5): it is named, it is not said to stay locked,
/// and only the approver learns what waits there for a decision.
/// </summary>
public sealed class CountAreaScreenTests
{
    private static readonly Guid Depo = Guid.NewGuid();

    [Theory]
    [InlineData(BinKind.Incoming, "Gelenler", "Gelenler'deki her ürünü sayıp ekleyin.")]
    [InlineData(BinKind.Damaged, "Hasarlı", "Hasarlı'daki her şeyi sayın.")]
    public async Task The_counter_is_told_what_to_count_and_that_the_area_opened(BinKind place, string name, string asked)
    {
        await using var office = new Office(place, CountStatus.Counting, InventoryPermissions.CountsPerform);
        var counting = await office.OpenAsync();
        Assert.Contains($"SAY-000013 · {name}", counting, StringComparison.Ordinal);
        Assert.Contains(asked, counting, StringComparison.Ordinal);
        Assert.DoesNotContain("Karar bekliyor", counting, StringComparison.Ordinal);

        await office.Screen.ClickAsync("Sayımı bitir (0)");

        Assert.Equal(place, Assert.Single(office.Finishing)["Place"]);
        var sent = await office.HtmlAsync();
        Assert.Contains($"Sayım gönderildi. {name} açıldı; fark onay bekliyor.", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("kilitli kalır", sent, StringComparison.Ordinal);
        Assert.Empty(office.Reviews); // the counter never asks for what was compared

        // The walk goes on at its first shelf: an area lies between none of them.
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.StartsWith("AA02 rafı sayıma açılacak.", Assert.Single(office.Questions), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_approver_sees_what_waits_for_a_decision_and_when_the_system_was_read()
    {
        await using var office = new Office(BinKind.Damaged, CountStatus.PendingApproval, InventoryPermissions.CountsApprove);
        var html = await office.OpenAsync();

        Assert.All(["Karar bekliyor: MK-000012, 6205 · RLM-1 · Kutulu · 5 Adet", "Eksik 2", "Sistem: sayım bittiği andaki miktar."], text => Assert.Contains(text, html, StringComparison.Ordinal));

        await office.Screen.ClickAsync("Onayla ve düzelt");
        Assert.Equal("1 ürün eksik olarak yazılacak. Fark bugünkü stoğa yazılır; sayımdan sonra girip çıkan mal değişmez.", Assert.Single(office.Questions));
        Assert.Contains("Sayım onaylandı: 1 ürün eksik yazıldı.", office.Said);
    }

    [Fact]
    public async Task Sent_back_the_area_is_said_to_be_locked_again()
    {
        await using var office = new Office(BinKind.Incoming, CountStatus.PendingApproval, InventoryPermissions.CountsApprove);
        await office.OpenAsync();

        await office.Screen.ClickAsync("Yeniden say");

        Assert.Contains("Sayım yeniden sayılmak üzere geri gönderildi; Gelenler yeniden kilitlendi.", office.Said);
    }

    [Fact]
    public async Task A_shelf_says_nothing_of_an_area()
    {
        await using var office = new Office(BinKind.Shelf, CountStatus.PendingApproval, InventoryPermissions.CountsApprove);
        var html = await office.OpenAsync();
        Assert.Contains("SAY-000013 · AA01", html, StringComparison.Ordinal);
        Assert.DoesNotContain("sayım bittiği andaki", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Karar bekliyor", html, StringComparison.Ordinal);

        await office.Screen.ClickAsync("Yeniden say");
        Assert.Contains("Sayım yeniden sayılmak üzere geri gönderildi; raf kilitli kalır.", office.Said);
    }

    private sealed class Office : IAsyncDisposable
    {
        private readonly BinKind place;
        private CountStatus status;
        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root;

        public Office(BinKind place, CountStatus status, string permission)
        {
            (this.place, this.status) = (place, status);
            Screen = ComponentRenderer.CreateFor([InventoryPermissions.CountsView, permission], services =>
            {
                services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
                services.AddSingleton(Fake.Of<ICountsClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(ICountsClient.GetAsync) => ApiResult<CountDetail>.Success(Detail),
                    nameof(ICountsClient.GetSummaryAsync) => ApiResult<CountSummary>.Success(new(1, 0, 0)),
                    nameof(ICountsClient.GetReviewAsync) => Review(),
                    nameof(ICountsClient.GetUncountedAsync) => ApiResult<UncountedBinList>.Success(new(2, 0, [new(Guid.NewGuid(), "ZZ01", true, null, null, null), new(Guid.NewGuid(), "AA02", true, null, null, null)])),
                    nameof(ICountsClient.ListAsync) => ApiResult<CountList>.Success(new(0, [])),
                    nameof(ICountsClient.StartAsync) => ApiResult<CountDetail>.Failed(["Raf sayımda."]),
                    nameof(ICountsClient.ApproveAsync) => ApiResult<ApproveCountResult>.Success(new(Guid.NewGuid(), false, 1, 0)),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<ICountRoundsClient>((_, _) => Task.FromResult<object>(ApiResult<CountRoundPage>.Success(new(0, [])))));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(
                    ApiResult<IReadOnlyList<StockReasonInfo>>.Success([new(Guid.NewGuid(), "Sayım farkı", StockReasonScope.CountDifference, false, 1, true)]))));
                services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name == nameof(IInventoryClient.GetBinBranchesAsync)
                    ? ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depo, "DEPO", "Depo", true, 9, 9)])
                    : ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]))));
                services.AddSingleton(Fake.Of<IDialogService>((name, args) =>
                {
                    if (name == nameof(IDialogService.ShowMessageBoxAsync))
                    {
                        Questions.Add((string)args[1]!);
                        return Task.FromResult<object>(true);
                    }

                    if ((string)args[0]! == "Yeniden say")
                    {
                        this.status = CountStatus.Counting;
                        return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Ok(Detail))));
                    }

                    Finishing.Add(((DialogParameters)args[1]!).ToDictionary(p => p.Key, p => p.Value));
                    this.status = CountStatus.PendingApproval;
                    return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Ok(new SubmitCountResult(CountStatus.PendingApproval)))));
                }));
            });
        }

        public ComponentRenderer Screen { get; }

        public List<string> Questions { get; } = [];

        public List<Dictionary<string, object?>> Finishing { get; } = [];

        public List<Guid> Reviews { get; } = [];

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        private CountDetail Detail => new(
            new CountListItem(Guid.NewGuid(), "SAY-000013", Depo, "DEPO", Guid.NewGuid(), place == BinKind.Shelf ? "AA01" : BinAreas.CodeOf(place), status, default, null, null, 0, false, null)
            {
                BinKind = place,
            }, null, []);

        private ApiResult<CountReview> Review()
        {
            Reviews.Add(Guid.NewGuid());
            var product = Guid.NewGuid();
            return ApiResult<CountReview>.Success(new CountReview(
                Detail.Header, [], [new CountReviewRow(product, "RLM-1", "6205", Guid.NewGuid(), "Kutulu", Guid.NewGuid(), "Adet", 7, 5, -2)], "stamp", [])
            {
                Held = place == BinKind.Damaged ? [new CountHeldGoods(Guid.NewGuid(), "MK-000012", product, "RLM-1", "6205", "Kutulu", 5, "Adet")] : [],
            });
        }

        public async Task<string> OpenAsync()
        {
            root = await Screen.ShowAsync<CountPage>(new() { [nameof(CountPage.Id)] = Guid.NewGuid() });
            return await HtmlAsync();
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
