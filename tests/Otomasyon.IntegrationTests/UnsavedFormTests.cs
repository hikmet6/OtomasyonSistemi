using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Orders;

namespace Otomasyon.IntegrationTests;

/// <summary>Stok Giriş, Stok Çıkış, Raf Taşı and Yeni sipariş when they are left: what was filled in and not saved goes only after one question.</summary>
public sealed class UnsavedFormTests
{
    private const string Elsewhere = "bildirimler";

    public static TheoryData<StockForm> Forms => [.. Enum.GetValues<StockForm>()];

    public static TheoryData<StockForm> TabForms => [StockForm.Entry, StockForm.Exit, StockForm.Move];

    public static TheoryData<StockForm, Filled> Filling
    {
        get
        {
            var data = new TheoryData<StockForm, Filled>();
            foreach (var (form, what) in StockFormShop.Cases)
            {
                data.Add(form, what);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task An_untouched_form_is_left_without_a_question(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);

        await desk.LeavesAsync();
    }

    /// <summary>A note, an empty line more, a day, a reason and a shelf are no loss by themselves.</summary>
    [Theory]
    [MemberData(nameof(Forms))]
    public async Task What_is_no_loss_is_not_asked_about(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        await desk.Screen.TypeAsync(form == StockForm.Entry ? "Fatura" : "Not", "sabah");
        if (form != StockForm.Move)
        {
            await desk.Screen.ClickAsync("Satır ekle");
        }

        if (form is StockForm.Entry or StockForm.Order)
        {
            await desk.Screen.TypeAsync(form == StockForm.Entry ? "Giriş tarihi" : "Teslim tarihi", $"{DateTime.Today:dd.MM.yyyy}");
        }

        if (form is StockForm.Entry or StockForm.Move)
        {
            var shelf = desk.Screen.Parts<BinPicker>()[^1];
            await desk.Screen.RunAsync(() => shelf.ValueChanged.InvokeAsync(StockFormShop.Shelf));
            Assert.Equal(StockFormShop.Shelf, desk.Screen.Parts<BinPicker>()[^1].Value);
        }

        if (form != StockForm.Order)
        {
            await desk.TabAsync(form == StockForm.Exit ? 2 : 1);
            await desk.Screen.RunAsync(() => desk.Reason.ValueChanged.InvokeAsync(StockFormShop.Reason.Id));
            Assert.Equal(StockFormShop.Reason.Id, desk.Reason.GetState(x => x.Value));
        }

        await desk.LeavesAsync();
    }

    [Theory]
    [MemberData(nameof(Filling))]
    public async Task What_was_filled_in_is_asked_about_once_and_stays_or_goes(StockForm form, Filled what)
    {
        await using var desk = await Desk.OpenAsync(form);
        await desk.Shop.FillAsync(desk.Screen, what);
        var filled = StockFormShop.On(desk.Screen);

        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Stay);
        Assert.Equal(desk.Shop.Address, desk.Address);
        Assert.Equal(filled, StockFormShop.On(desk.Screen));

        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Leave);
        Assert.Equal("/" + Elsewhere, desk.Address);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_form_the_server_refused_is_still_unsaved(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        desk.Shop.Refusal = "Olmaz.";
        await desk.Shop.FillAndSaveAsync(desk.Screen);

        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Stay);
        Assert.Equal(desk.Shop.Address, desk.Address);
    }

    /// <summary>"Kaydedilmedi" would be believed, and the goods entered again.</summary>
    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_save_on_its_way_is_not_called_unsaved(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        var answer = new TaskCompletionSource();
        desk.Shop.Gate = answer.Task;
        var saving = desk.Shop.FillAndSaveAsync(desk.Screen);
        await UntilAsync(() => desk.Shop.Saves == 1);

        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Stay, unknown: true);
        Assert.Equal(desk.Shop.Address, desk.Address);

        // Changed meanwhile: the one that was sent is still on its way.
        await desk.Shop.FillAsync(desk.Screen, Filled.Unread);
        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.UnknownLeave, unknown: true);
        Assert.Equal("/" + Elsewhere, desk.Address);

        answer.SetResult();
        await saving.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_save_without_an_answer_is_not_called_unsaved(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        desk.Shop.Silent = true;
        await desk.Shop.FillAndSaveAsync(desk.Screen);

        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Stay, unknown: true);
        Assert.Equal(desk.Shop.Address, desk.Address);
        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.UnknownLeave, unknown: true);
        Assert.Equal("/" + Elsewhere, desk.Address);
    }

    /// <summary>The note makes it another form, but the one that was sent may be written all the same.</summary>
    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_form_changed_after_a_lost_answer_is_not_called_unsaved(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        desk.Shop.Silent = true;
        await desk.Shop.FillAndSaveAsync(desk.Screen);
        await desk.Screen.TypeAsync(form == StockForm.Entry ? "Fatura" : "Not", "sabah");

        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Stay, unknown: true);
        Assert.Equal(desk.Shop.Address, desk.Address);
    }

    /// <summary>Another location empties Raf Taşı: there is nothing left to ask about.</summary>
    [Fact]
    public async Task An_empty_form_after_a_lost_answer_is_left_without_a_question()
    {
        await using var desk = await Desk.OpenAsync(StockForm.Move);
        desk.Shop.Silent = true;
        await desk.Shop.FillAndSaveAsync(desk.Screen);
        await desk.Screen.TypeAsync("Not", "sabah");
        await desk.Screen.RunAsync(() => desk.Screen.Parts<OperationLocationSelect>().Single().OnLeft.InvokeAsync());

        Assert.Equal((null, null, null), StockFormShop.On(desk.Screen));
        await desk.LeavesAsync();
    }

    /// <summary>
    /// Raf Taşı: a form without an answer waits under its location. The page left from the other one is asked about, empty or filled, for nobody would
    /// see the form again; and so it is back at its own.
    /// </summary>
    [Theory]
    [InlineData("empty")]
    [InlineData("filled")]
    [InlineData("back")]
    public async Task A_form_that_waits_at_another_location_is_asked_about(string there)
    {
        var second = Guid.NewGuid();
        await using var desk = await Desk.OpenAsync(StockForm.Move, second);
        desk.Shop.Silent = true;
        await desk.Shop.FillAndSaveAsync(desk.Screen);
        var sent = StockFormShop.On(desk.Screen);
        await desk.ChooseLocationAsync(second);
        Assert.Equal((null, null, null), StockFormShop.On(desk.Screen));
        if (there == "filled")
        {
            await desk.Shop.FillAsync(desk.Screen, Filled.Product);
        }
        else if (there == "back")
        {
            await desk.ChooseLocationAsync(StockFormShop.First);
            Assert.Equal(sent, StockFormShop.On(desk.Screen));
        }

        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Stay, unknown: true);
        Assert.Equal(desk.Shop.Address, desk.Address);

        if (there == "back")
        {
            // Written at last: nothing is in doubt any more, here or there.
            desk.Shop.Silent = false;
            await desk.Screen.ClickAsync("Taşı");
            await desk.ChooseLocationAsync(second);
            await desk.LeavesAsync();
        }
    }

    /// <summary>The order came while the question stood there: the page goes to it, and nobody is asked again.</summary>
    [Fact]
    public async Task An_order_saved_under_the_question_opens()
    {
        await using var desk = await Desk.OpenAsync(StockForm.Order);
        var answer = new TaskCompletionSource();
        desk.Shop.Gate = answer.Task;
        var saving = desk.Shop.FillAndSaveAsync(desk.Screen);
        await UntilAsync(() => desk.Shop.Saves == 1);
        var leaving = desk.GoAsync(Elsewhere);
        await UntilAsync(() => desk.Asked == 1);

        answer.SetResult();
        await saving.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await UntilAsync(() => desk.Address != desk.Shop.Address);
        await leaving.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal((1, $"/siparisler/{desk.Shop.Order}"), (desk.Asked, desk.Address));
    }

    [Theory]
    [MemberData(nameof(TabForms))]
    public async Task A_saved_form_is_left_without_a_question_and_the_next_one_begins_empty(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        await desk.Shop.FillAndSaveAsync(desk.Screen);
        await desk.LeavesAsync();

        await desk.GoAsync(desk.Shop.Address);
        await desk.Screen.ClickAsync("Yeni işlem");
        Assert.Equal((null, null, null), StockFormShop.On(desk.Screen));
        await desk.LeavesAsync();

        await desk.GoAsync(desk.Shop.Address);
        await desk.Shop.FillAsync(desk.Screen, Filled.Product);
        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Stay);
    }

    /// <summary>The page itself goes to the order, and the lock hears of that move as of any other.</summary>
    [Fact]
    public async Task A_saved_order_opens_without_a_question()
    {
        await using var desk = await Desk.OpenAsync(StockForm.Order);
        await desk.Shop.FillAndSaveAsync(desk.Screen);

        Assert.Equal((0, $"/siparisler/{desk.Shop.Order}"), (desk.Asked, desk.Address));
    }

    [Fact]
    public async Task Goods_set_aside_are_opened_without_a_question()
    {
        await using var desk = await Desk.OpenAsync(StockForm.Exit);
        await desk.TabAsync(1);
        await desk.Shop.FillAndSaveAsync(desk.Screen);

        await desk.LeavesAsync(desk.Screen.Button("Ayırmayı aç").Href!);
    }

    /// <summary>Its lines do not come back with the other tab to be written again, or asked about.</summary>
    [Theory]
    [MemberData(nameof(TabForms))]
    public async Task A_saved_form_does_not_go_along_to_another_tab(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        await desk.Shop.FillAndSaveAsync(desk.Screen);
        await desk.TabAsync(1);

        Assert.Equal((null, null, null), StockFormShop.On(desk.Screen));
        await desk.LeavesAsync();
    }

    [Theory]
    [MemberData(nameof(TabForms))]
    public async Task An_unsaved_form_goes_along_to_another_tab_and_is_asked_about_there(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        await desk.Shop.FillAsync(desk.Screen, Filled.Product);
        var filled = StockFormShop.On(desk.Screen);
        await desk.TabAsync(1);

        Assert.Equal(filled, StockFormShop.On(desk.Screen));
        await desk.AskedAsync(() => desk.GoAsync(Elsewhere), StockFormShop.Stay);
    }

    /// <summary>"Çıkış" asks, and the move to the sign-in page after it does not ask again.</summary>
    [Theory]
    [MemberData(nameof(Forms))]
    public async Task Signing_out_asks_once(StockForm form)
    {
        await using var desk = await Desk.OpenAsync(form);
        await desk.Shop.FillAsync(desk.Screen, Filled.Product);

        await desk.AskedAsync(desk.SignOutAsync, StockFormShop.Stay);
        Assert.Equal((desk.Shop.Address, 0), (desk.Address, desk.Auth.SignedOut));

        await desk.AskedAsync(desk.SignOutAsync, StockFormShop.Leave);
        Assert.Equal(("/giris", 1), (desk.Address, desk.Auth.SignedOut));
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.True(done());
    }

    /// <summary>One form in a browser that asks its page before it goes.</summary>
    private sealed class Desk : IAsyncDisposable
    {
        private readonly Browser browser;
        private HtmlRootComponent windows;

        private Desk(StockForm form, Guid? second)
        {
            Shop = new StockFormShop(form) { Second = second };
            browser = new Browser(Shop.Address);
            Screen = ComponentRenderer.CreateFor(StockFormShop.Permissions, services =>
            {
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton<NavigationManager>(browser);
                services.AddSingleton<IAuthClient>(Auth);
                Shop.AddTo(services);
            });
            Screen.Service<IDialogService>().DialogInstanceAddedAsync += _ =>
            {
                Asked++;
                return Task.CompletedTask;
            };
        }

        public StockFormShop Shop { get; }

        public ComponentRenderer Screen { get; }

        public Door Auth { get; } = new();

        /// <summary>How many questions came up.</summary>
        public int Asked { get; private set; }

        public string Address => new Uri(browser.Uri).PathAndQuery;

        public MudSelect<Guid?> Reason => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Gerekçe");

        public Task ChooseLocationAsync(Guid location) =>
            Screen.RunAsync(() => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(location));

        public static async Task<Desk> OpenAsync(StockForm form, Guid? second = null)
        {
            var desk = new Desk(form, second);
            desk.windows = await desk.Screen.ShowAsync<MudDialogProvider>([]);
            await desk.Screen.ShowAsync<SignOutItem>([]);
            await (form switch
            {
                StockForm.Entry => desk.Screen.ShowAsync<StockEntryPage>([]),
                StockForm.Exit => desk.Screen.ShowAsync<StockExitPage>([]),
                StockForm.Move => desk.Screen.ShowAsync<StockMovePage>([]),
                _ => desk.Screen.ShowAsync<NewOrderPage>([]),
            });
            return desk;
        }

        public Task GoAsync(string address) => Screen.RunAsync(() => browser.GoAsync(address));

        public Task TabAsync(int index) => Screen.RunAsync(() => Screen.Parts<MudTabs>().Single().ActivePanelIndexChanged.InvokeAsync(index));

        public Task SignOutAsync() => Screen.RunAsync(() => Screen.Parts<MudMenuItem>().Single(item => item.Icon == Icons.Material.Filled.Logout).OnClick.InvokeAsync(new()));

        /// <summary>The form is left at once.</summary>
        public async Task LeavesAsync(string address = "/" + Elsewhere)
        {
            var before = Asked;
            var leaving = GoAsync(address);
            Assert.Equal((before, address), (Asked, Address));
            await leaving;
        }

        /// <summary>The step asks one question, and is done with the answer.</summary>
        public async Task AskedAsync(Func<Task> step, string answer, bool unknown = false)
        {
            var before = Asked;
            var leaving = step();
            for (var i = 0; i < 100 && Screen.Buttons(answer).Count == 0 && !leaving.IsCompleted; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.Equal(before + 1, Asked);
            var html = await Screen.HtmlAsync(windows);
            Assert.Contains(unknown ? StockFormShop.UnknownTitle : "Kaydedilmemiş form", html, StringComparison.Ordinal);
            Assert.Contains(unknown ? StockFormShop.UnknownQuestion : StockFormShop.Question, html, StringComparison.Ordinal);
            await Screen.ClickAsync(answer);
            await leaving.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(before + 1, Asked);
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    /// <summary>Asks the page before it goes, also of a move by code, as the one of the browser does.</summary>
    private sealed class Browser : NavigationManager
    {
        public Browser(string address) => Initialize("https://localhost/", "https://localhost" + address);

        public async Task GoAsync(string address)
        {
            if (await NotifyLocationChangingAsync(address, null, isNavigationIntercepted: false))
            {
                Uri = ToAbsoluteUri(address).AbsoluteUri;
                NotifyLocationChanged(isInterceptedLink: false);
            }
        }

        protected override void NavigateToCore(string uri, NavigationOptions options) => _ = GoAsync(uri);

        protected override void SetNavigationLockState(bool value)
        {
        }
    }

    private sealed class Door : IAuthClient
    {
        public int SignedOut { get; private set; }

        public Task<LoginOutcome> LoginAsync(string userName, string password) => throw new NotSupportedException();

        public Task LogoutAsync()
        {
            SignedOut++;
            return Task.CompletedTask;
        }
    }
}
