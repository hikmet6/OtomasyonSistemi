using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Bins;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, A-3: the millimetres of the label page are read as every other number. "99,1" was 991 there: the boxes held a
/// <c>double</c> and read it with the invariant culture.
/// </summary>
public sealed class LabelSizeTests
{
    [Theory]
    [InlineData("99,1")]
    [InlineData("99.1")]
    [InlineData("99.100")]
    public async Task A_size_is_read_with_a_comma_or_a_dot_and_kept(string typed)
    {
        await using var page = await OpenAsync();

        await page.Screen.TypeAsync("Genişlik (mm)", typed);

        Assert.Equal(99.1, page.Browser.Saved!.RollWidthMm);
        Assert.Contains("width: 99.1mm; height: 30mm", await page.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>A-1: nothing is printed or kept while a size cannot be read, and an emptied one is no size either.</summary>
    [Fact]
    public async Task Nothing_is_printed_or_kept_with_a_size_nobody_can_read()
    {
        await using var page = await OpenAsync();
        await page.Screen.TypeAsync("Genişlik (mm)", "50 mm");

        Assert.Null(page.Browser.Saved);
        var html = await page.HtmlAsync();
        Assert.Contains(TypedNumber.NotANumberMessage, html, StringComparison.Ordinal);
        Assert.Contains("value=\"50 mm\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("label-page\"", html, StringComparison.Ordinal);
        Assert.True(page.Screen.Button("Yazdır").Disabled);

        await page.Screen.TypeAsync("Genişlik (mm)", string.Empty);
        html = await page.HtmlAsync();
        Assert.DoesNotContain(TypedNumber.NotANumberMessage, html, StringComparison.Ordinal);
        Assert.Contains("Rulo etiket en az 15 mm", html, StringComparison.Ordinal);
        Assert.True(page.Screen.Button("Yazdır").Disabled);

        await page.Screen.TypeAsync("Genişlik (mm)", "50");
        await page.Screen.ClickAsync("Yazdır");
        Assert.Equal((50, 1), (page.Browser.Saved!.RollWidthMm, page.Browser.Printed));
    }

    /// <summary>
    /// S-2: the boxes of a mode or of the custom paper go with it, and what nobody could read in them blocks nothing any more;
    /// the size they stood for stays as it was kept, never 0. What only changes beside a box leaves it blocking.
    /// </summary>
    [Fact]
    public async Task An_unreadable_size_goes_with_its_box()
    {
        await using var page = await OpenAsync();
        await page.Screen.TypeAsync("Yükseklik (mm)", "40");
        await page.Screen.TypeAsync("Genişlik (mm)", "50 mm");
        await page.Screen.RunAsync(() => page.Screen.Parts<MudSwitch<bool>>()[0].ValueChanged.InvokeAsync(true));
        Assert.True(page.Screen.Button("Yazdır").Disabled);
        Assert.False(page.Browser.Saved!.DrawFrame);

        await ModeAsync(LabelPrintMode.Sheet);
        await ReadableAsync();
        Assert.Equal((LabelPrintMode.Sheet, 50, 40, true), (page.Browser.Saved!.Mode, page.Browser.Saved.RollWidthMm, page.Browser.Saved.RollHeightMm, page.Browser.Saved.DrawFrame));

        await PaperAsync(LabelPrintSettings.CustomKey);
        await page.Screen.TypeAsync("Etiket genişliği", "x");
        Assert.True(page.Screen.Button("Yazdır").Disabled);
        await PaperAsync(LabelSheets.DefaultKey);
        await ReadableAsync();
        Assert.Equal((LabelSheets.DefaultKey, 63.5), (page.Browser.Saved!.SheetKey, page.Browser.Saved.CustomWidthMm));

        async Task ReadableAsync()
        {
            Assert.DoesNotContain(TypedNumber.NotANumberMessage, await page.HtmlAsync(), StringComparison.Ordinal);
            Assert.False(page.Screen.Button("Yazdır").Disabled);
        }

        Task ModeAsync(LabelPrintMode mode) => page.Screen.RunAsync(() => page.Screen.Parts<MudRadioGroup<LabelPrintMode>>().Single().ValueChanged.InvokeAsync(mode));

        Task PaperAsync(string key) => page.Screen.RunAsync(() => page.Screen.Parts<MudSelect<string>>().Single().ValueChanged.InvokeAsync(key));
    }

    private static async Task<Opened> OpenAsync()
    {
        var browser = new Browser();
        var bin = new BinInfo(Guid.NewGuid(), Guid.NewGuid(), "DEPO", BinKind.Shelf, "AA01", null, true, true);
        var screen = ComponentRenderer.CreateFor([InventoryPermissions.BinsPrintLabels], services =>
        {
            services.AddSingleton<IJSRuntime>(browser);
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(
                ApiResult<List<BinLabelInfo>>.Success([new BinLabelInfo(bin.Id, "DEPO", "Merkez Depo", BinKind.Shelf, "AA01", "B:DEPO:AA01", "<svg></svg>")]))));
        });
        screen.Service<LabelPrintSelection>().Set([bin]);
        return new Opened(screen, browser, await screen.ShowAsync<LabelPrintPage>([]));
    }

    private sealed record Opened(ComponentRenderer Screen, Browser Browser, Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent Root) : IAsyncDisposable
    {
        public Task<string> HtmlAsync() => Screen.HtmlAsync(Root);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    /// <summary>The browser's store, which starts with a roll of 50 × 30 mm, and its print window.</summary>
    private sealed class Browser : IJSRuntime
    {
        public LabelPrintSettings? Saved { get; private set; }

        public int Printed { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, default, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier.StartsWith("localStorage.", StringComparison.Ordinal))
            {
                // Every device that printed labels holds its settings under this name already.
                Assert.Equal("otomasyon.etiket.ayar", args![0]);
            }

            switch (identifier)
            {
                case "localStorage.getItem":
                    return ValueTask.FromResult((TValue)(object)JsonSerializer.Serialize(new LabelPrintSettings { Mode = LabelPrintMode.Roll }));
                case "localStorage.setItem":
                    Saved = JsonSerializer.Deserialize<LabelPrintSettings>((string)args![1]!);
                    break;
                case "print":
                    Printed++;
                    break;
            }

            return ValueTask.FromResult<TValue>(default!);
        }
    }
}
