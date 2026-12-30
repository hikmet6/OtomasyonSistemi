using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Movements;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>Hareket Geçmişi, drawn: which filters it offers to whom.</summary>
public sealed class MovementHistoryScreenTests
{
    /// <summary>The box searches the cards and then reads the chosen one's form, which needs the right to see stock: without either it could only refuse.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task The_product_box_is_offered_to_who_may_choose_in_it(bool cards, bool stock, bool offered)
    {
        var (card, asked) = (Guid.NewGuid(), 0);
        var navigation = new TransferScreenTests.Navigation();
        navigation.NavigateTo(ReportTexts.MovementAddress(new MovementQuery(ProductId: card)));
        string[] permissions = [InventoryPermissions.MovementsView, .. cards ? [CatalogPermissions.ProductsView] : Array.Empty<string>(), .. stock ? [InventoryPermissions.StockView] : Array.Empty<string>()];
        await using var screen = ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton(Fake.Of<IReportsClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(IReportsClient.GetBranchesAsync) => ApiResult<IReadOnlyList<ReportBranchInfo>>.Success([]),
                nameof(IReportsClient.GetMovementUsersAsync) => ApiResult<IReadOnlyList<MovementUserInfo>>.Success([]),
                nameof(IReportsClient.GetMovementsAsync) when ((MovementQuery)args[0]!).ProductId == card => ApiResult<MovementList>.Success(new([], 0, false)),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) =>
            {
                asked++;
                return Task.FromResult<object>(ApiResult<ProductStockForm>.Success(new(card, "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], false, false)));
            }));
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
        });

        var html = await screen.HtmlAsync(await screen.ShowAsync<MovementHistoryPage>([]));

        // A link's product still narrows the list; who cannot see it in the box has it as a chip to drop.
        Assert.Equal((offered, offered ? 1 : 0, !offered),
            (screen.Parts<ProductPicker>().Count == 1, asked, html.Contains("Ürün süzgeci", StringComparison.Ordinal)));
    }
}
