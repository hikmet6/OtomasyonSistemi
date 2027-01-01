using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Company;

namespace Otomasyon.IntegrationTests;

/// <summary>Firma Bilgileri on the screen, and the logo at the two places that show it: the top bar and the head of the papers.</summary>
public sealed partial class CompanyScreenTests
{
    private static readonly CompanyDetails Plain = new("Örnek Rulman", Phone: "0212 000 00 00", RowVersion: [1]);
    private static readonly CompanyDetails Branded = Plain with { Logo = new("abc", "image/png") };

    private sealed class Office : ICompanyClient
    {
        public CompanyDetails Company { get; set; } = Plain;

        public List<object> Sent { get; } = [];

        public ApiResult? Refusal { get; set; }

        /// <summary>The data cannot be read.</summary>
        public bool Unread { get; set; }

        /// <summary>Saving waits for this, as on a slow line.</summary>
        public Task Line { get; set; } = Task.CompletedTask;

        /// <summary>Every question is answered with yes.</summary>
        public ComponentRenderer Screen() => ComponentRenderer.CreateFor([OrganizationPermissions.CompanyManage], services =>
        {
            services.AddSingleton<ICompanyClient>(this);
            services.AddSingleton(Fake.Of<IDialogService>((_, _) => Task.FromResult<object>(true)));
        });

        public string LogoAddress(CompanyLogoInfo logo) => $"logo/{logo.Hash}";

        public Task<ApiResult<CompanyDetails>> GetAsync() =>
            Task.FromResult(Unread ? ApiResult<CompanyDetails>.Failed(["Sunucuya ulaşılamadı."]) : ApiResult<CompanyDetails>.Success(Company));

        public async Task<ApiResult<CompanyDetails>> SaveAsync(SaveCompanyRequest request)
        {
            Sent.Add(request);
            await Line;
            return Refusal is { } refusal ? ApiResult<CompanyDetails>.Failed(refusal)
                : ApiResult<CompanyDetails>.Success(Company = Company with { Name = request.Name!, Phone = request.Phone, RowVersion = [2] });
        }

        public Task<ApiResult<CompanyLogoInfo>> SaveLogoAsync(SaveCompanyLogoRequest request)
        {
            Sent.Add(request);
            Company = Branded;
            return Task.FromResult(ApiResult<CompanyLogoInfo>.Success(Branded.Logo!));
        }

        public Task<ApiResult> RemoveLogoAsync(CompanyLogoInfo seen)
        {
            Sent.Add(seen);
            Company = Refusal is null ? Plain : Company;
            return Task.FromResult(Refusal ?? new ApiResult());
        }
    }

    [Fact]
    public async Task Without_a_logo_the_bar_and_the_papers_look_as_before()
    {
        await using var screen = new Office().Screen();

        var bar = await screen.HtmlAsync(await screen.ShowAsync<TopbarTitle>([]));
        var slip = await screen.HtmlAsync(await screen.ShowAsync<CompanyHead>(new() { ["Name"] = "Örnek Rulman", ["BranchName"] = "Merkez" }));
        var dispatch = await screen.HtmlAsync(await screen.ShowAsync<CompanyHead>(new() { ["Name"] = "Örnek Rulman" }));

        Assert.Equal("<h6 class=\"mud-typography mud-typography-h6 topbar-title\">Otomasyon</h6>", bar.Trim());
        Assert.Equal("<div class=\"slip-company\"><b>Örnek Rulman</b><div>Merkez</div></div>", slip.Trim());
        Assert.Equal("<div class=\"slip-company\"><b>Örnek Rulman</b></div>", dispatch.Trim());
    }

    [Fact]
    public async Task With_a_logo_both_show_it_and_a_later_change_reaches_the_open_bar()
    {
        var office = new Office { Company = Branded };
        await using var screen = office.Screen();

        var bar = await screen.ShowAsync<TopbarTitle>([]);
        var slip = await screen.HtmlAsync(await screen.ShowAsync<CompanyHead>(new() { ["Name"] = "Örnek Rulman", ["BranchName"] = "Merkez" }));

        Assert.Contains("src=\"logo/abc\" alt=\"Örnek Rulman\"", await screen.HtmlAsync(bar), StringComparison.Ordinal);
        Assert.Contains("<img src=\"logo/abc\" alt", slip, StringComparison.Ordinal);
        Assert.Contains("<b>Örnek Rulman</b><div>Merkez</div>", slip, StringComparison.Ordinal);

        await screen.RunAsync(() =>
        {
            screen.Service<CompanyBrand>().Show(Plain);
            return Task.CompletedTask;
        });
        Assert.Contains("Otomasyon", await screen.HtmlAsync(bar), StringComparison.Ordinal);
    }

    /// <summary>One place knows how the head of a paper looks: a page with its own would stay without the logo.</summary>
    [Fact]
    public void Every_paper_that_names_the_company_uses_the_one_head()
    {
        var pages = RepoFiles.UiPages().Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f))).ToList();

        Assert.Equal(["CompanyHead.razor"], pages.Where(p => p.Text.Contains("class=\"slip-company", StringComparison.Ordinal)).Select(p => p.Name));
        Assert.Equal(
            ["DeliveryNotePrintPage.razor", "DispatchSlipPrintPage.razor", "DistributionListPrintPage.razor"],
            pages.Where(p => CompanyNames().IsMatch(p.Text)).Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.All(pages.Where(p => CompanyNames().IsMatch(p.Text)), p => Assert.Single(CompanyNames().Matches(p.Text)));
        Assert.All(pages.Where(p => CompanyNames().IsMatch(p.Text)), p => Assert.Contains("<CompanyHead Name=", p.Text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_page_sends_the_whole_card_with_the_version_it_read()
    {
        var office = new Office();
        await using var screen = office.Screen();
        var root = await screen.ShowAsync<CompanyPage>([]);

        await screen.TypeAsync("Firma adı", " Yeni Ad ");
        await screen.TypeAsync("Telefon", " ");
        await screen.ClickAsync("Kaydet");

        var sent = Assert.IsType<SaveCompanyRequest>(Assert.Single(office.Sent));
        Assert.Equal(("Yeni Ad", null, 1), (sent.Name, sent.Phone, sent.RowVersion!.Single()));

        office.Refusal = ApiResult.Failed(["Firma adı gerekli."]);
        await screen.TypeAsync("Firma adı", "");
        await screen.ClickAsync("Kaydet");
        Assert.Contains("Firma adı gerekli.", await screen.HtmlAsync(root), StringComparison.Ordinal);
        Assert.Equal(2, ((SaveCompanyRequest)office.Sent[1]).RowVersion!.Single());
    }

    [Fact]
    public async Task A_logo_is_saved_as_it_is_picked_and_what_is_typed_stays()
    {
        var office = new Office();
        await using var screen = office.Screen();
        var root = await screen.ShowAsync<CompanyPage>([]);
        await screen.TypeAsync("Firma adı", "Yazılıyor");

        await PickAsync(screen, new PickedFile(new byte[CompanyLimits.LogoBytes + 1]));
        Assert.Contains("Logo en çok 1 MB olabilir.", await screen.HtmlAsync(root), StringComparison.Ordinal);
        Assert.Empty(office.Sent);

        await PickAsync(screen, new PickedFile([1, 2, 3]));
        var html = await screen.HtmlAsync(root);
        Assert.Equal([1, 2, 3], Assert.IsType<SaveCompanyLogoRequest>(Assert.Single(office.Sent)).Content!);
        Assert.Contains("logo/abc", html, StringComparison.Ordinal);
        Assert.Contains("Yazılıyor", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Logo en çok 1 MB olabilir.", html, StringComparison.Ordinal);
        Assert.Equal("logo/abc", screen.Service<CompanyBrand>().LogoAddress);

        await PickAsync(screen, new PickedFile([4]));
        Assert.Equal([null, "abc"], office.Sent.Cast<SaveCompanyLogoRequest>().Select(r => r.SeenHash));
    }

    [Fact]
    public async Task The_logo_on_the_screen_is_the_one_that_is_removed()
    {
        var office = new Office { Company = Branded, Refusal = ApiResult.Failed(["Logo değişti."]) };
        await using var screen = office.Screen();
        var root = await screen.ShowAsync<CompanyPage>([]);

        await screen.ClickAsync("Logoyu kaldır");
        Assert.Contains("Logo değişti.", await screen.HtmlAsync(root), StringComparison.Ordinal);
        Assert.Equal("logo/abc", screen.Service<CompanyBrand>().LogoAddress);

        office.Refusal = null;
        await screen.ClickAsync("Logoyu kaldır");
        Assert.Contains("Henüz logo yok.", await screen.HtmlAsync(root), StringComparison.Ordinal);
        Assert.Null(screen.Service<CompanyBrand>().LogoAddress);
        Assert.Equal([Branded.Logo!, Branded.Logo!], office.Sent);
    }

    /// <summary>The answer draws the form anew, so nothing may be typed that it would take away.</summary>
    [Fact]
    public async Task The_boxes_are_closed_while_the_card_is_saved()
    {
        var line = new TaskCompletionSource();
        await using var screen = new Office { Line = line.Task }.Screen();
        await screen.ShowAsync<CompanyPage>([]);
        await screen.TypeAsync("Telefon", "1");

        var saving = screen.ClickAsync("Kaydet");
        Assert.Equal(7, screen.Parts<MudTextField<string>>().Count(b => b.Disabled));

        line.SetResult();
        await saving;
        Assert.DoesNotContain(screen.Parts<MudTextField<string>>(), b => b.Disabled);
    }

    [Fact]
    public async Task What_the_server_refuses_is_said_at_its_box()
    {
        var office = new Office();
        await using var screen = office.Screen();
        var root = await screen.ShowAsync<CompanyPage>([]);
        foreach (var (field, label) in new[]
        {
            ("name", "Firma adı"), ("address", "Adres"), ("phone", "Telefon"), ("email", "E-posta"), ("website", "Web adresi"), ("taxOffice", "Vergi dairesi"), ("taxNumber", "Vergi numarası"),
        })
        {
            office.Refusal = new() { Errors = ["Yanlış."], Fields = new Dictionary<string, IReadOnlyList<string>> { [field] = ["Yanlış."] } };
            await screen.TypeAsync("Telefon", field);
            await screen.ClickAsync("Kaydet");
            await screen.LeaveBoxAsync(label); // the library checks the box by itself then

            Assert.Contains("mud-input-helper-text mud-input-error", await screen.HtmlAsync(root), StringComparison.Ordinal);
            Assert.Equal([(label, "Yanlış.")], screen.Parts<MudTextField<string>>().Where(b => b.HasErrors).Select(b => (b.Label, b.GetErrorText())));
        }

        office.Refusal = null;
        await screen.ClickAsync("Kaydet");
        Assert.DoesNotContain(screen.Parts<MudTextField<string>>(), b => b.HasErrors);
        Assert.DoesNotContain("Yanlış.", await screen.HtmlAsync(root), StringComparison.Ordinal);
    }

    /// <summary>A paper opened by its address has no top bar that read the logo before it: "Yazdır" waits for the picture itself.</summary>
    [Fact]
    public async Task A_paper_is_printed_with_its_logo_or_says_that_it_lacks_it()
    {
        const string missing = "Firma logosu okunamadı";
        await using var plain = new Office().Screen();
        var without = await PaperAsync(plain);
        Assert.False(plain.Button("Yazdır").Disabled);
        Assert.DoesNotContain(missing, await plain.HtmlAsync(without), StringComparison.Ordinal);

        foreach (var (name, lacks) in new[] { ("onload", false), ("onerror", true) })
        {
            await using var branded = new Office { Company = Branded }.Screen();
            var paper = await PaperAsync(branded);
            Assert.True(branded.Button("Yazdır").Disabled);
            await branded.PictureAsync(name);
            Assert.False(branded.Button("Yazdır").Disabled);
            Assert.Equal(lacks, (await branded.HtmlAsync(paper)).Contains(missing, StringComparison.Ordinal));
        }

        await using var offline = new Office { Unread = true }.Screen();
        var unread = await PaperAsync(offline);
        Assert.False(offline.Button("Yazdır").Disabled);
        Assert.Contains(missing, await offline.HtmlAsync(unread), StringComparison.Ordinal);
    }

    private static Task<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent> PaperAsync(ComponentRenderer screen) =>
        screen.ShowAsync<A4Page>(new()
        {
            [nameof(A4Page.Ready)] = true,
            [nameof(A4Page.ChildContent)] = (RenderFragment)(paper =>
            {
                paper.OpenComponent<CompanyHead>(0);
                paper.AddAttribute(1, nameof(CompanyHead.Name), "Örnek Rulman");
                paper.CloseComponent();
            }),
        });

    private static Task PickAsync(ComponentRenderer screen, IBrowserFile file) =>
        screen.RunAsync(() => screen.Parts<InputFile>().Single().OnChange.InvokeAsync(new InputFileChangeEventArgs([file])));

    [GeneratedRegex(@"\.CompanyName")]
    private static partial Regex CompanyNames();

    private sealed class PickedFile(byte[] content) : IBrowserFile
    {
        public string Name => "logo.png";

        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;

        public long Size => content.Length;

        public string ContentType => "image/png";

        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream(content);
    }
}
