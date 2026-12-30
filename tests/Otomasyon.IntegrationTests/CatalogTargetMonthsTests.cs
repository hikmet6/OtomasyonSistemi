using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Catalog;

namespace Otomasyon.IntegrationTests;

/// <summary>T2-12, R7: how many months of sales a category keeps in stock is its own number, or the one of the nearest category above it, or three.</summary>
public sealed partial class CatalogTargetMonthsTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_category_has_no_target_of_its_own()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var category = await admin.CreateCategoryAsync();

        Assert.Null(category.TargetMonths);
        Assert.Null((await ListedAsync(admin, category.Id)).TargetMonths);
    }

    [Fact]
    public void Target_months_takes_the_nearest_ancestor_and_three_when_none()
    {
        var (root, middle, leaf, zero, lone, orphan) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Dictionary<Guid, (Guid?, int?)> tree = new()
        {
            [root] = (null, 6), [middle] = (root, null), [leaf] = (middle, null), [zero] = (root, 0), [lone] = (null, null), [orphan] = (Guid.NewGuid(), null),
        };

        Assert.Equal([6, 6, 6, 0, 3, 3], new[] { root, middle, leaf, zero, lone, orphan }.Select(c => CategoryTargetMonths.Of(c, tree)));
        Assert.Equal(3, CategoryTargetMonths.Of(Guid.NewGuid(), tree));

        tree[middle] = (root, 2);
        Assert.Equal(2, CategoryTargetMonths.Of(leaf, tree));
        Assert.Equal((2, (int?)null), (CategoryTargetMonths.Nearest(leaf, tree), CategoryTargetMonths.Nearest(lone, tree)));
    }

    /// <summary>The writer refuses such a tree, but a report must not hang on one.</summary>
    [Fact]
    public async Task Target_months_ends_on_a_circular_tree()
    {
        var (self, first, second, below) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Dictionary<Guid, (Guid?, int?)> tree = new()
        {
            [self] = (self, null), [first] = (second, null), [second] = (first, null), [below] = (first, null),
        };

        // On a thread of its own, so that an endless walk fails this test instead of the run.
        var read = await Task.Run(() => new[] { self, first, below }.Select(c => CategoryTargetMonths.Of(c, tree)).ToList(), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal([3, 3, 3], read);

        tree[second] = (first, 5);
        Assert.Equal(5, await Task.Run(() => CategoryTargetMonths.Of(below, tree), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    [Fact]
    public async Task Target_months_zero_is_kept_and_minus_one_and_121_are_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var none = await admin.PostAsync<CategorySummary>("/api/categories", Request(0));
        var most = await admin.PostAsync<CategorySummary>("/api/categories", Request(120));
        using var below = await admin.PostAsJsonAsync("/api/categories", Request(-1), Ct);
        using var above = await admin.PostAsJsonAsync("/api/categories", Request(121), Ct);

        Assert.Equal((0, 120), (none.TargetMonths, most.TargetMonths));
        Assert.Equal(0, (await ListedAsync(admin, none.Id)).TargetMonths);
        Assert.Contains("Hedef ay 0 ile 120 arasında olmalı.", WebUtility.HtmlDecode(Regex.Unescape(await below.Content.ReadAsStringAsync(Ct))), StringComparison.Ordinal);
        await BranchTests.AssertValidationAsync(below, "targetMonths");
        await BranchTests.AssertValidationAsync(above, "targetMonths");

        static SaveCategoryRequest Request(int months) => new(CatalogTestData.NewName("Ay"), CatalogTestData.NewPrefix(), TargetMonths: months);
    }

    [Fact]
    public async Task Clearing_the_target_months_inherits_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var parent = await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Üst"), CatalogTestData.NewPrefix(), TargetMonths: 6));
        var child = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Alt"), CatalogTestData.NewPrefix(), parent.Id, TargetMonths: 2));
        Assert.Equal(2, await TargetAsync());

        using var cleared = await admin.PutAsJsonAsync($"/api/categories/{child.Id}", new SaveCategoryRequest(child.Name, child.CodePrefix, parent.Id), Ct);

        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Null((await ListedAsync(admin, child.Id)).TargetMonths);
        Assert.Equal(6, await TargetAsync());

        async Task<int> TargetAsync() =>
            CategoryTargetMonths.Of(child.Id, (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.ToDictionary(c => c.Id, c => (c.ParentId, c.TargetMonths)));
    }

    [Fact]
    public async Task The_category_file_holds_the_own_target_and_nothing_for_an_inherited_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var parent = await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Üst"), CatalogTestData.NewPrefix(), TargetMonths: 6));
        var child = await admin.CreateCategoryAsync(parentId: parent.Id);

        var rows = ExcelTestData.ReadSheet(await admin.GetByteArrayAsync("/api/excel/exports/kategoriler", Ct));

        var target = Array.IndexOf(rows[0], "Hedef ay");
        Assert.Equal("6", rows.Single(r => r[1] == parent.CodePrefix)[target]);
        Assert.True(string.IsNullOrEmpty(rows.Single(r => r[1] == child.CodePrefix)[target]));
    }

    [Fact]
    public async Task The_migration_empties_the_stored_threes_and_down_brings_them_back()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        List<Guid> ids = [];
        foreach (int? months in new int?[] { 6, 3, null, 0 })
        {
            ids.Add((await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Ay"), CatalogTestData.NewPrefix(), TargetMonths: months))).Id);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var migrator = db.GetService<IMigrator>();
        var migrations = db.Database.GetMigrations().ToList();
        var own = migrations.FindIndex(m => m.EndsWith("_MakeCategoryTargetMonthsOptional", StringComparison.Ordinal));

        Assert.Equal([6, 3, null, 0], await StoredAsync());
        List<int?> down;
        bool nullable;
        int defaults;
        try
        {
            await migrator.MigrateAsync(migrations[own - 1], Ct);
            down = await StoredAsync();
            nullable = await db.Database.SqlQuery<bool>($"SELECT is_nullable AS Value FROM sys.columns WHERE object_id = OBJECT_ID('catalog.Categories') AND name = 'TargetMonths'").SingleAsync(Ct);
            defaults = await db.Database.SqlQuery<int>(
                $"SELECT COUNT(*) AS Value FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID('catalog.Categories') AND COL_NAME(parent_object_id, parent_column_id) = 'TargetMonths'").SingleAsync(Ct);
        }
        finally
        {
            await migrator.MigrateAsync(cancellationToken: Ct);
        }

        Assert.Equal([6, 3, 3, 0], down);
        Assert.Equal((false, 0), (nullable, defaults)); // as it was before: required, without a default
        Assert.Equal([6, null, null, 0], await StoredAsync());

        async Task<List<int?>> StoredAsync()
        {
            List<int?> stored = [];
            foreach (var id in ids)
            {
                stored.Add(await db.Database.SqlQuery<int?>($"SELECT TargetMonths AS Value FROM catalog.Categories WHERE Id = {id}").SingleAsync(Ct));
            }

            return stored;
        }
    }

    [Fact]
    public async Task The_category_list_says_whether_the_target_is_inherited()
    {
        // The inherited three is a choice made above, not the default.
        var (six, three) = (Category("A", 6), Category("C", 3));
        CategorySummary[] categories = [six, Category("A1", null, six.Id), Category("A2", 0, six.Id), Category("B", null), three, Category("C1", null, three.Id)];
        await using var screen = Screen(categories, []);

        var html = await screen.HtmlAsync(await screen.ShowAsync<CategoriesPage>([]));

        Assert.Equal(["6", "6 (devralınan)", "0", "3 (varsayılan)", "3", "3 (devralınan)"], TargetCell().Matches(html).Select(m => m.Groups["text"].Value.Trim()));
    }

    [Fact]
    public async Task The_form_says_what_an_empty_target_becomes_and_follows_the_chosen_parent()
    {
        var (six, two) = (Category("A", 6), Category("B", 2));
        var child = Category("A1", 4, six.Id);
        List<SaveCategoryRequest> saved = [];
        await using var screen = Screen([six, two, child], saved);
        var root = await OpenAsync(screen, child, [six, two, child]);
        Assert.Contains(Help(6), await screen.HtmlAsync(root), StringComparison.Ordinal);

        await screen.RunAsync(() => screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Üst kategori").ValueChanged.InvokeAsync(two.Id));
        Assert.Contains(Help(2), await screen.HtmlAsync(root), StringComparison.Ordinal);
        await screen.RunAsync(() => screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Üst kategori").ValueChanged.InvokeAsync(null));

        // A top category has nothing above it to take a number from.
        var top = await screen.HtmlAsync(root);
        Assert.Contains("Boş bırakılırsa 3 kullanılır. 0: stok tutulmaz.", top, StringComparison.Ordinal);
        Assert.DoesNotContain("üst kategoriden alınır", top, StringComparison.Ordinal);

        await screen.TypeAsync("Hedef ay", string.Empty);
        await screen.ClickAsync("Kaydet");
        Assert.Null(Assert.Single(saved).TargetMonths);

        static string Help(int months) => $"Boş bırakılırsa üst kategoriden alınır (şu an {months}). 0: stok tutulmaz.";
    }

    /// <summary>An empty box now means "from above", so a text nobody could read, or half a month, must not be saved as one.</summary>
    [Theory]
    [InlineData("4x", TypedNumber.NotAWholeNumberMessage)]
    [InlineData("2,5", TypedNumber.NotAWholeNumberMessage)]
    [InlineData("121", "Hedef ay 0 ile 120 arasında olmalı.")]
    [InlineData("-1", "Hedef ay 0 ile 120 arasında olmalı.")]
    public async Task The_form_keeps_a_target_it_cannot_use_and_says_why(string typed, string message)
    {
        var category = Category("A", 6);
        List<SaveCategoryRequest> saved = [];
        await using var screen = Screen([category], saved);
        var root = await OpenAsync(screen, category, [category]);

        await screen.TypeAsync("Hedef ay", typed);
        await screen.ClickAsync("Kaydet");
        Assert.Empty(saved);
        Assert.Contains(message, await screen.HtmlAsync(root), StringComparison.Ordinal);

        await screen.TypeAsync("Hedef ay", "0");
        await screen.ClickAsync("Kaydet");
        Assert.Equal(0, Assert.Single(saved).TargetMonths);
    }

    private static async Task<CategorySummary> ListedAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Single(c => c.Id == id);

    private static CategorySummary Category(string name, int? months, Guid? parentId = null) =>
        new(Guid.NewGuid(), parentId, name, "K" + name, false, months, EquivalenceMode.Automatic, []);

    /// <summary>The screens over these categories; a save is written down and refused, so the form stays open.</summary>
    private static ComponentRenderer Screen(IReadOnlyList<CategorySummary> categories, List<SaveCategoryRequest> saved)
    {
        return ComponentRenderer.CreateFor([CatalogPermissions.ProductsView], services =>
        {
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(System.Reflection.DispatchProxy.Create<IFileDownloader, FieldMessageTests.NoCalls>());
            services.AddSingleton(Fake.Of<ICatalogClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(ICatalogClient.GetCategoriesAsync) => ApiResult<IReadOnlyList<CategorySummary>>.Success(categories),
                nameof(ICatalogClient.SearchBaseCodesAsync) => ApiResult<IReadOnlyList<BaseCodeSummary>>.Success([]),
                nameof(ICatalogClient.UpdateCategoryAsync) => Save((SaveCategoryRequest)args[1]!),
                _ => throw new NotSupportedException(name),
            })));
        });

        object Save(SaveCategoryRequest request)
        {
            saved.Add(request);
            return ApiResult<CategorySummary>.Failed(["Kaydedilemedi."]);
        }
    }

    private static async Task<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent> OpenAsync(ComponentRenderer screen, CategorySummary category, IReadOnlyList<CategorySummary> categories)
    {
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<CategoryFormDialog>(
            "Kategori", new DialogParameters { [nameof(CategoryFormDialog.Category)] = category, [nameof(CategoryFormDialog.Categories)] = categories }));
        return root;
    }

    [GeneratedRegex("data-label=\"Hedef ay\"[^>]*>(?<text>[^<]*)<")]
    private static partial Regex TargetCell();
}
