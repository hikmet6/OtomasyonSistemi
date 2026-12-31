using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Pages;

namespace Otomasyon.IntegrationTests;

/// <summary>What the sign-in page says to a refusal of the server, through the web client's own reading of the answer.</summary>
public sealed class LoginScreenTests
{
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "Bu bağlantıdan çok fazla giriş denemesi yapıldı. Bir dakika sonra tekrar deneyin.")]
    [InlineData(HttpStatusCode.Locked, "Çok fazla hatalı deneme yapıldı. Bir süre sonra tekrar deneyin ya da yöneticinize başvurun.")]
    [InlineData(HttpStatusCode.Unauthorized, "Kullanıcı adı veya şifre hatalı.")]
    public async Task A_refused_sign_in_says_why(HttpStatusCode status, string said)
    {
        using var http = new HttpClient(new Answers(status)) { BaseAddress = new Uri("https://localhost") };
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.CookieAuthenticationStateProvider", throwOnError: true)!;
        var auth = (IAuthClient)Activator.CreateInstance(type, http)!;
        await using var page = ComponentRenderer.Create(services => services.AddSingleton(auth));
        var root = await page.ShowAsync<Login>([]);

        await page.TypeAsync("Kullanıcı adı", "biri");
        await page.TypeAsync("Şifre", "Bir-sifre-1");
        var form = page.Parts<EditForm>().Single();
        await page.RunAsync(() => form.OnValidSubmit.InvokeAsync(new EditContext(form.Model!)));

        Assert.Contains(said, await page.HtmlAsync(root), StringComparison.Ordinal);
    }

    private sealed class Answers(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }
}
