using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The catalog's side of the opening stock import (issue 14, step 3): <see cref="IOpeningCards"/> finds a card by (Marka,
/// Tam kod), leaves it alone, plans a missing one without writing anything and opens it at the write.
/// </summary>
public sealed class OpeningCardsTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_card_that_exists_is_found_however_its_code_is_written_and_is_left_alone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6305 ZZ"));
        OpeningCardRequest request = new(setup.Brand.Name.ToUpperInvariant(), setup.Category.CodePrefix, "6305-zz", setup.Unit.Name);

        await using var scope = factory.Services.CreateAsyncScope();
        var cards = scope.ServiceProvider.GetRequiredService<IOpeningCards>();
        var plan = Assert.Single(await cards.PlanAsync([request], Ct));
        var opened = Assert.Single(await cards.OpenAsync([request], Ct));

        Assert.Null(plan.Problem);
        Assert.False(plan.IsNew);
        Assert.Equal((card.Id, 1m, setup.Unit.Id), (plan.Existing!.Id, plan.UnitFactor!.Value, plan.UnitId!.Value));
        Assert.Equal(card.Id, opened.ProductId);
        Assert.Equal(card.RowVersion, (await admin.CardAsync(card.Id)).RowVersion);
    }

    [Fact]
    public async Task Missing_cards_are_opened_once_each_with_their_own_internal_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        OpeningCardRequest[] requests =
        [
            new(setup.Brand.Name, setup.Category.Name, "6401 ZZ", setup.Unit.Name),
            new(setup.Brand.Name, setup.Category.Name, "6402", setup.Unit.Name),
            new(setup.Brand.Name, setup.Category.Name, "6401-ZZ", setup.Unit.Name),
        ];

        await using var scope = factory.Services.CreateAsyncScope();
        var cards = scope.ServiceProvider.GetRequiredService<IOpeningCards>();
        var plans = await cards.PlanAsync(requests, Ct);
        var opened = await cards.OpenAsync(requests, Ct);

        Assert.All(plans, p => Assert.True(p.IsNew, p.Problem));
        Assert.Equal(plans[0].CardKey, plans[2].CardKey);
        Assert.NotEqual(plans[0].CardKey, plans[1].CardKey);
        Assert.All(opened, o => Assert.Null(o.Problem));
        Assert.Equal(opened[0].ProductId, opened[2].ProductId);
        var first = await admin.CardAsync(opened[0].ProductId!.Value);
        var second = await admin.CardAsync(opened[1].ProductId!.Value);
        Assert.Matches(new Regex($"^{setup.Category.CodePrefix}-\\d{{6}}$"), first.InternalCode);
        Assert.Matches(new Regex($"^{setup.Category.CodePrefix}-\\d{{6}}$"), second.InternalCode);
        Assert.NotEqual(first.InternalCode, second.InternalCode);
        Assert.Equal(("6401 ZZ", "6401 ZZ", TrackingType.None, true), (first.Designation, first.Name, first.TrackingType, first.IsActive));
        Assert.Equal((setup.Category.Id, setup.Brand.Id, setup.Unit.Id), (first.CategoryId, first.BrandId, first.UnitId));
    }

    [Fact]
    public async Task In_a_belt_category_a_belt_code_written_another_way_is_the_same_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using (var load = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, load.StatusCode);
        }

        var setup = await admin.CreateSetupAsync();
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var card = await admin.CreateProductAsync(setup.ProductRequest("SPC5300") with { CategoryId = belts.Id });

        await using var scope = factory.Services.CreateAsyncScope();
        var plan = Assert.Single(await scope.ServiceProvider.GetRequiredService<IOpeningCards>().PlanAsync(
            [new(setup.Brand.Name, belts.CodePrefix, "SPC 5300 Lw", setup.Unit.Name)], Ct));

        Assert.Equal(card.Id, plan.Existing?.Id);
    }

    [Fact]
    public async Task An_unknown_category_or_unit_and_a_unit_the_card_does_not_use_are_problems_and_nothing_is_opened()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var other = await admin.CreateUnitAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6501"));
        OpeningCardRequest[] requests =
        [
            new(setup.Brand.Name, "Yok Böyle Kategori", "6502", setup.Unit.Name),
            new(setup.Brand.Name, setup.Category.Name, "6503", "Kova"),
            new(setup.Brand.Name, setup.Category.Name, "6501", other.Name),
        ];

        await using var scope = factory.Services.CreateAsyncScope();
        var cards = scope.ServiceProvider.GetRequiredService<IOpeningCards>();
        var plans = await cards.PlanAsync(requests, Ct);
        var opened = await cards.OpenAsync(requests, Ct);

        Assert.Equal((OpeningCardField.Category, OpeningCardField.Unit, OpeningCardField.Unit), (plans[0].Field, plans[1].Field, plans[2].Field));
        Assert.StartsWith("Kategori bulunamadı: 'Yok Böyle Kategori'", plans[0].Problem, StringComparison.Ordinal);
        Assert.StartsWith("Birim bulunamadı: 'Kova'", plans[1].Problem, StringComparison.Ordinal);
        Assert.Equal($"Kartın birimi {setup.Unit.Name}; dosyada {other.Name}.", plans[2].Problem);
        Assert.All(opened, o => Assert.Null(o.ProductId));
        var listed = (await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?brandId={setup.Brand.Id}", Ct))!;
        Assert.Equal([card.Id], listed.Select(p => p.Id));
    }

    [Fact]
    public async Task An_unknown_brand_is_planned_without_writing_anything_and_opened_by_the_write()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var brand = CatalogTestData.NewName("Açılış Marka");
        OpeningCardRequest[] requests =
        [
            new(brand, setup.Category.Name, "6601 2RS", setup.Unit.Name),
            new(brand.ToUpperInvariant(), setup.Category.Name, "6602 2RS", setup.Unit.Name),
        ];
        var before = await DatabaseSnapshot.TakeAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var cards = scope.ServiceProvider.GetRequiredService<IOpeningCards>();
        var plans = await cards.PlanAsync(requests, Ct);

        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.All(plans, p => Assert.True(p.IsNew, p.Problem));
        Assert.Equal([brand], cards.NewBrands);
        Assert.Equal(["6601", "6602"], plans.Select(p => p.NewBaseCode?.Code));
        Assert.All(plans, p => Assert.Equal(setup.Category.Id, p.NewBaseCode!.CategoryId));

        var opened = await cards.OpenAsync(requests, Ct);

        var created = (await admin.GetFromJsonAsync<List<BrandSummary>>("/api/brands", Ct))!.Single(b => b.Name == brand);
        Assert.All(opened, o => Assert.Null(o.Problem));
        Assert.Equal(created.Id, (await admin.CardAsync(opened[0].ProductId!.Value)).BrandId);
        Assert.Equal(created.Id, (await admin.CardAsync(opened[1].ProductId!.Value)).BrandId);
    }

    [Fact]
    public async Task The_base_code_comes_from_the_full_code_and_only_affixes_the_dictionary_lacks_are_undefined()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var category = bearings.Setup.Category.CodePrefix;
        var unit = bearings.Setup.Unit.Name;

        await using var scope = factory.Services.CreateAsyncScope();
        var plans = await scope.ServiceProvider.GetRequiredService<IOpeningCards>().PlanAsync(
            [new("ORS", category, "6004 ZZ C3", unit), new("ORS", category, "6004 ZZ G100 C3", unit), new("SKF", category, "6205 2RS HV7", unit)], Ct);

        Assert.All(plans, p => Assert.Null(p.Problem));
        Assert.Equal(("6004", "6004", "6205"), (plans[0].DerivedBaseCode, plans[1].DerivedBaseCode, plans[2].DerivedBaseCode));
        Assert.Empty(plans[0].UndefinedAffixes);
        Assert.Empty(plans[1].UndefinedAffixes);
        Assert.Equal(["HV7"], plans[2].UndefinedAffixes);
    }

    [Fact]
    public async Task After_the_opening_finishes_the_search_finds_the_new_cards()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var code = $"7{Random.Shared.Next(1000, 9999)} 2RS";

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var cards = scope.ServiceProvider.GetRequiredService<IOpeningCards>();
            var opened = Assert.Single(await cards.OpenAsync([new(setup.Brand.Name, setup.Category.Name, code, setup.Unit.Name)], Ct));
            await cards.FinishedAsync(Ct);

            var search = await admin.GetStringAsync($"/api/search?q={Uri.EscapeDataString(code)}", Ct);
            Assert.Contains(opened.ProductId!.Value.ToString(), search, StringComparison.Ordinal);
        }
    }
}
