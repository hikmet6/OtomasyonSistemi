using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
            return response.IsSuccessStatusCode
                ? ApiResult<IReadOnlyList<T>>.Success(await response.Content.ReadFromJsonAsync<List<T>>() ?? [])
                : ApiResult<IReadOnlyList<T>>.Failed(await ErrorsAsync(response));
        }
        catch (HttpRequestException)
        {
            return ApiResult<IReadOnlyList<T>>.Failed([ConnectionError]);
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
                return ApiResult<T>.Failed(await ErrorsAsync(response));
            }

            var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
            return value is null ? ApiResult<T>.Failed([ConnectionError]) : ApiResult<T>.Success(value);
        }
        catch (HttpRequestException)
        {
            return ApiResult<T>.Failed([ConnectionError]);
        }
    }

    public async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string url, object body)
    {
        try
        {
            using var response = await SendRequestAsync(method, url, body);
            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<T>.Failed(await ErrorsAsync(response));
            }

            var value = await response.Content.ReadFromJsonAsync<T>();
            return value is null ? ApiResult<T>.Failed([ConnectionError]) : ApiResult<T>.Success(value);
        }
        catch (HttpRequestException)
        {
            return ApiResult<T>.Failed([ConnectionError]);
        }
    }

    public async Task<ApiResult> SendAsync(HttpMethod method, string url, object body)
    {
        try
        {
            using var response = await SendRequestAsync(method, url, body);
            return response.IsSuccessStatusCode ? ApiResult.Ok : ApiResult.Failed(await ErrorsAsync(response));
        }
        catch (HttpRequestException)
        {
            return ApiResult.Failed([ConnectionError]);
        }
    }

    public async Task<ApiResult> DeleteAsync(string url)
    {
        try
        {
            using var response = await http.DeleteAsync(url);
            return response.IsSuccessStatusCode ? ApiResult.Ok : ApiResult.Failed(await ErrorsAsync(response));
        }
        catch (HttpRequestException)
        {
            return ApiResult.Failed([ConnectionError]);
        }
    }

    private Task<HttpResponseMessage> SendRequestAsync(HttpMethod method, string url, object body) =>
        http.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, body.GetType()) });

    private const string ConnectionError = "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.";

    /// <summary>The API's Turkish validation messages when it sent them, otherwise a message for the status.</summary>
    private static async Task<List<string>> ErrorsAsync(HttpResponseMessage response)
    {
        // A 409 says why in its detail; a 403 the API explains (e.g. an administrator-only change) in its title.
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
        {
            try
            {
                var member = response.StatusCode == HttpStatusCode.Conflict ? "detail" : "title";
                using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
                if (document.RootElement.TryGetProperty(member, out var detail) && detail.GetString() is { Length: > 0 } text)
                {
                    return [text];
                }
            }
            catch (JsonException)
            {
                // Fall through to the generic message.
            }
        }

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            try
            {
                using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
                if (document.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                {
                    var messages = errors.EnumerateObject()
                        .SelectMany(field => field.Value.EnumerateArray())
                        .Select(message => message.GetString())
                        .OfType<string>()
                        .ToList();
                    if (messages.Count > 0)
                    {
                        return messages;
                    }
                }
            }
            catch (JsonException)
            {
                // Fall through to the generic message.
            }
        }

        return [response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.",
            HttpStatusCode.Forbidden => "Bu işlem için yetkiniz yok.",
            HttpStatusCode.NotFound => "Kayıt bulunamadı.",
            HttpStatusCode.Conflict => "Kayıt siz düzenlerken değişti; yeniden açın.",
            _ => "İşlem tamamlanamadı. Tekrar deneyin.",
        }];
    }
}
