using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Pages;

namespace Otomasyon.IntegrationTests;

/// <summary>What the sign-in page says to a refusal of the server, through the web client's own reading of the answer.</summary>
public sealed class LoginScreenTests
{
    private const string Failed = "Giriş yapılamadı. Bağlantınızı kontrol edip tekrar deneyin.";
    private const string NotAllowed = "Bu cihazdan giriş yetkiniz yok. Yöneticinize başvurun.";

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "", "Bu bağlantıdan çok fazla giriş denemesi yapıldı. Bir dakika sonra tekrar deneyin.")]
    [InlineData(HttpStatusCode.Locked, "", "Çok fazla hatalı deneme yapıldı. Bir süre sonra tekrar deneyin ya da yöneticinize başvurun.")]
    [InlineData(HttpStatusCode.Unauthorized, "", "Kullanıcı adı veya şifre hatalı.")]
    [InlineData(HttpStatusCode.Forbidden, """{"status":403,"deviceStatus":"Revoked"}""", "Bu cihazın kaydı iptal edildi. Yöneticinize başvurun.")]
    [InlineData(HttpStatusCode.Forbidden, """{"status":403,"deviceStatus":"Approved"}""", Failed)]
    [InlineData(HttpStatusCode.Forbidden, """{"status":403}""", NotAllowed)]
    [InlineData(HttpStatusCode.Forbidden, "[]", NotAllowed)]
    [InlineData(HttpStatusCode.Forbidden, "<html>Misafir ağı</html>", NotAllowed)]
    [InlineData(HttpStatusCode.Forbidden, "", NotAllowed)]
    [InlineData(HttpStatusCode.InternalServerError, "", Failed)]
    public async Task A_refused_sign_in_says_why(HttpStatusCode status, string body, string said)
    {
        await using var page = Open(status, body);
        var root = await page.ShowAsync<Login>([]);

        await SignInAsync(page);

        Assert.Contains(said, await page.HtmlAsync(root), StringComparison.Ordinal);
    }

    /// <summary>The password was right, but nobody approved the device yet: a screen of its own, which says at the next try that it still waits.</summary>
    [Fact]
    public async Task A_device_that_waits_for_approval_says_so_and_what_to_do()
    {
        await using var page = Open(HttpStatusCode.Forbidden, """{"status":403,"deviceStatus":"Pending"}""");
        var root = await page.ShowAsync<Login>([]);

        await SignInAsync(page);
        var first = Regex.Replace(await page.HtmlAsync(root), @"\s+", " ");
        await page.ClickAsync("Onaylandı, tekrar dene");
        var second = await page.HtmlAsync(root);

        Assert.Contains(">Cihaz onay bekliyor<", first, StringComparison.Ordinal);
        Assert.Contains(
            "Bu cihaz ilk kez kullanılıyor ve yönetici onayı bekliyor. Yöneticiniz Cihazlar ekranından onayladıktan sonra tekrar giriş yapın.", first, StringComparison.Ordinal);
        Assert.Contains("Telefonda tarayıcı ve ana ekrana eklenen uygulama ayrı cihaz sayılır; her biri ayrıca onaylanır.", first, StringComparison.Ordinal);
        Assert.DoesNotContain("Cihaz henüz onaylanmadı.", first, StringComparison.Ordinal);
        Assert.Contains("Cihaz henüz onaylanmadı.", second, StringComparison.Ordinal);
    }

    /// <summary>The desktop app says them in a window of its own, without this page's own screen for a waiting device.</summary>
    [Fact]
    public void Every_outcome_but_success_has_a_sentence() =>
        Assert.Equal([LoginOutcome.Succeeded], Enum.GetValues<LoginOutcome>().Where(outcome => LoginTexts.ForOutcome(outcome) is null));

    private static ComponentRenderer Open(HttpStatusCode status, string body)
    {
        var http = new HttpClient(new Answers(status, body)) { BaseAddress = new Uri("https://localhost") };
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.CookieAuthenticationStateProvider", throwOnError: true)!;
        var auth = (IAuthClient)Activator.CreateInstance(type, http)!;
        return ComponentRenderer.Create(services => services.AddSingleton(auth));
    }

    private static async Task SignInAsync(ComponentRenderer page)
    {
        await page.TypeAsync("Kullanıcı adı", "biri");
        await page.TypeAsync("Şifre", "Bir-sifre-1");
        var form = page.Parts<EditForm>().Single();
        await page.RunAsync(() => form.OnValidSubmit.InvokeAsync(new EditContext(form.Model!)));
    }

    private sealed class Answers(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
