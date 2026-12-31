using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Two administrators step down at the same moment, each by a request of their own. Each sees the other one still there, so
/// without an order between the two nobody would be left who can manage the system.
/// </summary>
public sealed class LastAdministratorRaceTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Second = "ikinci.yonetici";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task One_active_administrator_always_stays()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var second = await TestUsers.CreateAsync(admin, Second, []);
        var first = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!.Single(u => u.UserName == OtomasyonApiFactory.AdminUserName);
        var role = first.Roles.Single().Id;
        await SqlAsync($"INSERT INTO [identity].AspNetUserRoles (UserId, RoleId) VALUES ('{second.Id}', '{role}')");

        Func<HttpClient, Guid, Task<HttpResponseMessage>> withoutRole =
            (client, id) => client.PutAsJsonAsync($"/api/users/{id}/roles", new SetUserRolesRequest([]), Ct);
        Func<HttpClient, Guid, Task<HttpResponseMessage>> passive =
            (client, id) => client.PutAsJsonAsync($"/api/users/{id}/status", new SetUserStatusRequest(false), Ct);
        (Func<HttpClient, Guid, Task<HttpResponseMessage>> One, Func<HttpClient, Guid, Task<HttpResponseMessage>> Other)[] pairs =
            [(withoutRole, withoutRole), (passive, passive), (withoutRole, passive), (passive, withoutRole)];

        for (var round = 0; round < 12; round++)
        {
            // A user made passive is signed out, so both sign in again.
            using var one = await factory.SignedInAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);
            using var other = await factory.SignedInAsync(Second, TestUsers.Password);
            var (ofOne, ofOther) = pairs[round % pairs.Length];

            var answers = await Task.WhenAll(ofOne(one, first.Id), ofOther(other, second.Id));

            var refused = Assert.Single(answers, a => !a.IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("Son aktif yönetici", (await refused.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(Ct)).ToString(), StringComparison.Ordinal);
            Assert.Equal(1, await SqlAsync(
                $"SELECT COUNT(*) FROM [identity].AspNetUserRoles m JOIN [identity].AspNetUsers u ON u.Id = m.UserId WHERE m.RoleId = '{role}' AND u.IsActive = 1"));

            await SqlAsync($"""
                UPDATE [identity].AspNetUsers SET IsActive = 1 WHERE Id IN ('{first.Id}', '{second.Id}');
                DELETE FROM [identity].AspNetUserRoles WHERE UserId IN ('{first.Id}', '{second.Id}');
                INSERT INTO [identity].AspNetUserRoles (UserId, RoleId) VALUES ('{first.Id}', '{role}'), ('{second.Id}', '{role}');
                """);
        }
    }

    private async Task<int> SqlAsync(string sql)
    {
        await using var connection = new SqlConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon"));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct) is int count ? count : 0;
    }
}
