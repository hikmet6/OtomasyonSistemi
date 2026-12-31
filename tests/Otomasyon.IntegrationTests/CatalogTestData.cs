using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Creates catalog records through the API for the catalog tests; every name and prefix is unique so tests do not collide.</summary>
internal static class CatalogTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A code prefix no other test has used: a T and five letters or digits, the longest a prefix may be.</summary>
    public static string NewPrefix() => "T" + RandomNumberGenerator.GetString("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", 5);

    public static string NewName(string stem) => $"{stem} {Guid.NewGuid():N}";

    public static async Task<T> PostAsync<T>(this HttpClient client, string url, object body)
    {
        using var response = await client.PostAsJsonAsync(url, body, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    public static Task<UnitSummary> CreateUnitAsync(this HttpClient client, string? name = null) =>
        client.PostAsync<UnitSummary>("/api/units", new SaveUnitRequest(name ?? NewName("Birim"), "ad"));

    public static Task<BrandSummary> CreateBrandAsync(this HttpClient client, string? name = null) =>
        client.PostAsync<BrandSummary>("/api/brands", new SaveBrandRequest(name ?? NewName("Marka")));

    public static Task<CategorySummary> CreateCategoryAsync(
        this HttpClient client, string? prefix = null, IReadOnlyList<SaveAttributeRequest>? attributes = null, Guid? parentId = null,
        CodeScheme scheme = CodeScheme.Standard) =>
        client.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(NewName("Kategori"), prefix ?? NewPrefix(), parentId, Attributes: attributes, CodeScheme: scheme));

    public static Task<BranchInfo> CreateBranchAsync(this HttpClient client) =>
        client.PostAsync<BranchInfo>("/api/branches", new CreateBranchRequest("L" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Lokasyon", BranchType.Warehouse));

    public static Task<PartySummary> CreatePartyAsync(this HttpClient client, bool isSupplier) =>
        client.PostAsync<PartySummary>("/api/parties", new SavePartyRequest(NewName("Cari"), PartyKind.Company, IsSupplier: isSupplier, IsCustomer: !isSupplier));

    /// <summary>A belt profile code no other test has used and no standard profile has: Q and five hex digits.</summary>
    public static string NewProfileCode() => "Q" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();

    public static Task<BeltProfileSummary> CreateBeltProfileAsync(this HttpClient client, SaveBeltProfileRequest request) =>
        client.PostAsync<BeltProfileSummary>("/api/belt-profiles", request);

    /// <summary>A category, brand and unit to hang products on.</summary>
    public static async Task<Setup> CreateSetupAsync(this HttpClient client, string? prefix = null) =>
        new(await client.CreateCategoryAsync(prefix), await client.CreateBrandAsync(), await client.CreateUnitAsync());

    public static SaveProductRequest ProductRequest(this Setup setup, string designation, string? name = null) =>
        new(setup.Category.Id, null, setup.Brand.Id, designation, name, setup.Unit.Id);

    public static Task<ProductSummary> CreateProductAsync(this HttpClient client, SaveProductRequest request) =>
        client.PostAsync<ProductSummary>("/api/products", request);

    internal sealed record Setup(CategorySummary Category, BrandSummary Brand, UnitSummary Unit);
}
