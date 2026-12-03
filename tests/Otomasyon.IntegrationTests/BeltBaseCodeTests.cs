using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class BeltBaseCodeTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_category_keeps_its_code_scheme()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var belt = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var standard = await admin.CreateCategoryAsync();
        var listed = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!;

        Assert.Equal(CodeScheme.Belt, belt.CodeScheme);
        Assert.Equal(CodeScheme.Standard, standard.CodeScheme);
        Assert.Equal(CodeScheme.Belt, listed.Single(c => c.Id == belt.Id).CodeScheme);
    }

    [Fact]
    public async Task An_unknown_code_scheme_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Kategori"), CatalogTestData.NewPrefix(), CodeScheme: (CodeScheme)7), Ct);

        await BranchTests.AssertValidationAsync(response, "codeScheme");
    }

    [Fact]
    public async Task The_code_scheme_changes_only_while_the_category_has_no_base_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var empty = await admin.CreateCategoryAsync();
        var used = await admin.CreateCategoryAsync();
        await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6004", used.Id));

        using var emptyChange = await admin.PutAsJsonAsync(
            $"/api/categories/{empty.Id}", new SaveCategoryRequest(empty.Name, empty.CodePrefix, CodeScheme: CodeScheme.Belt), Ct);
        using var usedChange = await admin.PutAsJsonAsync(
            $"/api/categories/{used.Id}", new SaveCategoryRequest(used.Name, used.CodePrefix, CodeScheme: CodeScheme.Belt), Ct);
        using var usedRename = await admin.PutAsJsonAsync(
            $"/api/categories/{used.Id}", new SaveCategoryRequest(used.Name + " 2", used.CodePrefix), Ct);

        Assert.Equal(HttpStatusCode.OK, emptyChange.StatusCode);
        await BranchTests.AssertValidationAsync(usedChange, "codeScheme");
        Assert.Equal(HttpStatusCode.OK, usedRename.StatusCode);
    }
}
