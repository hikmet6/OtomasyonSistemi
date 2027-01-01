using System.Net;
using System.Net.Http.Json;
using System.Net.Mime;
using System.Text.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Client;

/// <summary>
/// What every typed API client of the web client shares: calls return an <see cref="ApiResult"/>
/// instead of throwing, with the API's Turkish messages when it sent them.
/// </summary>
internal sealed class ApiHttp(HttpClient http)
{
    public async Task<ApiResult<IReadOnlyList<T>>> GetListAsync<T>(string url)
    {
        try
        {
            using var response = await http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<IReadOnlyList<T>>.Failed(await FailureAsync(response));
            }

            var read = await ReadAsync<List<T>>(response);
            return read.Value is { } list ? ApiResult<IReadOnlyList<T>>.Success(list) : ApiResult<IReadOnlyList<T>>.Failed(read);
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult<IReadOnlyList<T>>.Failed(NoAnswer);
        }
    }

    /// <summary>
    /// A GET of one value. <paramref name="notFound"/> replaces the generic 404 message; a cancelled call throws
    /// <see cref="OperationCanceledException"/> so a search typed over can drop its answer.
    /// </summary>
    public async Task<ApiResult<T>> GetAsync<T>(string url, CancellationToken cancellationToken = default, string? notFound = null)
    {
        try
        {
            using var response = await http.GetAsync(url, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound && notFound is not null)
            {
                return ApiResult<T>.Failed([notFound]);
            }

            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<T>.Failed(await FailureAsync(response));
            }

            return await ReadAsync<T>(response, cancellationToken);
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult<T>.Failed(NoAnswer);
        }
    }

    public async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string url, object body)
    {
        try
        {
            using var response = await SendRequestAsync(method, url, body);
            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<T>.Failed(await FailureAsync(response));
            }

            return await ReadAsync<T>(response);
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult<T>.Failed(NoAnswer);
        }
    }

    public async Task<ApiResult> SendAsync(HttpMethod method, string url, object body)
    {
        try
        {
            using var response = await SendRequestAsync(method, url, body);
            return await DoneAsync(response);
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult.Failed(NoAnswer);
        }
    }

    /// <summary>A call without a body (a PUT that names everything in its address) answered with nothing to read.</summary>
    public async Task<ApiResult> SendAsync(HttpMethod method, string url)
    {
        try
        {
            using var response = await http.SendAsync(new HttpRequestMessage(method, url));
            return await DoneAsync(response);
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult.Failed(NoAnswer);
        }
    }

    public async Task<ApiResult> DeleteAsync(string url)
    {
        try
        {
            using var response = await http.DeleteAsync(url);
            return await DoneAsync(response);
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult.Failed(NoAnswer);
        }
    }

    /// <summary>A DELETE answered with what remains (a document without the deleted line).</summary>
    public async Task<ApiResult<T>> DeleteAsync<T>(string url)
    {
        try
        {
            using var response = await http.DeleteAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<T>.Failed(await FailureAsync(response));
            }

            return await ReadAsync<T>(response);
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult<T>.Failed(NoAnswer);
        }
    }

    /// <summary>A file the API answers with (GET, or POST of <paramref name="content"/>): its name from Content-Disposition and its bytes.</summary>
    public async Task<ApiResult<Otomasyon.Web.Ui.Excel.ExcelFile>> FileAsync(string url, HttpContent? content = null, string fallbackName = "dosya.xlsx")
    {
        try
        {
            using var response = content is null ? await http.GetAsync(url) : await http.PostAsync(url, content);
            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<Otomasyon.Web.Ui.Excel.ExcelFile>.Failed(await FailureAsync(response));
            }

            if (IsPage(response))
            {
                return ApiResult<Otomasyon.Web.Ui.Excel.ExcelFile>.Failed(Unreadable);
            }

            var disposition = response.Content.Headers.ContentDisposition;
            var name = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"') ?? fallbackName;
            return ApiResult<Otomasyon.Web.Ui.Excel.ExcelFile>.Success(new(name, await response.Content.ReadAsByteArrayAsync()));
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult<Otomasyon.Web.Ui.Excel.ExcelFile>.Failed(NoAnswer);
        }
    }

    /// <summary>A POST of <paramref name="content"/> (a file upload) answered with JSON.</summary>
    public async Task<ApiResult<T>> PostContentAsync<T>(string url, HttpContent content)
    {
        try
        {
            using var response = await http.PostAsync(url, content);
            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<T>.Failed(await FailureAsync(response));
            }

            return await ReadAsync<T>(response);
        }
        catch (Exception exception) when (IsConnectionLost(exception))
        {
            return ApiResult<T>.Failed(NoAnswer);
        }
    }

    private Task<HttpResponseMessage> SendRequestAsync(HttpMethod method, string url, object body) =>
        http.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, body.GetType()) });

    /// <summary>
    /// The value of a successful answer. One that is empty or cannot be read (the sign-in page of a guest network, perhaps in an encoding
    /// .NET does not know, which is an <see cref="InvalidOperationException"/>) is no answer of the API: what became of a write is as
    /// unknown as without one.
    /// </summary>
    private static async Task<ApiResult<T>> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken = default)
    {
        try
        {
            var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
            return value is null ? ApiResult<T>.Failed(Unreadable) : ApiResult<T>.Success(value);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return ApiResult<T>.Failed(Unreadable);
        }
    }

    /// <summary>What came of a call whose answer has nothing to read.</summary>
    private static async Task<ApiResult> DoneAsync(HttpResponseMessage response) =>
        !response.IsSuccessStatusCode ? ApiResult.Failed(await FailureAsync(response)) : IsPage(response) ? Unreadable : ApiResult.Ok;

    /// <summary>The API answers no call with a page: somebody else spoke for it, where no reading of JSON would notice.</summary>
    private static bool IsPage(HttpResponseMessage response) => response.Content.Headers.ContentType?.MediaType == MediaTypeNames.Text.Html;

    /// <summary>
    /// No answer came: the connection failed, or the client's timeout ran out (a phone on a weak network). Either is
    /// answered with <see cref="ConnectionError"/>, so the page and the idempotency key of its form survive and a resend
    /// is answered from what was written (review 11, N13). A call the caller cancelled still throws.
    /// </summary>
    private static bool IsConnectionLost(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException { InnerException: TimeoutException };

    private const string ConnectionError = "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.";

    private const string UnreadableAnswer = "Sunucudan okunabilir bir yanıt gelmedi.";

    /// <summary>The answer to a call that got none (<see cref="ApiResult.NoAnswer"/>): the server may have done the work.</summary>
    private static readonly ApiResult NoAnswer = new() { Errors = [ConnectionError], NoAnswer = true };

    /// <summary>
    /// The answer to a call that got one nobody can read: the outcome is as unknown, but the connection is not to blame. Loading the page
    /// anew brings the sign-in of the network that answered, and drops the key of the form; so what was saved is to be looked up first.
    /// </summary>
    private static readonly ApiResult Unreadable = new()
    {
        Errors = [$"{UnreadableAnswer} Sayfayı yenileyin; kayıt yapıyorduysanız önce kaydedilip kaydedilmediğine bakın."],
        WhatHappened = UnreadableAnswer,
        NoAnswer = true,
    };

    /// <summary>
    /// The API's Turkish messages when it sent them, otherwise a message for the status; with the fields they belong to
    /// and the <c>available</c> quantity of a refusal for lack of stock, with the <c>orders</c> that hold it (T2-03).
    /// </summary>
    private static async Task<ApiResult> FailureAsync(HttpResponseMessage response)
    {
        var failure = await ReadFailureAsync(response);
        return response.StatusCode == HttpStatusCode.Forbidden
            ? new ApiResult { Errors = failure.Errors, Fields = failure.Fields, Available = failure.Available, Orders = failure.Orders, Forbidden = true }
            : failure;
    }

    private static IReadOnlyList<AllocatedOrder> OrdersOf(JsonElement root) =>
        root.TryGetProperty("orders", out var orders) && orders.ValueKind == JsonValueKind.Array
            ? orders.Deserialize<List<AllocatedOrder>>(JsonSerializerOptions.Web) ?? []
            : [];

    private static async Task<ApiResult> ReadFailureAsync(HttpResponseMessage response)
    {
        JsonElement root;
        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return Unexplained(response.StatusCode);
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return Unexplained(response.StatusCode);
        }

        decimal? available = root.TryGetProperty("available", out var count) && count.ValueKind == JsonValueKind.Number ? count.GetDecimal() : null;

        // A 409 says why in its detail; a 403 the API explains (e.g. an administrator-only change) in its title.
        // The Excel endpoints (issue 13) answer a 409, a 413 and a 503 ("Sistem meşgul") with the reason in the title.
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden or HttpStatusCode.RequestEntityTooLarge
            or HttpStatusCode.ServiceUnavailable)
        {
            var member = response.StatusCode == HttpStatusCode.Conflict && root.TryGetProperty("detail", out _) ? "detail" : "title";
            if (root.TryGetProperty(member, out var detail) && detail.ValueKind == JsonValueKind.String && detail.GetString() is { Length: > 0 } text)
            {
                var fields = root.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String && field.GetString() is { Length: > 0 } name
                    ? new Dictionary<string, IReadOnlyList<string>> { [name] = [text] }
                    : new Dictionary<string, IReadOnlyList<string>>();
                return new ApiResult { Errors = [text], Fields = fields, Available = available, Orders = OrdersOf(root) };
            }
        }

        if (response.StatusCode == HttpStatusCode.BadRequest
            && root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
        {
            var fields = errors.EnumerateObject().ToDictionary(
                field => field.Name,
                field => (IReadOnlyList<string>)[.. field.Value.EnumerateArray().Select(message => message.GetString()).OfType<string>()]);
            var messages = fields.Values.SelectMany(list => list).ToList();
            if (messages.Count > 0)
            {
                return new ApiResult { Errors = messages, Fields = fields, Available = available };
            }
        }

        return Unexplained(response.StatusCode);
    }

    /// <summary>
    /// A failure the API said nothing of its own about. A 5xx may come after the work was written (the server failed while it
    /// read the answer back, or a gateway lost it), so its outcome is as unknown as that of a call without an answer (E-12).
    /// </summary>
    private static ApiResult Unexplained(HttpStatusCode status) => new() { Errors = [StatusMessage(status)], NoAnswer = (int)status >= 500 };

    private static string StatusMessage(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.",
        HttpStatusCode.Forbidden => "Bu işlem için yetkiniz yok.",
        HttpStatusCode.NotFound => "Kayıt bulunamadı.",
        HttpStatusCode.Conflict => "Kayıt siz düzenlerken değişti; yeniden açın.",
        >= HttpStatusCode.InternalServerError => "Sunucuda bir sorun oldu; tekrar deneyin.",
        _ => "İşlem tamamlanamadı. Tekrar deneyin.",
    };
}
