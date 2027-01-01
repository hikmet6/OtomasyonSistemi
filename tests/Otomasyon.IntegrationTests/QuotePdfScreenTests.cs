using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Crm;

namespace Otomasyon.IntegrationTests;

/// <summary>Teklif Ayarları and the PDF buttons of a quote, drawn whole (CRM-06).</summary>
public sealed class QuotePdfScreenTests
{
    private static readonly Guid Quote = Guid.NewGuid();
    private static readonly QuoteSettingsInfo Settings = new(15, 20.00m, "Peşin", null, "Koşul", null, new(2027, 1, 1, 9, 0, 0, TimeSpan.Zero), "Ayşe Yılmaz", [1]);

    [Fact]
    public async Task The_settings_are_sent_whole_with_the_version_that_was_read()
    {
        await using var desk = new Desk(CrmPermissions.QuoteSettingsManage);
        var root = await desk.Screen.ShowAsync<QuoteSettingsPage>([]);
        var html = await desk.Screen.HtmlAsync(root);
        Assert.Contains("01.01.2027 12:00 · Ayşe Yılmaz", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/firma-bilgileri\"", html, StringComparison.Ordinal);

        await desk.Screen.TypeAsync("Geçerlilik (gün)", "30");
        await desk.Screen.TypeAsync("Banka bilgileri", " Örnek Banka\nTR00 ");
        await desk.Screen.ClickAsync("Kaydet");

        var sent = Assert.IsType<SaveQuoteSettingsRequest>(Assert.Single(desk.Sent));
        Assert.Equal((30, 20m, "Peşin", null, "Koşul", "Örnek Banka\nTR00", 1),
            (sent.ValidityDays, sent.VatRate, sent.PaymentTerms, sent.DeliveryTerms, sent.GeneralTerms, sent.BankDetails, sent.RowVersion!.Single()));

        desk.Refusal = ApiResult.Failed(["Teklif ayarları siz düzenlerken başka biri tarafından değiştirildi; yeniden açın."]);
        await desk.Screen.TypeAsync("Ödeme koşulu", "60 gün");
        await desk.Screen.ClickAsync("Kaydet");
        html = await desk.Screen.HtmlAsync(root);
        Assert.Contains("yeniden açın.", html, StringComparison.Ordinal);
        Assert.Contains("60 gün", html, StringComparison.Ordinal);

        // The way on: what the other one saved, and a save from there.
        desk.Current = Settings with { PaymentTerms = "45 gün", RowVersion = [9] };
        desk.Refusal = null;
        await desk.Screen.ClickAsync("Güncel ayarları getir");
        html = await desk.Screen.HtmlAsync(root);
        Assert.Contains("45 gün", html, StringComparison.Ordinal);
        Assert.DoesNotContain("60 gün", html, StringComparison.Ordinal);
        Assert.DoesNotContain("yeniden açın.", html, StringComparison.Ordinal);
        await desk.Screen.ClickAsync("Kaydet");
        sent = Assert.IsType<SaveQuoteSettingsRequest>(desk.Sent[^1]);
        Assert.Equal(("45 gün", 9), (sent.PaymentTerms, sent.RowVersion!.Single()));
    }

    [Fact]
    public async Task A_sample_that_fails_offers_no_reading_of_the_settings()
    {
        await using var desk = new Desk(CrmPermissions.QuoteSettingsManage) { Refusal = ApiResult.Failed(["PDF hazırlanamadı."]) };
        var root = await desk.Screen.ShowAsync<QuoteSettingsPage>([]);

        await desk.Screen.ClickAsync("Örnek PDF'i gör");

        Assert.Contains("PDF hazırlanamadı.", await desk.Screen.HtmlAsync(root), StringComparison.Ordinal);
        Assert.Empty(desk.Screen.Buttons("Güncel ayarları getir"));
    }

    /// <summary>The answer of a save takes the place of the boxes: what was typed meanwhile would be gone without a word.</summary>
    [Fact]
    public async Task The_boxes_are_closed_while_a_save_is_on_its_way()
    {
        var line = new TaskCompletionSource();
        await using var desk = new Desk(CrmPermissions.QuoteSettingsManage) { Line = line.Task };
        await desk.Screen.ShowAsync<QuoteSettingsPage>([]);
        bool[] Closed() => [.. desk.Screen.Parts<NumberBox>().Select(b => b.Disabled), .. desk.Screen.Parts<MudTextField<string>>().Select(b => b.Disabled)];

        var saving = desk.Screen.ClickAsync("Kaydet");

        Assert.Equal(Enumerable.Repeat(true, 6), Closed());
        line.SetResult();
        await saving;
        Assert.Equal(Enumerable.Repeat(false, 6), Closed());
    }

    [Theory]
    [InlineData("Geçerlilik (gün)", "12,5", "0 ile 365 arasında tam gün yazın.")]
    [InlineData("Geçerlilik (gün)", "", "0 ile 365 arasında tam gün yazın.")]
    [InlineData("KDV %", "", "KDV oranını yazın.")]
    [InlineData("KDV %", "yirmi", null)]
    public async Task A_number_that_cannot_be_sent_stops_the_save_and_the_sample(string label, string typed, string? message)
    {
        await using var desk = new Desk(CrmPermissions.QuoteSettingsManage);
        var root = await desk.Screen.ShowAsync<QuoteSettingsPage>([]);

        await desk.Screen.TypeAsync(label, typed);
        await desk.Screen.ClickAsync("Kaydet");
        await desk.Screen.ClickAsync("Örnek PDF'i gör");

        Assert.Empty(desk.Sent);
        Assert.Empty(desk.Files);
        if (message is not null)
        {
            Assert.Contains(message, await desk.Screen.HtmlAsync(root), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_sample_opens_with_what_is_typed_and_not_saved()
    {
        await using var desk = new Desk(CrmPermissions.QuoteSettingsManage, OrganizationPermissions.CompanyManage);
        var root = await desk.Screen.ShowAsync<QuoteSettingsPage>([]);
        Assert.Contains("href=\"/firma-bilgileri\"", await desk.Screen.HtmlAsync(root), StringComparison.Ordinal);

        await desk.Screen.TypeAsync("Genel koşullar", "Yeni koşul");
        await desk.Screen.ClickAsync("Örnek PDF'i gör");

        Assert.Equal("Yeni koşul", Assert.IsType<SaveQuoteSettingsRequest>(Assert.Single(desk.Sent)).GeneralTerms);
        Assert.Equal(["opened ornek-teklif.pdf application/pdf"], desk.Files);
    }

    [Fact]
    public async Task A_revision_is_opened_or_kept_as_a_file()
    {
        await using var desk = new Desk(CrmPermissions.QuotesView, PartiesPermissions.PartiesDetails);
        await desk.ActionsAsync();

        await desk.Screen.ClickAsync("PDF aç");
        await desk.Screen.ClickAsync("PDF indir");

        Assert.Equal([(Quote, 2), (Quote, 2)], desk.Sent);
        Assert.Equal(["opened TK-000001-R2.pdf application/pdf", "saved TK-000001-R2.pdf application/pdf"], desk.Files);
    }

    [Fact]
    public async Task A_refused_file_is_explained_and_nothing_is_handed_out()
    {
        await using var desk = new Desk(CrmPermissions.QuotesView, PartiesPermissions.PartiesManage) { Refusal = ApiResult.Failed(["PDF hazırlanamadı."]) };
        await desk.ActionsAsync();

        await desk.Screen.ClickAsync("PDF aç");
        await desk.Screen.ClickAsync("PDF indir");

        Assert.Empty(desk.Files);
        Assert.Contains(desk.Screen.Service<ISnackbar>().ShownSnackbars, s => s.Message?.Contains("PDF hazırlanamadı.", StringComparison.Ordinal) == true);
        Assert.False(desk.Screen.Button("PDF aç").Disabled);
    }

    /// <summary>The file carries the customer's address (S75).</summary>
    [Theory]
    [InlineData(CrmPermissions.QuotesView)]
    [InlineData(CrmPermissions.QuotesView, PartiesPermissions.PartiesView)]
    [InlineData(PartiesPermissions.PartiesDetails)]
    public async Task Without_either_right_there_are_no_buttons(params string[] rights)
    {
        await using var desk = new Desk(rights);
        await desk.ActionsAsync();

        Assert.Empty(desk.Screen.Parts<MudButton>());
    }

    private sealed class Desk : IAsyncDisposable
    {
        public Desk(params string[] permissions) => Screen = ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddSingleton(Fake.Of<ICrmClient>((name, args) => OnTheLineAsync(name, name switch
            {
                nameof(ICrmClient.GetQuoteSettingsAsync) => ApiResult<QuoteSettingsInfo>.Success(Current),
                nameof(ICrmClient.SaveQuoteSettingsAsync) => Answer(args![0]!, Settings with { RowVersion = [2] }),
                nameof(ICrmClient.GetSampleQuotePdfAsync) => Answer(args![0]!, new ExcelFile("ornek-teklif.pdf", [1])),
                nameof(ICrmClient.GetQuotePdfAsync) => Answer(((Guid)args![0]!, (int)args[1]!), new ExcelFile($"TK-000001-R{args[1]}.pdf", [1])),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton<IFileDownloader>(new Hands(Files));
        });

        public ComponentRenderer Screen { get; }

        public List<object> Sent { get; } = [];

        public List<string> Files { get; } = [];

        public ApiResult? Refusal { get; set; }

        /// <summary>What reading the settings answers.</summary>
        public QuoteSettingsInfo Current { get; set; } = Settings;

        /// <summary>A save is answered when this is done.</summary>
        public Task Line { get; init; } = Task.CompletedTask;

        public Task ActionsAsync() => Screen.ShowAsync<QuotePdfActions>(new() { [nameof(QuotePdfActions.QuoteId)] = Quote, [nameof(QuotePdfActions.RevisionNo)] = 2 });

        public ValueTask DisposeAsync() => Screen.DisposeAsync();

        private async Task<object> OnTheLineAsync(string name, object answer)
        {
            if (name == nameof(ICrmClient.SaveQuoteSettingsAsync))
            {
                await Line;
            }

            return answer;
        }

        private ApiResult<T> Answer<T>(object sent, T value)
        {
            Sent.Add(sent);
            return Refusal is { } refusal ? ApiResult<T>.Failed(refusal) : ApiResult<T>.Success(value);
        }
    }

    private sealed class Hands(List<string> files) : IFileDownloader
    {
        public Task DownloadAsync(string fileName, byte[] content, string contentType)
        {
            files.Add($"saved {fileName} {contentType}");
            return Task.CompletedTask;
        }

        public async Task OpenAsync(string contentType, Func<Task<ExcelFile?>> file)
        {
            if (await file() is { } found)
            {
                files.Add($"opened {found.FileName} {contentType}");
            }
        }
    }
}
