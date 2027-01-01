using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Firma Bilgileri (ADR 0033): the administrator writes the company's data and logo, whoever is signed in reads them.</summary>
public sealed class CompanyTests
{
    private const string Url = "/api/company";
    private const string LogoUrl = "/api/company/logo";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The setting gives the name of the first start only: whatever it says later, and an update adds what an old database lacks.</summary>
    [Fact]
    public async Task A_restart_never_overwrites_the_name()
    {
        await using var factory = new OtomasyonApiFactory();
        using var admin = await factory.SignedInAsAdministratorAsync();
        var saved = await SaveAsync(admin, new("Örnek Rulman", Phone: "0212 000 00 00"));

        factory.Services.GetRequiredService<IConfiguration>()["Organization:CompanyName"] = "Ayardaki Ad";
        await factory.Services.InitializeOrganizationModuleAsync(Ct);
        Assert.Equal(saved, await ReadAsync(admin));

        await ExecuteAsync(factory, "DELETE FROM [org].[CompanyProfiles]");
        await factory.Services.InitializeOrganizationModuleAsync(Ct);

        var after = await ReadAsync(admin);
        Assert.Equal(("Örnek Rulman", null), (after.Name, after.Phone));
        Assert.NotNull(after.RowVersion);
    }

    [Fact]
    public async Task The_data_is_saved_as_a_whole_and_every_signed_in_user_reads_it()
    {
        await using var factory = new OtomasyonApiFactory();
        using var admin = await factory.SignedInAsAdministratorAsync();
        var saved = await SaveAsync(admin, new(
            " Örnek Rulman ", " Sanayi Mah.\n1. Sokak ", "0212 000 00 00", "satis@ornek.com", "www.ornek.com", "Merkez", "1234567890"));
        using var other = (await factory.SignedInWithAsync(admin, "firma.gorur", OrganizationPermissions.BranchesManage)).Client;

        Assert.Equal(("Örnek Rulman", "Sanayi Mah.\n1. Sokak", "0212 000 00 00"), (saved.Name, saved.Address, saved.Phone));
        Assert.Equal(("satis@ornek.com", "www.ornek.com", "Merkez", "1234567890", null), (saved.Email, saved.Website, saved.TaxOffice, saved.TaxNumber, saved.Logo));
        Assert.Equal(saved, await ReadAsync(other));

        using var refused = await other.PutAsJsonAsync(Url, new SaveCompanyRequest("Başka"), Ct);
        using var logo = await other.PutAsJsonAsync(LogoUrl, new SaveCompanyLogoRequest(Pictures.Png(10, 10)), Ct);
        using var removal = await other.DeleteAsync($"{LogoUrl}/abc", Ct);
        Assert.Equal([HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden], [refused.StatusCode, logo.StatusCode, removal.StatusCode]);

        var shorter = await SaveAsync(admin, new("Örnek", " "));
        Assert.Equal(("Örnek", null, null), (shorter.Name, shorter.Address, shorter.TaxNumber));
        using var wrong = await admin.PutAsJsonAsync(Url, new SaveCompanyRequest("Örnek", Email: "satis"), Ct);
        await AssertFieldAsync(wrong, "email");
    }

    [Fact]
    public async Task Nobody_reads_it_without_signing_in()
    {
        await using var factory = new OtomasyonApiFactory();
        using var admin = await factory.SignedInAsAdministratorAsync();
        var logo = await PutLogoAsync(admin, Pictures.Png(10, 10));
        using var visitor = factory.CreateClient();

        using var data = await visitor.GetAsync(Url, Ct);
        using var picture = await visitor.GetAsync($"{LogoUrl}/{logo.Hash}", Ct);
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized], [data.StatusCode, picture.StatusCode]);
    }

    /// <summary>The picture may do nothing in the browser: its own type, no guessing, no script, and an address that never means another picture.</summary>
    [Fact]
    public async Task The_logo_is_served_by_its_hash_and_replaced_and_removed()
    {
        await using var factory = new OtomasyonApiFactory();
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (png, jpeg) = (Pictures.Png(600, 200), Pictures.Jpeg(300, 100));
        var before = await ReadAsync(admin);

        var first = await PutLogoAsync(admin, png);
        using (var answer = await admin.GetAsync($"{LogoUrl}/{first.Hash}", Ct))
        {
            Assert.Equal(png, await answer.Content.ReadAsByteArrayAsync(Ct));
            Assert.Equal("image/png", answer.Content.Headers.ContentType?.ToString());
            Assert.Equal(["nosniff"], answer.Headers.GetValues("X-Content-Type-Options"));
            Assert.Equal(["default-src 'none'; sandbox; frame-ancestors 'none'"], answer.Headers.GetValues("Content-Security-Policy"));
            Assert.Equal((true, TimeSpan.FromDays(365)), (answer.Headers.CacheControl!.Private, answer.Headers.CacheControl.MaxAge));
            Assert.False(answer.Headers.Contains("Set-Cookie")); // what a browser may keep holds no session
        }

        using (var data = await admin.GetAsync(Url, Ct))
        {
            Assert.True(data.Headers.CacheControl!.NoStore);
            Assert.Contains(data.Headers.GetValues("Set-Cookie"), c => c.StartsWith("otomasyon.oturum=", StringComparison.Ordinal));
        }

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(png)), first.Hash);
        Assert.Equal(before with { Logo = first }, await ReadAsync(admin));

        var second = await PutLogoAsync(admin, jpeg, first.Hash);
        using var old = await admin.GetAsync($"{LogoUrl}/{first.Hash}", Ct);
        Assert.Equal((HttpStatusCode.NotFound, "image/jpeg"), (old.StatusCode, second.ContentType));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var profile = await scope.ServiceProvider.GetRequiredService<ICompanyProfile>().GetAsync(Ct);
            Assert.Equal((before.Name, "image/jpeg", second.Hash), (profile.Name, profile.Logo!.ContentType, profile.Logo.Hash));
            Assert.Equal(jpeg, profile.Logo.Content);
        }

        for (var i = 0; i < 2; i++)
        {
            using var removed = await admin.DeleteAsync($"{LogoUrl}/{second.Hash}", Ct);
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }

        Assert.Equal(before, await ReadAsync(admin));
        using var gone = await admin.GetAsync($"{LogoUrl}/{second.Hash}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    /// <summary>A window that is open since before another logo was saved neither replaces nor removes what it never showed.</summary>
    [Fact]
    public async Task Only_the_logo_that_was_seen_is_replaced_or_removed()
    {
        await using var factory = new OtomasyonApiFactory();
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (png, jpeg) = (Pictures.Png(10, 10), Pictures.Jpeg(30, 10));
        var seen = await PutLogoAsync(admin, png);
        var standing = await PutLogoAsync(admin, jpeg, seen.Hash);
        Assert.Equal(standing, await PutLogoAsync(admin, jpeg, seen.Hash)); // sent again after a lost answer

        using var fromNone = await admin.PutAsJsonAsync(LogoUrl, new SaveCompanyLogoRequest(png), Ct);
        using var fromOld = await admin.PutAsJsonAsync(LogoUrl, new SaveCompanyLogoRequest(png, seen.Hash), Ct);
        using var removal = await admin.DeleteAsync($"{LogoUrl}/{seen.Hash}", Ct);

        Assert.Equal([HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict], [fromNone.StatusCode, fromOld.StatusCode, removal.StatusCode]);
        Assert.Equal(standing, (await ReadAsync(admin)).Logo);
    }

    /// <summary>An answer a browser keeps outlives the session: only an address that names its bytes may have one.</summary>
    [Fact]
    public async Task Only_the_logo_may_be_kept_by_a_browser()
    {
        await using var factory = new OtomasyonApiFactory();

        var kept = factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ResponseCacheAttribute>() is not null).Select(e => e.RoutePattern.RawText);

        Assert.Equal(["/api/company/logo/{hash}"], kept.Distinct());
    }

    [Fact]
    public async Task A_logo_that_is_none_changes_nothing()
    {
        await using var factory = new OtomasyonApiFactory();
        using var admin = await factory.SignedInAsAdministratorAsync();
        var logo = await PutLogoAsync(admin, Pictures.Png(10, 10));

        foreach (var content in new byte[]?[] { null, "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), Pictures.Png(3001, 1), [.. Pictures.Png(1, 1), .. new byte[CompanyLimits.LogoBytes]] })
        {
            using var refused = await admin.PutAsJsonAsync(LogoUrl, new SaveCompanyLogoRequest(content), Ct);
            await AssertFieldAsync(refused, "logo");
        }

        Assert.Equal(logo, (await ReadAsync(admin)).Logo);
    }

    private static async Task<CompanyDetails> ReadAsync(HttpClient client) => (await client.GetFromJsonAsync<CompanyDetails>(Url, Ct))!;

    private static async Task<CompanyDetails> SaveAsync(HttpClient client, SaveCompanyRequest request)
    {
        using var answer = await client.PutAsJsonAsync(Url, request, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<CompanyDetails>(Ct))!;
    }

    private static async Task<CompanyLogoInfo> PutLogoAsync(HttpClient client, byte[] content, string? seen = null)
    {
        using var answer = await client.PutAsJsonAsync(LogoUrl, new SaveCompanyLogoRequest(content, seen), Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<CompanyLogoInfo>(Ct))!;
    }

    private static async Task AssertFieldAsync(HttpResponseMessage answer, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Equal([field], (await answer.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>(Ct))!.Errors.Keys);
    }

    private static async Task ExecuteAsync(OtomasyonApiFactory factory, string sql)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Ct);
    }
}
