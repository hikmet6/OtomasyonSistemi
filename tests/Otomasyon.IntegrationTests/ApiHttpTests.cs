using System.Net;
using System.Reflection;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The web client's calls answer a lost connection with a message instead of throwing, so a page and its idempotency key
/// survive and the form can be sent again under the same key (review 11 platform, N13). Pure; the client is internal to
/// the WebAssembly project (whose <c>Program</c> would clash with the API's), so it is reached by reflection.
/// </summary>
public sealed class ApiHttpTests
{
    private const string ConnectionError = "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.";
    private const string Unreadable = "Sunucudan okunabilir bir yanıt gelmedi. Sayfayı yenileyin; kayıt yapıyorduysanız önce kaydedilip kaydedilmediğine bakın.";

    private static readonly Type ApiHttp = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.ApiHttp", throwOnError: true)!;

    [Fact]
    public async Task A_call_that_times_out_answers_that_the_server_could_not_be_reached()
    {
        var api = Create(new HttpClient(new Waiting()) { BaseAddress = new Uri("http://localhost/"), Timeout = TimeSpan.FromMilliseconds(50) });

        var typed = await CallAsync(api, "SendAsync", [typeof(string)], HttpMethod.Post, "stock/sale", new { });
        var plain = await CallAsync(api, "SendAsync", [], HttpMethod.Post, "stock/sale", new { });
        var deleted = await CallAsync(api, "DeleteAsync", [], "bins/1");
        var list = await CallAsync(api, "GetListAsync", [typeof(string)], "bins");
        var one = await CallAsync(api, "GetAsync", [typeof(string)], "bins/1", CancellationToken.None, null);

        Assert.All([typed, plain, deleted, list, one], result => Assert.Equal((ConnectionError, true), (result.ErrorText, result.NoAnswer)));
    }

    /// <summary>
    /// The server may have written before it failed, and a gateway speaks for a server it did not hear (E-12): the outcome is
    /// unknown, and the message does not blame the user's connection. A 503 the API explains wrote nothing.
    /// </summary>
    [Theory]
    [InlineData(500, """{"title":"An error occurred while processing your request.","status":500}""", true, "Sunucuda bir sorun oldu; tekrar deneyin.")]
    [InlineData(500, "", true, "Sunucuda bir sorun oldu; tekrar deneyin.")]
    [InlineData(502, "<html>Bad Gateway</html>", true, "Sunucuda bir sorun oldu; tekrar deneyin.")]
    [InlineData(503, "", true, "Sunucuda bir sorun oldu; tekrar deneyin.")]
    [InlineData(503, """{"status":503}""", true, "Sunucuda bir sorun oldu; tekrar deneyin.")]
    [InlineData(503, """{"title":"Sistem meşgul.","status":503}""", false, "Sistem meşgul.")]
    [InlineData(504, "", true, "Sunucuda bir sorun oldu; tekrar deneyin.")]
    [InlineData(400, "", false, "İşlem tamamlanamadı. Tekrar deneyin.")]
    [InlineData(404, "", false, "Kayıt bulunamadı.")]
    [InlineData(409, """{"detail":"Mal yetmiyor.","status":409}""", false, "Mal yetmiyor.")]
    [InlineData(200, "null", true, Unreadable)]
    [InlineData(200, "", true, Unreadable)]
    [InlineData(200, "<html>Misafir ağı</html>", true, Unreadable)]
    [InlineData(200, """{"id":1}""", true, Unreadable)]
    public async Task An_answer_that_does_not_say_what_was_written_leaves_the_outcome_unknown(int status, string body, bool unknown, string message)
    {
        var result = await AnsweredAsync((HttpStatusCode)status, body);

        Assert.Equal((false, unknown, message), (result.Succeeded, result.NoAnswer, result.ErrorText));
    }

    /// <summary>
    /// A page in the place of the answer (the sign-in of a guest network) says neither that a write was done nor that it was not, and is
    /// no file either. The answer of a write that has nothing to read stays a success.
    /// </summary>
    [Fact]
    public async Task A_page_in_the_place_of_the_answer_is_no_answer_for_any_kind_of_call()
    {
        var api = Create(new HttpClient(new Answering(HttpStatusCode.OK, "<html>Misafir ağı</html>", "text/html")) { BaseAddress = new Uri("http://localhost/") });
        foreach (var result in await EveryKindAsync(api))
        {
            Assert.Equal((false, true, Unreadable), (result.Succeeded, result.NoAnswer, result.ErrorText));
        }

        var done = Create(new HttpClient(new Answering(HttpStatusCode.NoContent, string.Empty)) { BaseAddress = new Uri("http://localhost/") });
        Assert.True((await CallAsync(done, "SendAsync", [], HttpMethod.Post, "stock/sale", new { })).Succeeded);
        Assert.True((await CallAsync(done, "SendAsync", [], HttpMethod.Put, "favorites/1")).Succeeded);
        Assert.True((await CallAsync(done, "DeleteAsync", [], "bins/1")).Succeeded);
    }

    /// <summary>
    /// A page in an encoding .NET does not know threw out of the call, and the screen with it. For a call that reads nothing it is the page
    /// that counts, whatever its encoding.
    /// </summary>
    [Theory]
    [InlineData("windows-1254")]
    [InlineData("nonsense")]
    public async Task An_answer_in_an_unknown_encoding_is_no_answer_for_any_kind_of_call(string charset)
    {
        var api = Create(new HttpClient(new Answering(HttpStatusCode.OK, "<html>Misafir ağı</html>", "text/html", charset)) { BaseAddress = new Uri("http://localhost/") });

        Assert.All(await EveryKindAsync(api), result => Assert.Equal((false, true, Unreadable), (result.Succeeded, result.NoAnswer, result.ErrorText)));
    }

    /// <summary>A screen that keeps what was sent tells itself how to send it again; the advice to load the page anew would end that.</summary>
    [Fact]
    public async Task What_happened_is_said_without_the_advice_where_a_page_gives_its_own()
    {
        var unreadable = await AnsweredAsync(HttpStatusCode.OK, "<html>Misafir ağı</html>");
        var refused = await AnsweredAsync(HttpStatusCode.Conflict, """{"detail":"Mal yetmiyor.","status":409}""");

        Assert.Equal("Sunucudan okunabilir bir yanıt gelmedi.", unreadable.WhatHappened);
        Assert.Equal("Sunucudan okunabilir bir yanıt gelmedi.", ApiResult.Failed(unreadable).WhatHappened);
        Assert.Equal("Sunucudan okunabilir bir yanıt gelmedi.", ApiResult<int>.Failed(unreadable).WhatHappened);
        Assert.Equal("Mal yetmiyor.", refused.WhatHappened);
    }

    private static async Task<IReadOnlyList<ApiResult>> EveryKindAsync(object api) =>
    [
        await CallAsync(api, "GetListAsync", [typeof(string)], "bins"),
        await CallAsync(api, "GetAsync", [typeof(string)], "bins/1", CancellationToken.None, null),
        await CallAsync(api, "SendAsync", [typeof(string)], HttpMethod.Post, "stock/sale", new { }),
        await CallAsync(api, "SendAsync", [], HttpMethod.Post, "stock/sale", new { }),
        await CallAsync(api, "SendAsync", [], HttpMethod.Put, "favorites/1"),
        await CallAsync(api, "DeleteAsync", [], "bins/1"),
        await CallAsync(api, "DeleteAsync", [typeof(string)], "receipts/1/lines/1"),
        await CallAsync(api, "FileAsync", [], "quotes/1/pdf", null, "teklif.pdf"),
        await CallAsync(api, "PostContentAsync", [typeof(string)], "excel/imports/cards", new StringContent(string.Empty)),
    ];

    /// <summary>What a page is told when the server answers a write so; the screen tests use it too.</summary>
    internal static Task<ApiResult> AnsweredAsync(HttpStatusCode status, string body) => CallAsync(
        Create(new HttpClient(new Answering(status, body)) { BaseAddress = new Uri("http://localhost/") }), "SendAsync", [typeof(string)], HttpMethod.Post, "picking/1/pick", new { });

    [Fact]
    public async Task A_read_the_caller_cancels_still_throws_so_a_search_typed_over_drops_its_answer()
    {
        var api = Create(new HttpClient(new Waiting()) { BaseAddress = new Uri("http://localhost/") });
        using var cancel = new CancellationTokenSource();
        var call = CallAsync(api, "GetAsync", [typeof(string)], "search", cancel.Token, null);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact]
    public async Task A_refusal_because_of_orders_names_them()
    {
        const string body = """{"status":409,"detail":"tahsisli","field":"lines[0].quantity","available":2,"orders":[{"id":"6f9619ff-8b86-d011-b42d-00c04fc964ff","code":"MS-000001","quantity":5}]}""";
        var api = Create(new HttpClient(new Answering(HttpStatusCode.Conflict, body)) { BaseAddress = new Uri("http://localhost/") });

        var result = await CallAsync(api, "SendAsync", [typeof(string)], HttpMethod.Post, "stock/sale", new { });

        Assert.Equal((2m, "tahsisli"), (result.Available, result.ErrorText));
        Assert.Equal(("MS-000001", 5m), (Assert.Single(result.Orders).Code, result.Orders[0].Quantity));
    }

    private static object Create(HttpClient http) => Activator.CreateInstance(ApiHttp, http)!;

    private static async Task<ApiResult> CallAsync(object api, string name, Type[] typeArguments, params object?[] arguments)
    {
        var method = ApiHttp.GetMethods().Single(m =>
            m.Name == name && m.GetParameters().Length == arguments.Length && m.GetGenericArguments().Length == typeArguments.Length);
        if (typeArguments.Length > 0)
        {
            method = method.MakeGenericMethod(typeArguments);
        }

        var task = (Task)method.Invoke(api, arguments)!;
        await task;
        return (ApiResult)task.GetType().GetProperty("Result")!.GetValue(task)!;
    }

    private sealed class Answering(HttpStatusCode status, string body, string mediaType = "text/plain", string? charset = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StringContent(body, System.Text.Encoding.UTF8, mediaType);
            content.Headers.ContentType!.CharSet = charset ?? content.Headers.ContentType.CharSet;
            return Task.FromResult(new HttpResponseMessage(status) { Content = content });
        }
    }

    private sealed class Waiting : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
