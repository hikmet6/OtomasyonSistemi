using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Tanımlar › Muhafaza Durumları: the list, its rules and its permissions (issue 10, owner ruling S2).</summary>
public sealed class StorageConditionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Url = "/api/stock/conditions";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_seven_seeded_conditions_are_listed_in_priority_order()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var conditions = await ListAsync(admin);
        var seeded = conditions.Where(c => SeedNames.Contains(c.Name)).ToList();

        Assert.Equal(SeedNames, seeded.Select(c => c.Name));
        Assert.Equal(conditions.OrderBy(c => c.Priority).ThenBy(c => c.IsUnspecified).Select(c => c.Id), conditions.Select(c => c.Id));
        Assert.True(seeded.Single(c => c.Name == "Belirtilmemiş").IsUnspecified);
    }

    [Fact]
    public async Task A_new_condition_is_added_renamed_and_made_inactive()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var created = await admin.PostAsync<StorageConditionInfo>(Url, new SaveStorageConditionRequest("Deneme", 7));
        using var update = await admin.PutAsJsonAsync($"{Url}/{created.Id}", new SaveStorageConditionRequest("Deneme 2", 8, IsActive: false), Ct);
        var listed = (await ListAsync(admin)).Single(c => c.Id == created.Id);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(("Deneme 2", 8, false, false), (listed.Name, listed.Priority, listed.IsActive, listed.IsDefault));
    }

    [Theory]
    [InlineData("açık")]
    [InlineData("AÇIK")]
    [InlineData(" Açık ")]
    public async Task A_name_is_unique_regardless_of_case_and_turkish_letters(string name)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync(Url, new SaveStorageConditionRequest(name, 3), Ct);

        await BranchTests.AssertValidationAsync(response, "name");
    }

    [Theory]
    [InlineData("", 3, "name")]
    [InlineData("Uzun", 0, "priority")]
    [InlineData("Uzun", 100, "priority")]
    public async Task Fields_are_checked(string name, int priority, string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync(Url, new SaveStorageConditionRequest(name, priority), Ct);

        await BranchTests.AssertValidationAsync(response, field);
    }

    [Fact]
    public async Task Making_another_condition_the_default_drops_the_old_default_and_it_can_be_given_back()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var before = await ListAsync(admin);
        var boxed = before.Single(c => c.IsDefault);
        var bagged = before.Single(c => c.Name == "Poşetli");

        using var make = await admin.PutAsJsonAsync($"{Url}/{bagged.Id}", new SaveStorageConditionRequest(bagged.Name, bagged.Priority, IsDefault: true), Ct);
        var during = await ListAsync(admin);
        using var back = await admin.PutAsJsonAsync($"{Url}/{boxed.Id}", new SaveStorageConditionRequest(boxed.Name, boxed.Priority, IsDefault: true), Ct);
        var after = await ListAsync(admin);

        Assert.Equal(HttpStatusCode.OK, make.StatusCode);
        Assert.Equal(bagged.Id, Assert.Single(during, c => c.IsDefault).Id);
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.Equal(boxed.Id, Assert.Single(after, c => c.IsDefault).Id);
    }

    [Fact]
    public async Task The_condition_that_loses_the_default_mark_records_who_took_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var me = (await admin.GetFromJsonAsync<Otomasyon.Modules.Identity.Contracts.CurrentUserResponse>("/api/auth/me", Ct))!;
        var before = await ListAsync(admin);
        var boxed = before.Single(c => c.IsDefault);
        var open = before.Single(c => c.Name == "Açık");
        var prior = await AuditAsync(boxed.Id);

        using var make = await admin.PutAsJsonAsync($"{Url}/{open.Id}", new SaveStorageConditionRequest(open.Name, open.Priority, IsDefault: true), Ct);
        var audit = await AuditAsync(boxed.Id);
        using var back = await admin.PutAsJsonAsync($"{Url}/{boxed.Id}", new SaveStorageConditionRequest(boxed.Name, boxed.Priority, IsDefault: true), Ct);

        Assert.Equal(HttpStatusCode.OK, make.StatusCode);
        Assert.Equal(me.Id, audit.UpdatedBy);
        Assert.True(audit.UpdatedAt > (prior.UpdatedAt ?? DateTimeOffset.MinValue), $"{prior.UpdatedAt} -> {audit.UpdatedAt}");
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.Equal(me.Id, (await AuditAsync(open.Id)).UpdatedBy);
    }

    private async Task<(Guid? UpdatedBy, DateTimeOffset? UpdatedAt)> AuditAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var condition = await scope.ServiceProvider.GetRequiredService<Otomasyon.Modules.Inventory.Persistence.InventoryDbContext>()
            .StorageConditions.AsNoTracking().SingleAsync(c => c.Id == id, Ct);
        return (condition.UpdatedBy, condition.UpdatedAt);
    }

    [Fact]
    public async Task The_default_cannot_lose_its_mark_or_be_made_inactive()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var boxed = (await ListAsync(admin)).Single(c => c.IsDefault);

        using var unmark = await admin.PutAsJsonAsync($"{Url}/{boxed.Id}", new SaveStorageConditionRequest(boxed.Name, boxed.Priority), Ct);
        using var deactivate = await admin.PutAsJsonAsync(
            $"{Url}/{boxed.Id}", new SaveStorageConditionRequest(boxed.Name, boxed.Priority, IsDefault: true, IsActive: false), Ct);

        await BranchTests.AssertValidationAsync(unmark, "isDefault");
        await BranchTests.AssertValidationAsync(deactivate, "isActive");
    }

    [Fact]
    public async Task Unspecified_can_be_renamed_and_reordered_but_not_made_inactive_or_default()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var unspecified = (await ListAsync(admin)).Single(c => c.IsUnspecified);

        using var deactivate = await admin.PutAsJsonAsync($"{Url}/{unspecified.Id}", new SaveStorageConditionRequest(unspecified.Name, 6, IsActive: false), Ct);
        using var makeDefault = await admin.PutAsJsonAsync($"{Url}/{unspecified.Id}", new SaveStorageConditionRequest(unspecified.Name, 6, IsDefault: true), Ct);
        using var rename = await admin.PutAsJsonAsync($"{Url}/{unspecified.Id}", new SaveStorageConditionRequest("Bilinmiyor", 9), Ct);
        using var back = await admin.PutAsJsonAsync($"{Url}/{unspecified.Id}", new SaveStorageConditionRequest(unspecified.Name, unspecified.Priority), Ct);

        await BranchTests.AssertValidationAsync(deactivate, "isActive");
        await BranchTests.AssertValidationAsync(makeDefault, "isDefault");
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        var renamed = (await rename.Content.ReadFromJsonAsync<StorageConditionInfo>(Ct))!;
        Assert.Equal(("Bilinmiyor", 9, true), (renamed.Name, renamed.Priority, renamed.IsUnspecified));
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
    }

    [Fact]
    public async Task A_new_inactive_default_is_refused_and_an_unknown_condition_is_not_found()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var inactiveDefault = await admin.PostAsJsonAsync(Url, new SaveStorageConditionRequest("Pasif varsayılan", 4, IsDefault: true, IsActive: false), Ct);
        using var unknown = await admin.PutAsJsonAsync($"{Url}/{Guid.NewGuid()}", new SaveStorageConditionRequest("Yok", 4), Ct);

        await BranchTests.AssertValidationAsync(inactiveDefault, "isActive");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task A_viewer_sees_the_list_but_cannot_change_it_and_others_cannot_see_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "durum.izleyen", InventoryPermissions.StockView);
        var (_, stranger) = await factory.SignedInWithAsync(admin, "durum.yabanci", InventoryPermissions.BinsView);
        var (_, manager) = await factory.SignedInWithAsync(admin, "durum.yonetici", InventoryPermissions.StockView, InventoryPermissions.StorageConditionsManage);

        using var viewerList = await viewer.GetAsync(Url, Ct);
        using var viewerAdd = await viewer.PostAsJsonAsync(Url, new SaveStorageConditionRequest("İzleyen ekledi", 5), Ct);
        using var strangerList = await stranger.GetAsync(Url, Ct);
        using var managerAdd = await manager.PostAsJsonAsync(Url, new SaveStorageConditionRequest("Yönetici ekledi", 5), Ct);

        Assert.Equal(HttpStatusCode.OK, viewerList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerAdd.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, strangerList.StatusCode);
        Assert.Equal(HttpStatusCode.Created, managerAdd.StatusCode);
    }

    private static readonly string[] SeedNames = ["Açık", "Açık Poşetli", "Kendi Poşet (Açık)", "Poşetli", "Kendi Poşet", "Kutulu", "Belirtilmemiş"];

    private static async Task<List<StorageConditionInfo>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<StorageConditionInfo>>(Url, Ct))!;
}
