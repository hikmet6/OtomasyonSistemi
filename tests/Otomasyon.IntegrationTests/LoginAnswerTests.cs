using System.Net;
using System.Net.Http.Json;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The meaning of the server's answer to a sign-in, for a host that reads more out of it than the browser does; the answers themselves
/// are in <see cref="LoginScreenTests"/>. Pure.
/// </summary>
public sealed class LoginAnswerTests
{
    /// <summary>The desktop app takes the token of a waiting computer out of the very answer that refuses it: neither reader may use it up for the other.</summary>
    [Fact]
    public async Task What_the_answer_carries_is_still_there_before_and_after()
    {
        using var answer = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"deviceStatus":"Pending","carried":"x"}""") };

        Assert.Equal(LoginOutcome.DevicePending, await LoginAnswer.OutcomeAsync(answer));
        Assert.Equal("x", (await answer.Content.ReadFromJsonAsync<Refusal>(TestContext.Current.CancellationToken))!.Carried);
        Assert.Equal(LoginOutcome.DevicePending, await LoginAnswer.OutcomeAsync(answer));
    }

    private sealed record Refusal(string Carried);
}
