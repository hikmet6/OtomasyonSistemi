using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The Excel permissions (issue 13, step 13; issue 14 adds the opening stock key, issue 15 the two report keys): fifteen keys, Import only for the administrator, Export for the branch manager
/// too; every template and every export refuses a user without its key and a key granted only on the phone.
/// </summary>
public sealed class ExcelPermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly (string Template, string Import)[] Templates =
    [
        ("urun-kartlari", CatalogPermissions.ProductsImport),
        ("min-maks", CatalogPermissions.ProductsImport),
        ("ana-kodlar", CatalogPermissions.ProductsImport),
        ("kayis-profilleri", CatalogPermissions.DefinitionsImport),
        ("ek-kod-sozlugu", CatalogPermissions.EquivalenceImport),
        ("sinif-iliskileri", CatalogPermissions.EquivalenceImport),
        ("ana-kod-esleri", CatalogPermissions.EquivalenceImport),
        ("kart-istisnalari", CatalogPermissions.EquivalenceExceptionsImport),
        ("esdeger-gruplari", CatalogPermissions.EquivalenceExceptionsImport),
        ("cariler", PartiesPermissions.PartiesImport),
        ("raflar", InventoryPermissions.BinsImport),
        ("acilis-stogu", InventoryPermissions.OpeningStockImport),
    ];

    /// <summary>The menu's list (review 14, I1): the keys this class checks are the keys that open the "Excel" group.</summary>
    private static readonly IReadOnlyList<string> ImportKeys = Otomasyon.Web.Ui.Layout.ExcelMenu.ImportKeys;

    private static readonly string[] ExportKeys =
    [
        CatalogPermissions.ProductsExport, CatalogPermissions.DefinitionsExport, CatalogPermissions.EquivalenceExport,
        CatalogPermissions.EquivalenceExceptionsExport, PartiesPermissions.PartiesExport, InventoryPermissions.BinsExport,
        InventoryPermissions.MovementsExport, InventoryPermissions.StockExport, CrmPermissions.QuotesExport,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_fifteen_keys_are_defined_once_import_for_nobody_and_export_for_the_branch_manager()
    {
        var definitions = factory.Services.GetServices<PermissionDefinition>().ToList();

        foreach (var key in ImportKeys.Concat(ExportKeys))
        {
            var definition = Assert.Single(definitions, d => d.Key == key);
            Assert.Equal(3, key.Split('.').Length);
            Assert.Equal(ImportKeys.Contains(key) ? [] : [StartingRoles.BranchManager], definition.DefaultRoles ?? []);
        }
    }

    [Fact]
    public async Task Every_templates_import_key_opens_the_excel_menu_and_the_menu_names_no_other()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var templateKeys = scope.ServiceProvider.GetServices<Otomasyon.Infrastructure.Excel.IImportTemplate>().Select(t => t.ImportPermission).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(templateKeys.Order(StringComparer.Ordinal), ImportKeys.Order(StringComparer.Ordinal));
        Assert.Equal(Templates.Select(t => t.Import).ToHashSet(StringComparer.Ordinal).Order(StringComparer.Ordinal), ImportKeys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(StartingRoles.Administrator, true, true)]
    [InlineData(StartingRoles.BranchManager, false, true)]
    [InlineData(StartingRoles.Sales, false, false)]
    [InlineData(StartingRoles.Warehouse, false, false)]
    public async Task The_starting_roles_hold_the_excel_keys_on_every_channel(string roleName, bool import, bool export)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = Assert.Single((await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!, r => r.Name == roleName);

        foreach (var key in ImportKeys)
        {
            Assert.True(import == role.Permissions.Any(g => g.Key == key && g.Channels == Channels.All), $"{roleName} {key}");
        }

        foreach (var key in ExportKeys)
        {
            Assert.True(export == role.Permissions.Any(g => g.Key == key && g.Channels == Channels.All), $"{roleName} {key}");
        }
    }

    [Fact]
    public async Task Every_template_refuses_without_its_key_and_with_a_key_granted_only_on_the_phone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var (_, nobody) = await factory.SignedInWithAsync(admin, "excel-izinsiz");
        var (phoneUser, phone) = await factory.SignedInWithAsync(admin, "excel-telefon");
        using var grant = await admin.PutAsJsonAsync($"/api/users/{phoneUser.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
             .. ImportKeys.Concat(ExportKeys).Select(key => new UserPermissionGrant(key, Channels.Phone, UserPermissionEffect.Grant))]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        var file = ExcelTestData.Xlsx(["Kod"], ["X"]);

        foreach (var (template, _) in Templates)
        {
            var query = template == "ana-kodlar" ? $"?categoryId={category.Id}" : string.Empty;
            foreach (var client in new[] { nobody, phone })
            {
                using var blank = await client.GetAsync($"/api/excel/templates/{template}/file{query}", Ct);
                using var upload = ExcelTestData.Upload(file);
                using var import = await client.PostAsync($"/api/excel/imports/{template}{query}", upload, Ct);
                Assert.True(blank.StatusCode == HttpStatusCode.Forbidden, $"{template} file: {blank.StatusCode}");
                Assert.True(import.StatusCode == HttpStatusCode.Forbidden, $"{template} import: {import.StatusCode}");
            }

            using var phoneRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/excel/templates/{template}/file{query}");
            phoneRequest.Headers.Add(HeaderRequestChannel.Header, nameof(Channels.Phone));
            using var fromPhone = await phone.SendAsync(phoneRequest, Ct);
            Assert.True(fromPhone.StatusCode == HttpStatusCode.OK, $"{template} from the phone: {fromPhone.StatusCode}");
        }

        Assert.Empty((await nobody.GetFromJsonAsync<List<SharedKernel.Excel.ImportTemplateInfo>>("/api/excel/templates", Ct))!);
        Assert.Empty((await phone.GetFromJsonAsync<List<SharedKernel.Excel.ImportTemplateInfo>>("/api/excel/templates", Ct))!);
    }

    [Fact]
    public async Task Every_template_opens_with_its_own_import_key_alone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var file = ExcelTestData.Xlsx(["Kod"], ["X"]);

        foreach (var (template, key) in Templates)
        {
            var (_, client) = await factory.SignedInWithAsync(admin, $"excel-yalniz-{template}", key);
            var query = template == "ana-kodlar" ? $"?categoryId={category.Id}" : string.Empty;
            using var blank = await client.GetAsync($"/api/excel/templates/{template}/file{query}", Ct);
            using var upload = ExcelTestData.Upload(file);
            using var import = await client.PostAsync($"/api/excel/imports/{template}{query}", upload, Ct);
            var listed = (await client.GetFromJsonAsync<List<SharedKernel.Excel.ImportTemplateInfo>>("/api/excel/templates", Ct))!;

            Assert.True(blank.StatusCode == HttpStatusCode.OK, $"{template} file with {key}: {blank.StatusCode}");
            Assert.True(import.StatusCode != HttpStatusCode.Forbidden, $"{template} import with {key}: {import.StatusCode}");
            Assert.Contains(listed, t => t.Key == template);
        }
    }

    [Fact]
    public async Task Every_export_refuses_a_key_granted_only_on_the_phone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (phoneUser, phone) = await factory.SignedInWithAsync(admin, "disa-telefon");
        using var grant = await admin.PutAsJsonAsync($"/api/users/{phoneUser.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
             .. ExcelExportTests.Sources.SelectMany(s => new[] { s.Export, s.View }).Distinct()
                 .Select(key => new UserPermissionGrant(key, Channels.Phone, UserPermissionEffect.Grant))]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);

        foreach (var (key, _, _) in ExcelExportTests.Sources)
        {
            using var computer = await phone.GetAsync($"/api/excel/exports/{key}", Ct);
            Assert.True(computer.StatusCode == HttpStatusCode.Forbidden, $"{key}: {computer.StatusCode}");
        }

        using var phoneRequest = new HttpRequestMessage(HttpMethod.Get, "/api/excel/exports/markalar");
        phoneRequest.Headers.Add(HeaderRequestChannel.Header, nameof(Channels.Phone));
        using var fromPhone = await phone.SendAsync(phoneRequest, Ct);
        Assert.Equal(HttpStatusCode.OK, fromPhone.StatusCode);
    }
}
