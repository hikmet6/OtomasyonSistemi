using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Pages;
using Otomasyon.Desktop.Tests.Tabs;
using Otomasyon.IntegrationTests;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Excel;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Pages;
using Otomasyon.Web.Ui.Pages.Roles;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>The root of the page in a tab: what it tells its tab and asks it, and what stands there at the odd addresses. Drawn by the real router.</summary>
public sealed class TabRootTests
{
    [Fact]
    public async Task The_tab_hears_of_its_page_before_anything_is_drawn()
    {
        await using var screen = PageStage.At("/gorevler");
        var drawn = -1;
        var frame = new StageFrame { OnAttach = () => drawn = screen.Parts<IComponent>().Count };

        await ShowAsync(screen, frame);

        Assert.Equal(0, drawn);
        Assert.Equal(["attach"], frame.Heard);
        Assert.NotNull(frame.Page);
    }

    [Theory]
    [InlineData("/bildirimler?okunmamis=1", "/bildirimler?okunmamis=1")]
    [InlineData("bildirimler", "/bildirimler")]
    [InlineData("https://0.0.0.1/bildirimler", "/bildirimler")]
    public async Task A_move_by_code_is_asked_for_and_told(string written, string address)
    {
        await using var screen = PageStage.At("/gorevler");
        var frame = new StageFrame();
        await ShowAsync(screen, frame);

        await screen.RunAsync(() => { screen.Navigation().NavigateTo(written); return Task.CompletedTask; });

        Assert.Equal(["attach", "follow " + address, "went " + address], frame.Heard);
    }

    [Fact]
    public async Task A_link_is_asked_for_and_told()
    {
        await using var screen = PageStage.At("/gorevler");
        var frame = new StageFrame();
        await ShowAsync(screen, frame);

        await screen.RunAsync(() => screen.Navigation().FollowLinkAsync("/bildirimler?okunmamis=1"));

        Assert.Equal(["attach", "follow /bildirimler?okunmamis=1", "went /bildirimler?okunmamis=1"], frame.Heard);
        Assert.Equal("/bildirimler?okunmamis=1", screen.Navigation().Address);
    }

    [Fact]
    public async Task A_page_the_tab_keeps_stays_where_it_is()
    {
        await using var screen = PageStage.At("/gorevler");
        var frame = new StageFrame { OnFollow = _ => false };
        await ShowAsync(screen, frame);

        await screen.RunAsync(() => screen.Navigation().FollowLinkAsync("/bildirimler"));
        await screen.RunAsync(() => { screen.Navigation().NavigateTo("/bildirimler"); return Task.CompletedTask; });

        Assert.Equal(["attach", "follow /bildirimler", "follow /bildirimler"], frame.Heard);
        Assert.Equal("/gorevler", screen.Navigation().Address);
    }

    [Fact]
    public async Task The_tab_moves_its_page_without_being_asked_but_hears_of_it()
    {
        await using var screen = PageStage.At("/gorevler");
        var frame = new StageFrame { OnFollow = _ => false };
        await ShowAsync(screen, frame);

        await screen.RunAsync(() => { frame.Page!.GoTo("/bildirimler"); return Task.CompletedTask; });
        Assert.Equal(["attach", "went /bildirimler"], frame.Heard);
        Assert.Equal("/bildirimler", screen.Navigation().Address);

        // Only that one move.
        await screen.RunAsync(() => { screen.Navigation().NavigateTo("/gorevler"); return Task.CompletedTask; });
        Assert.Equal("follow /gorevler", frame.Heard[^1]);
        Assert.Equal("/bildirimler", screen.Navigation().Address);
    }

    /// <summary>The search goes where it leads by code; the home view is pinned, so its tab sends that to another one.</summary>
    [Fact]
    public async Task A_choice_in_the_search_of_the_home_view_leaves_it_where_it_is()
    {
        await using var screen = PageStage.At("/", [CatalogPermissions.ProductsView]);
        var frame = new StageFrame("/") { OnFollow = _ => false };
        await ShowAsync(screen, frame);

        await screen.RunAsync(() => Assert.Single(screen.Parts<ProductSearchBox>()).OnEnter.InvokeAsync("Ürün Kartları"));

        Assert.Equal(["attach", "follow /urun-kartlari"], frame.Heard);
        Assert.Equal("/", screen.Navigation().Address);
        Assert.Single(screen.Parts<DesktopHome>());
    }

    [Theory]
    [InlineData("/boyle-bir-sayfa-yok")]
    // Signing in belongs to the window; nothing of the web's page for it is shown.
    [InlineData("/giris")]
    public async Task An_address_without_a_screen_says_so_inside_our_layout(string address)
    {
        await using var screen = PageStage.At(address);

        var html = await ShowAsync(screen, new StageFrame(address));

        Assert.Matches("""class="page-bar [^"]*".*<main class="app-content">\s*<h4[^>]*>Sayfa bulunamadı</h4>""", html.ReplaceLineEndings(" "));
        Assert.Empty(screen.Parts<Login>());
    }

    [Fact]
    public async Task A_screen_the_person_may_not_see_says_so()
    {
        await using var screen = PageStage.At("/urun-kartlari");

        var html = await ShowAsync(screen, new StageFrame("/urun-kartlari"));

        Assert.Matches($"""<div role="alert">\s*<h4[^>]*>{PageTexts.NotAllowed}</h4>\s*<p[^>]*>{PageTexts.AskForPermission}</p>\s*</div>""", html);
    }

    [Fact]
    public async Task A_page_that_throws_is_replaced_by_what_to_do_about_it()
    {
        var thrown = new InvalidOperationException("deneme");
        await using var screen = PageStage.At("/markalar", [CatalogPermissions.ProductsView], services =>
            services.AddSingleton(Fake.Of<ICatalogClient>((_, _) => throw thrown)));
        var failures = new List<Exception>();

        var html = await ShowAsync(screen, new StageFrame("/markalar"), failures.Add);

        Assert.Same(thrown, Assert.Single(failures));
        // Plain HTML: MudBlazor may be what broke.
        Assert.Equal(
            $"""<div class="page-failed" role="alert"><strong>{PageTexts.Failed}</strong><span>{PageTexts.TypedIsLost}</span><button type="button">{PageTexts.OpenAnew}</button></div>""",
            Regex.Replace(html, @">\s+<", "><"));

        await screen.PressAsync(PageTexts.OpenAnew);
        Assert.Equal(1, screen.Navigation().Reloads);
    }

    /// <summary>A spoiled answer of the server: every row of the list throws, and each of them twice.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(200)]
    public async Task So_is_one_that_throws_in_many_places_at_once(int rows)
    {
        await using var screen = PageStage.At("/markalar", [CatalogPermissions.ProductsView], services => services
            .AddSingleton(Fake.Of<IFileDownloader>((_, _) => null!))
            .AddSingleton(Fake.Of<ICatalogClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BrandSummary>>.Success([.. Enumerable.Repeat<BrandSummary>(null!, rows)])))));
        var failures = new List<Exception>();

        var root = await screen.ShowAsync<TabRoot>(Parameters(new StageFrame("/markalar"), failures.Add));

        await screen.RunAsync(async () => await Task.Yield());
        Assert.True(failures.Count > rows);
        Assert.Equal($"{PageTexts.Failed} {PageTexts.TypedIsLost} {PageTexts.OpenAnew}", PageStage.Words(await screen.HtmlAsync(root)));
    }

    /// <summary>A page with something typed and not saved is asked before it is closed.</summary>
    [Fact]
    public async Task The_tab_asks_the_page_whether_it_may_go()
    {
        await using var screen = PageStage.At("/gorevler");
        var frame = new StageFrame();
        await ShowAsync(screen, frame);

        Assert.True(await frame.Page!.MayLeaveAsync());

        screen.Service<UnsavedChanges>().Question = () => Task.FromResult(false);
        Assert.False(await frame.Page.MayLeaveAsync());
    }

    /// <summary>In the web the browser asks. Here nobody would, and the person would never see whether the list was written.</summary>
    [Theory]
    [InlineData("Bekle", false)]
    [InlineData("Çık", true)]
    public async Task A_list_that_is_being_written_is_not_left_without_a_question(string reply, bool leaves)
    {
        var written = new TaskCompletionSource<object>();
        await using var screen = AtExcel(written);
        var frame = new StageFrame("/excel");
        var root = await screen.ShowAsync<TabRoot>(Parameters(frame));
        await TryListAsync(screen);
        Assert.True(await frame.Page!.MayLeaveAsync());

        var writing = screen.ClickAsync("Onayla ve yaz");
        var mayLeave = false;
        var asking = screen.RunAsync(async () => mayLeave = await frame.Page.MayLeaveAsync());
        Assert.False(asking.IsCompleted);
        // The server drops what it has not begun to write when nobody waits for it any more, so nothing is promised.
        Assert.Contains(
            "Şimdi çıkarsanız liste yazılmış da olabilir, yazılmamış da; sonucu burada göremezsiniz. Öğrenmek için sonra aynı dosyayı seçip “Dene”ye basın. Yine de çıkılsın mı?",
            await screen.HtmlAsync(root), StringComparison.Ordinal);
        await screen.ClickAsync(reply);
        await asking;
        Assert.Equal(leaves, mayLeave);

        written.SetResult(Listed(isWritten: true));
        await writing;
        Assert.True(await frame.Page.MayLeaveAsync());

        // The next page has nothing of it.
        await screen.RunAsync(() => { screen.Navigation().NavigateTo("/gorevler"); return Task.CompletedTask; });
        Assert.Null(screen.Service<UnsavedChanges>().Question);
    }

    /// <summary>It asks about a write that is over by then, and would hide what came of it.</summary>
    [Fact]
    public async Task The_question_about_a_write_goes_with_the_write_and_the_person_sees_the_result()
    {
        var written = new TaskCompletionSource<object>();
        await using var screen = AtExcel(written);
        var frame = new StageFrame("/excel");
        var root = await screen.ShowAsync<TabRoot>(Parameters(frame));
        await TryListAsync(screen);
        var writing = screen.ClickAsync("Onayla ve yaz");
        bool? mayLeave = null;
        var asking = screen.RunAsync(async () => mayLeave = await frame.Page!.MayLeaveAsync());
        Assert.Single(screen.Buttons("Çık"));

        written.SetResult(Listed(isWritten: true));
        await writing;
        await Task.WhenAny(asking, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        Assert.False(mayLeave);
        Assert.Empty(screen.Buttons("Çık"));
        Assert.Contains(ImportTexts.Result(Listed(isWritten: true).Value!), await screen.HtmlAsync(root), StringComparison.Ordinal);
    }

    /// <summary>The Excel page, where a list can be tried at once and is written when the test says so.</summary>
    private static ComponentRenderer AtExcel(TaskCompletionSource<object> written) =>
        PageStage.At("/excel", add: services => services
            .AddSingleton(Fake.Of<IFileDownloader>((_, _) => null!))
            .AddSingleton(Fake.Of<IExcelClient>((name, args) =>
                name == nameof(IExcelClient.TemplatesAsync)
                    ? Task.FromResult<object>(ApiResult<IReadOnlyList<ImportTemplateInfo>>.Success([new("urunler", "Ürünler", [], CanImport: true, CanExport: true, SupportsUpdate: true)]))
                    : args[4] is null ? Task.FromResult<object>(Listed(isWritten: false))
                    : written.Task)));

    private static async Task TryListAsync(ComponentRenderer screen)
    {
        await screen.RunAsync(() => screen.Parts<InputFile>().Single().OnChange.InvokeAsync(new InputFileChangeEventArgs([new PickedList()])));
        await screen.ClickAsync("Dene");
    }

    private static ApiResult<ImportReport> Listed(bool isWritten) =>
        ApiResult<ImportReport>.Success(new("urunler", ImportMode.AddOnly, isWritten, "ozet", Guid.Empty, 1, 1, 0, 0, 0, [], 0, [], []));

    /// <summary>What was wrong is heard, and not a second fault of our own that covers it.</summary>
    [Fact]
    public async Task A_page_its_tab_does_not_take_ends_without_a_fault_of_its_own()
    {
        var screen = PageStage.At("/gorevler");
        var thrown = new ObjectDisposedException("the tab");

        var heard = await Record.ExceptionAsync(() => ShowAsync(screen, new StageFrame { OnAttach = () => throw thrown }));

        Assert.Same(thrown, heard?.GetBaseException());
        await screen.DisposeAsync();
    }

    /// <summary>A session ends after hours, and the window signs the same person in again. What was typed on the page must still be there.</summary>
    [Fact]
    public async Task Another_sign_in_leaves_the_page_as_it_is_while_the_person_may_see_it()
    {
        var person = new StagePerson(IdentityPermissions.RolesManage);
        await using var screen = PageStage.At("/roller", add: services => services.AddSingleton<AuthenticationStateProvider>(person));
        var root = await StagePerson.ShowAsync<TabRoot>(screen, Parameters(new StageFrame()));
        var page = Assert.Single(screen.Parts<RolesPage>());

        await screen.RunAsync(() => person.SignInAgainAsync(IdentityPermissions.RolesManage, CatalogPermissions.ProductsView));

        Assert.Same(page, Assert.Single(screen.Parts<RolesPage>()));

        await screen.RunAsync(() => person.SignInAgainAsync(CatalogPermissions.ProductsView));
        Assert.Empty(screen.Parts<RolesPage>());
        Assert.Contains(PageTexts.NotAllowed, await screen.HtmlAsync(root), StringComparison.Ordinal);
    }

    private static async Task<string> ShowAsync(ComponentRenderer screen, StageFrame frame, Action<Exception>? failed = null) =>
        await screen.HtmlAsync(await screen.ShowAsync<TabRoot>(Parameters(frame, failed)));

    private static Dictionary<string, object?> Parameters(StageFrame frame, Action<Exception>? failed = null) => new()
    {
        [nameof(TabRoot.Frame)] = frame,
        [nameof(TabRoot.Failed)] = failed ?? (exception => Assert.Fail(exception.ToString())),
        [nameof(TabRoot.Drawn)] = () => { },
    };

    private sealed class PickedList : IBrowserFile
    {
        public string Name => "urunler.xlsx";

        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;

        public long Size => 1;

        public string ContentType => ExcelFile.ContentType;

        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream([1]);
    }
}
