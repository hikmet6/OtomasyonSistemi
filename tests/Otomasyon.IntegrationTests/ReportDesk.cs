using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>A report page of T2-11 as one user has it open: the clients answer from here and what was asked is kept.</summary>
internal sealed partial class ReportDesk : IAsyncDisposable
{
    public static readonly ReportBranchInfo Depot = new(Guid.NewGuid(), "DEPO", "Merkez Depo", true);
    public static readonly ReportBranchInfo Store = new(Guid.NewGuid(), "MAGAZA", "Mağaza", true);
    public static readonly BrandSummary Skf = new(Guid.NewGuid(), "SKF", true);
    public static readonly PartySummary Ayse = new(
        Guid.NewGuid(), "C-000001", "Ayşe Makina", PartyKind.Company, null, null, null, null, null, true, false, true, default, null);

    private readonly TransferScreenTests.Navigation navigation = new();
    private HtmlRootComponent root;

    public ReportDesk(string address, params string[] permissions)
    {
        navigation.NavigateTo(address);
        Screen = ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddCascadingValue(_ => Breakpoint.Lg); // A computer: a phone does not draw the Excel button.
            services.AddSingleton<IJSRuntime>(new Storage(this));
            services.AddSingleton(Fake.Of<IReportsClient>((name, args) => name == nameof(IReportsClient.GetBranchesAsync) ? BranchesAsync() : AnswerAsync(name, args)));
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => Task.FromResult<object>(name == nameof(ICatalogClient.GetBrandsAsync)
                ? ApiResult<IReadOnlyList<BrandSummary>>.Success([Skf])
                : ApiResult<IReadOnlyList<CategorySummary>>.Success([]))));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<StorageConditionInfo>>.Success(Conditions))));
            services.AddSingleton(Fake.Of<IPartiesClient>((_, args) => PartyAsync((Guid)args[0]!)));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(ApiResult<ProductStockForm>.Failed(["Ürün bulunamadı."]))));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
        });
    }

    public ComponentRenderer Screen { get; }

    /// <summary>The answer to a question: the client's method, its filters and how many rows are skipped.</summary>
    public Func<string, object, int, Task<object>> Answers { get; set; } = (name, _, _) => throw new NotSupportedException(name);

    public List<(string Name, object Query, int Skip)> Asked { get; } = [];

    public IReadOnlyList<StorageConditionInfo> Conditions { get; set; } = [];

    public string? BranchFailure { get; set; }

    /// <summary>The location the browser remembers.</summary>
    public string? Remembered { get; set; }

    /// <summary>The locations are read once this is done.</summary>
    public Task Lookups { get; set; } = Task.CompletedTask;

    /// <summary>A customer's name is read once this is done.</summary>
    public Task Names { get; set; } = Task.CompletedTask;

    /// <summary>The browser answers what it remembers, and remembers, once this is done.</summary>
    public Task Browser { get; set; } = Task.CompletedTask;

    public string Address => new Uri(navigation.Uri).PathAndQuery;

    public T Last<T>() => (T)Asked[^1].Query;

    public async Task<ReportDesk> OpenAsync<TPage>() where TPage : IComponent
    {
        root = await Screen.ShowAsync<TPage>([]);
        return this;
    }

    /// <summary>Opens the page without waiting for what it reads; the answer is done when it has read everything.</summary>
    public async Task<Func<Task>> BeginAsync<TPage>() where TPage : IComponent
    {
        root = await Screen.BeginAsync<TPage>();
        return () => root.QuiescenceTask;
    }

    /// <summary>How many boxes the user can type in or open, and how many are switched off.</summary>
    public async Task<(int On, int Off)> BoxesAsync()
    {
        var boxes = Inputs().Matches(await HtmlAsync()).Select(m => m.Value).ToList();
        var off = boxes.Count(i => Regex.IsMatch(i, @"\sdisabled[\s=>/]"));
        return (boxes.Count - off, off);
    }

    /// <summary>Whether "Excel'e aktar" is drawn and cannot be pressed.</summary>
    public bool ExportIsOff() => Screen.Parts<MudButton>().Single(b => b.StartIcon == Icons.Material.Filled.FileDownload).Disabled;

    /// <summary>Whether the box a label names is drawn as wrong, with this sentence as its own message.</summary>
    public async Task<bool> SaysWrongAsync(string label, string sentence)
    {
        var html = await HtmlAsync();
        var id = Regex.Match(html, $"<label[^>]*for=\"([^\"]+)\"[^>]*>{Regex.Escape(label)}</label>").Groups[1].Value;
        var box = Inputs().Matches(html).Select(m => m.Value).Single(i => i.Contains($"id=\"{id}\"", StringComparison.Ordinal));
        var message = Regex.Match(box, "aria-describedby=\"([^\"]+)\"").Groups[1].Value;
        return box.Contains("aria-invalid=\"true\"", StringComparison.Ordinal) && html.Contains($"id=\"{message}\">{sentence}<", StringComparison.Ordinal);
    }

    public Task GoAsync(string address) => Screen.RunAsync(() =>
    {
        navigation.NavigateTo(address);
        return Task.CompletedTask;
    });

    /// <summary>The page's own markup, readable: entities decoded.</summary>
    public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

    /// <summary>What the page says, without its markup.</summary>
    public async Task<string> TextAsync() => Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(await HtmlAsync(), " ")), " ");

    public Task PickDayAsync(string label, DateTime? day) =>
        Screen.RunAsync(() => Screen.Parts<MudDatePicker>().Single(p => p.Label == label).DateChanged.InvokeAsync(day));

    public Task PickBranchAsync(ReportBranchInfo? branch) => Screen.RunAsync(() => Screen.Parts<ReportLocation>().Single().ValueChanged.InvokeAsync(branch?.Id));

    /// <summary>A click on a row, beside its links.</summary>
    public Task ClickRowAsync<TRow>(TRow row) =>
        Screen.RunAsync(() => Screen.Parts<MudTable<TRow>>().Single().OnRowClick.InvokeAsync(new TableRowClickEventArgs<TRow>(new MouseEventArgs(), null!, row)));

    public async Task UntilAsync(Func<bool> seen)
    {
        for (var i = 0; i < 60 && !seen(); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(seen(), "What the test waits for did not happen.");
    }

    public ValueTask DisposeAsync() => Screen.DisposeAsync();

    private async Task<object> BranchesAsync()
    {
        await Lookups;
        return BranchFailure is { } failure ? ApiResult<IReadOnlyList<ReportBranchInfo>>.Failed([failure]) : ApiResult<IReadOnlyList<ReportBranchInfo>>.Success([Depot, Store]);
    }

    private async Task<object> PartyAsync(Guid id)
    {
        await Names;
        return id == Ayse.Id ? ApiResult<PartySummary>.Success(Ayse) : ApiResult<PartySummary>.Failed(["Cari kart bulunamadı."]);
    }

    private Task<object> AnswerAsync(string name, object?[] args)
    {
        // Müşteri × Ürün and Ürün × Müşteri are one method, told apart by its first argument.
        var at = args[0] is bool ? 1 : 0;
        var called = args[0] is bool byProduct ? $"{name}({byProduct})" : name;
        Asked.Add((called, args[at]!, (int)args[at + 1]!));
        return Answers(called, args[at]!, (int)args[at + 1]!);
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex("<input[^>]*>")]
    private static partial Regex Inputs();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private sealed class Storage(ReportDesk desk) : IJSRuntime
    {
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier.StartsWith("localStorage.", StringComparison.Ordinal))
            {
                await desk.Browser;
            }

            if (identifier == "localStorage.setItem")
            {
                desk.Remembered = (string?)args![1];
            }

            return identifier == "localStorage.getItem" ? (TValue)(object?)desk.Remembered! : default!;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
