using Otomasyon.Desktop.Pages;
using Otomasyon.Desktop.Tests.Tabs;
using Otomasyon.IntegrationTests;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>A tab with one of the four stock forms, when it is closed: what was filled in and not saved goes only after a question.</summary>
public sealed class UnsavedFormTabTests
{
    public static TheoryData<StockForm> Forms => [.. Enum.GetValues<StockForm>()];

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task An_untouched_form_lets_its_tab_go(StockForm form)
    {
        var shop = new StockFormShop(form);
        await using var screen = At(shop);

        await GoesAsync(screen, await ShowAsync(screen, shop));
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_filled_one_asks(StockForm form)
    {
        var shop = new StockFormShop(form);
        await using var screen = At(shop);
        var page = await ShowAsync(screen, shop);
        await shop.FillAsync(screen, Filled.Product);

        foreach (var (reply, leaves) in new[] { (StockFormShop.Stay, false), (StockFormShop.Leave, true) })
        {
            bool? mayLeave = null;
            var asking = screen.RunAsync(async () => mayLeave = await page.MayLeaveAsync());
            Assert.Null(mayLeave);
            await screen.ClickAsync(reply);
            await asking.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(leaves, mayLeave);
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_saved_one_lets_its_tab_go(StockForm form)
    {
        var shop = new StockFormShop(form);
        // The order would take the place of its form: this tab refuses it, so that the saved form itself is asked.
        await using var screen = At(shop);
        var page = await ShowAsync(screen, shop, follows: false);
        await shop.FillAndSaveAsync(screen);

        await GoesAsync(screen, page);
    }

    private static ComponentRenderer At(StockFormShop shop) => PageStage.At(shop.Address, StockFormShop.Permissions, shop.AddTo);

    private static async Task<Desktop.Core.Tabs.ITabPage> ShowAsync(ComponentRenderer screen, StockFormShop shop, bool follows = true)
    {
        var frame = new StageFrame(shop.Address) { OnFollow = _ => follows };
        await screen.ShowAsync<TabRoot>(new()
        {
            [nameof(TabRoot.Frame)] = frame,
            [nameof(TabRoot.Failed)] = (Action<Exception>)(exception => Assert.Fail(exception.ToString())),
            [nameof(TabRoot.Drawn)] = () => { },
        });
        return frame.Page!;
    }

    private static async Task GoesAsync(ComponentRenderer screen, Desktop.Core.Tabs.ITabPage page)
    {
        bool? mayLeave = null;
        var asking = screen.RunAsync(async () => mayLeave = await page.MayLeaveAsync());
        Assert.True(mayLeave);
        await asking;
        Assert.Empty(screen.Buttons(StockFormShop.Leave));
    }
}
