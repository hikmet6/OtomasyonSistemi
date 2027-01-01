using System.Text.RegularExpressions;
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

        public ComponentRenderer Screen() => ComponentRenderer.CreateFor([OrganizationPermissions.CompanyManage], services =>
            services.AddSingleton<ICompanyClient>(this));

        public string LogoAddress(CompanyLogoInfo logo) => $"logo/{logo.Hash}";

        public Task<ApiResult<CompanyDetails>> GetAsync() => Task.FromResult(ApiResult<CompanyDetails>.Success(Company));

        public Task<ApiResult<CompanyDetails>> SaveAsync(SaveCompanyRequest request)
        {
            Sent.Add(request);
            return Task.FromResult(Refusal is { } refusal ? ApiResult<CompanyDetails>.Failed(refusal)
                : ApiResult<CompanyDetails>.Success(Company = Company with { Name = request.Name!, Phone = request.Phone, RowVersion = [2] }));
        }

        public Task<ApiResult<CompanyLogoInfo>> SaveLogoAsync(SaveCompanyLogoRequest request)
        {
            Sent.Add(request);
            Company = Branded;
            return Task.FromResult(ApiResult<CompanyLogoInfo>.Success(Branded.Logo!));
        }

        public Task<ApiResult> RemoveLogoAsync() => throw new NotSupportedException();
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
    }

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
