using System.Net.Http.Json;
using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Contact persons and activities through the API.</summary>
internal static class CrmTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string Contacts(Guid party) => $"/api/crm/parties/{party}/contacts";

    public static string Activities(Guid party) => $"/api/crm/parties/{party}/activities";

    public static SaveContactRequest Person(string name = "Ali Veli") =>
        new(name, "Satın alma", "0532 000 00 00", "0216 000 00 00", "ali@ornek.com.tr", "Öğleden sonra arayın", IdempotencyKey: StockOperationTestData.NewKey());

    public static SaveActivityRequest Call(string text = "Fiyat soruldu", Guid? contact = null, int minutesAgo = 0) =>
        new(ActivityKind.Phone, DateTimeOffset.UtcNow.AddMinutes(-minutesAgo), text, contact, IdempotencyKey: StockOperationTestData.NewKey());

    public static Task<ContactInfo> CreateContactAsync(this HttpClient client, Guid party, SaveContactRequest? request = null) =>
        client.PostAsync<ContactInfo>(Contacts(party), request ?? Person());

    public static Task<ActivityInfo> CreateActivityAsync(this HttpClient client, Guid party, SaveActivityRequest? request = null) =>
        client.PostAsync<ActivityInfo>(Activities(party), request ?? Call());

    /// <summary>Deletes the record as it was read under <paramref name="version"/>.</summary>
    public static async Task<HttpResponseMessage> DeleteActivityAsync(this HttpClient client, Guid party, Guid activity, byte[]? version)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Activities(party)}/{activity}") { Content = JsonContent.Create(new DeleteActivityRequest(version)) };
        return await client.SendAsync(request, Ct);
    }

    public static async Task<List<ContactInfo>> ContactsAsync(this HttpClient client, Guid party) =>
        (await client.GetFromJsonAsync<List<ContactInfo>>(Contacts(party), Ct))!;

    public static async Task<ActivityPage> ActivitiesAsync(this HttpClient client, Guid party, string query = "") =>
        (await client.GetFromJsonAsync<ActivityPage>(Activities(party) + query, Ct))!;
}
