using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The day in the three stock forms that send one: a new receipt, a line of a stock entry and goods set aside. The library gives no day
/// for a text it cannot read, and the server then wrote its own: today, or the default week.
/// </summary>
public sealed class StockDayScreenTests
{
    private const string Unreadable = "Tarih okunamadı";

    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly DateOnly Today = ReservationDates.Today(DateTimeOffset.UtcNow);
    private static readonly BinInfo Shelf = new(Guid.NewGuid(), Depo, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly PartyListItem Party = new(Guid.NewGuid(), "C-1", "Çelik Makina", PartyKind.Company, true, true, true);

    public static TheoryData<Form> Forms => [Form.Receipt, Form.Entry, Form.Reserve];

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_day_nobody_can_read_stops_the_form(Form form)
    {
        await using var desk = new Desk(form);
        await desk.OpenAsync();
        var day = Near(form);
        foreach (var typed in new[] { "32.01.2027", $"{day:d.M.yy}x", "dün" })
        {
            await desk.TypeAsync(typed);
            await desk.SendAsync();

            Assert.Empty(desk.Sent);
            Assert.Contains(Unreadable, await desk.HtmlAsync(), StringComparison.Ordinal);
        }

        await desk.TypeAsync($"{day:dd.MM.yyyy}");
        Assert.DoesNotContain(Unreadable, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.SendAsync();

        Assert.Equal([day], desk.Sent);
    }

    /// <summary>An emptied box is no unread one: the server writes its own day, the one the box begins with (a new receipt says so under it).</summary>
    [Theory]
    [MemberData(nameof(Forms))]
    public async Task An_emptied_day_is_sent_as_none(Form form)
    {
        await using var desk = new Desk(form);
        await desk.OpenAsync();
        await desk.TypeAsync("dün");
        await desk.TypeAsync(string.Empty);
        await desk.SendAsync();

        Assert.Equal([null], desk.Sent);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task The_box_begins_offers_and_says_what_it_did(Form form)
    {
        await using var desk = new Desk(form);
        await desk.OpenAsync();
        var box = desk.Boxes.Single();
        DateOnly? begins = form switch { Form.Receipt => null, Form.Entry => Today, _ => ReservationDates.DefaultOpen(Today) };
        (DateTime?, DateTime?, string?) offers = form switch
        {
            Form.Receipt => (null, ReservationDates.Picker(Today), "Boş bırakılırsa bugün"),
            Form.Entry => (null, null, null),
            _ => (ReservationDates.Picker(Today), ReservationDates.Picker(ReservationDates.LatestOpen(Today, false)), null),
        };
        Assert.Equal(offers, (box.GetState(b => b.MinDate), box.GetState(b => b.MaxDate), box.HelperText));
        Assert.Equal(form == Form.Receipt, box.Clearable); // only there does the box say what an empty one means

        await desk.SendAsync();
        Assert.Equal([begins], desk.Sent);
    }

    /// <summary>A readable day the server does not take is sent, and what it says stands at the box.</summary>
    [Theory]
    [MemberData(nameof(Forms))]
    public async Task What_the_server_refuses_of_the_day_stands_at_the_box(Form form)
    {
        await using var desk = new Desk(form) { Refusal = "Bu tarih olamaz." };
        await desk.OpenAsync();
        var day = Today.AddDays(form == Form.Reserve ? -1 : 1);
        await desk.TypeAsync($"{day:dd.MM.yyyy}");
        await desk.SendAsync();

        Assert.Equal([day], desk.Sent);
        var box = desk.Boxes.Single();
        Assert.Equal((true, desk.Refusal), (box.GetState(b => b.Error), box.GetState(b => b.ErrorText)));
    }

    /// <summary>Each line of an entry has its own box: one unread stops the whole entry and only it says so; deleted, it stops nothing.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task An_unread_day_of_one_line_stops_the_entry_until_the_line_is_deleted(int unread)
    {
        await using var desk = new Desk(Form.Entry);
        await desk.OpenAsync();
        await desk.Screen.ClickAsync("Satır ekle");
        await desk.TypeAsync($"{Today.AddDays(-3):dd.MM.yyyy}", 1 - unread);
        await desk.TypeAsync("dün", unread);
        await desk.SendAsync();

        Assert.Empty(desk.Sent);
        Assert.Equal([unread == 0, unread == 1], desk.Boxes.Select(b => b.GetState(x => x.Error)));

        await desk.Screen.RunAsync(() => desk.Screen.Buttons("Satırı sil")[unread].OnClick.InvokeAsync(new()));
        await desk.SendAsync();

        Assert.Equal([Today.AddDays(-3)], desk.Sent);
    }

    /// <summary>The last day is asked only of goods set aside: the other exits are written whatever stood in its box.</summary>
    [Fact]
    public async Task An_unread_last_day_does_not_stop_another_exit()
    {
        await using var desk = new Desk(Form.Reserve);
        await desk.OpenAsync();
        await desk.TypeAsync("yarın");
        await desk.TabAsync(1);
        await desk.Screen.ClickAsync("Kaydet");

        Assert.Equal(1, desk.Posted);
    }

    /// <summary>An unread text goes with its box when another tab is opened. Back again the box shows the day that will be written, not nothing.</summary>
    [Fact]
    public async Task A_last_day_left_unread_on_the_way_to_another_tab_is_the_default_again_in_sight()
    {
        await using var desk = new Desk(Form.Reserve);
        await desk.OpenAsync();
        await desk.TypeAsync("yarın");
        await desk.TabAsync(1);
        await desk.TabAsync(0);

        Assert.Equal(ReservationDates.Picker(ReservationDates.DefaultOpen(Today)), desk.Boxes.Single().Date);
        await desk.SendAsync();
        Assert.Equal([ReservationDates.DefaultOpen(Today)], desk.Sent);
    }

    /// <summary>Goods set aside without a day, whose answer was lost, go again as they were after a look at another tab: same body, same key.</summary>
    [Fact]
    public async Task A_form_whose_answer_was_lost_is_not_changed_by_a_look_at_another_tab()
    {
        await using var desk = new Desk(Form.Reserve) { Lost = true };
        await desk.OpenAsync();
        await desk.TypeAsync(string.Empty);
        await desk.SendAsync();
        await desk.TabAsync(1);
        await desk.TabAsync(0);
        await desk.SendAsync();

        Assert.Equal([null, null], desk.Sent);
        Assert.Single(desk.Keys.Distinct());
    }

    /// <summary>A day the form takes: a receipt and an entry came before today, goods are set aside for later.</summary>
    private static DateOnly Near(Form form) => Today.AddDays(form == Form.Reserve ? 3 : -3);

    public enum Form
    {
        Receipt,
        Entry,
        Reserve,
    }

    private sealed class Desk : IAsyncDisposable
    {
        private readonly Form form;
        private HtmlRootComponent root;

        public Desk(Form form)
        {
            this.form = form;
            string[] may = form == Form.Entry ? [InventoryPermissions.StockEntryCreate] : [InventoryPermissions.ReservationsCreate, InventoryPermissions.StockExitWaste];
            Screen = ComponentRenderer.CreateFor(may, services =>
            {
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depo, "DEPO", "Merkez Depo", true, 2, 2)]),
                    nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]),
                    nameof(IInventoryClient.GetBinsAsync) => ApiResult<IReadOnlyList<BinInfo>>.Success([Shelf, Shelf with { Id = Guid.NewGuid(), Kind = BinKind.Reserved, Code = "AYRILANLAR" }]),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IStockClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["okunamadı"]))));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((name, args) =>
                {
                    if (name == nameof(IStockOperationsClient.GetReasonsAsync))
                    {
                        return Task.FromResult<object>(ApiResult<IReadOnlyList<StockReasonInfo>>.Success([]));
                    }

                    Assert.Equal(nameof(IStockOperationsClient.PostAsync), name);
                    Posted++;
                    var request = (StockOperationRequest)args[1]!;
                    if (form == Form.Entry)
                    {
                        Sent.AddRange(request.Lines.Select(l => l.ReceiptDate));
                    }

                    return Task.FromResult<object>(ApiResult<StockOperationResult>.Failed(Refused("lines[0].receiptDate")));
                }));
                services.AddSingleton(Fake.Of<IOrdersClient>((name, args) =>
                {
                    Assert.Equal(nameof(IOrdersClient.CreateAsync), name);
                    var request = (CreateOrderRequest)args[0]!;
                    Sent.Add(request.ExpiresAt);
                    Keys.Add(request.IdempotencyKey);
                    return Task.FromResult<object>(ApiResult<OrderOperationResult>.Failed(Refused("expiresAt")));
                }));
                services.AddSingleton(Fake.Of<IReceiptsClient>((name, args) =>
                {
                    Assert.Equal(nameof(IReceiptsClient.OpenAsync), name);
                    Sent.Add(((OpenReceiptRequest)args[0]!).ArrivalDate);
                    return Task.FromResult<object>(ApiResult<ReceiptDetail>.Failed(Refused("arrivalDate")));
                }));
            });
        }

        public ComponentRenderer Screen { get; }

        public List<DateOnly?> Sent { get; } = [];

        /// <summary>The keys the goods set aside went out with.</summary>
        public List<string?> Keys { get; } = [];

        /// <summary>How many stock operations were posted.</summary>
        public int Posted { get; private set; }

        public string Refusal { get; init; } = "Kaydedilemedi.";

        /// <summary>No answer comes back, instead of a refusal.</summary>
        public bool Lost { get; init; }

        public IReadOnlyList<MudDatePicker> Boxes => Screen.Parts<MudDatePicker>();

        private ApiResult Refused(string field) => Lost
            ? new ApiResult { Errors = ["Sunucu yanıt vermedi."], NoAnswer = true }
            : new ApiResult { Errors = [Refusal], Fields = new Dictionary<string, IReadOnlyList<string>> { [field] = [Refusal] } };

        public async Task OpenAsync()
        {
            if (form != Form.Receipt)
            {
                root = form == Form.Entry ? await Screen.ShowAsync<StockEntryPage>([]) : await Screen.ShowAsync<StockExitPage>([]);
                return;
            }

            root = await Screen.ShowAsync<MudDialogProvider>([]);
            await Screen.RunAsync(() => Screen.Service<IDialogService>().ShowAsync<OpenReceiptDialog>("Yeni mal kabul", new DialogParameters
            {
                ["Branches"] = new[] { new BinBranchSummary(Depo, "DEPO", "Merkez Depo", true, 2, 2) }, ["BranchId"] = Depo,
            }));
            await Screen.RunAsync(() => Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(Party));
        }

        public Task TypeAsync(string text, int line = 0) =>
            Screen.TypeAsync(form switch { Form.Receipt => "Geliş tarihi", Form.Entry => "Giriş tarihi", _ => "Ayırma süresi" }, text, line);

        public Task SendAsync() => Screen.ClickAsync(form switch { Form.Receipt => "Mal kabulü aç", Form.Entry => "Kaydet", _ => "Ayır" });

        public Task TabAsync(int index) => Screen.RunAsync(() => Screen.Parts<MudTabs>().Single().ActivePanelIndexChanged.InvokeAsync(index));

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
