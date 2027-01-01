using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.IntegrationTests;

/// <summary>Who the screens take for signed in, out of the server's answer about the session. Pure.</summary>
public sealed class SignedInUserTests
{
    private static readonly CurrentUserResponse Somebody = new(Guid.NewGuid(), "biri", "Biri Kişi", ["Depo", "Satış"], ["Stock.View", "Movements.View"]);

    [Fact]
    public async Task The_answer_gives_the_names_the_roles_and_the_permissions()
    {
        var user = await AskedAsync(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Somebody) });

        Assert.True(user.Identity!.IsAuthenticated);
        Assert.Equal((Somebody.UserName, Somebody.Id.ToString()), (user.Identity.Name, user.FindFirst(ClaimTypes.NameIdentifier)!.Value));
        Assert.Equal(Somebody.FullName, user.FindFirst(UserClaims.FullName)!.Value);
        Assert.Equal((true, true, false), (user.IsInRole("Depo"), user.IsInRole("Satış"), user.IsInRole("Yönetici")));
        Assert.Equal((true, true, false), (user.HasPermission("Stock.View"), user.HasPermission("Movements.View"), user.HasPermission("Catalog.View")));
        Assert.Equal(7, user.Claims.Count());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task A_refused_question_leaves_nobody_signed_in(HttpStatusCode status)
    {
        var user = await AskedAsync(new HttpResponseMessage(status));

        Assert.False(user.Identity!.IsAuthenticated);
        Assert.Empty(user.Claims);
    }

    private static async Task<ClaimsPrincipal> AskedAsync(HttpResponseMessage answer)
    {
        using var http = new HttpClient(new Answering(answer)) { BaseAddress = new Uri("https://localhost") };
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.CookieAuthenticationStateProvider", throwOnError: true)!;
        return (await ((AuthenticationStateProvider)Activator.CreateInstance(type, http)!).GetAuthenticationStateAsync()).User;
    }

    private sealed class Answering(HttpResponseMessage answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer);
    }
}
