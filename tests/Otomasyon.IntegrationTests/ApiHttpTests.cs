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

        Assert.All([typed, plain, deleted, list, one], result => Assert.Equal([ConnectionError], result.Errors));
    }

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

    private sealed class Answering(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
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
