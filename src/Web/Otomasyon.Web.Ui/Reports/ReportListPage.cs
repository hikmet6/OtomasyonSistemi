using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Reports;

/// <summary>
/// What the six report pages of T2-11 and Alım Önerisi (T2-12) have in common: the filters live in the address, the location
/// box starts at the remembered location (Alım Önerisi has none and leaves <see cref="BranchId"/> alone), a list is read a page
/// at a time, and an answer overtaken by another filter is dropped. A page brings its filters, its address and its question. No
/// live refresh (decision D10): the list is read again by a filter or a reload.
/// </summary>
/// <typeparam name="TRow">A row of the list.</typeparam>
/// <typeparam name="TList">The answer a page of rows comes in; the last one stays in <see cref="Answer"/> for its totals.</typeparam>
public abstract class ReportListPage<TRow, TList> : ComponentBase, IDisposable
    where TList : class
{
    /// <summary>What stands in the place of a list whose filters cannot be read; the box itself says what is wrong.</summary>
    protected const string UnreadMessage = "Liste yenilenmedi: süzgeçteki işaretli alanı düzeltin.";

    private int read;
    private int generation;
    private string? written;
    private bool disposed;

    [Inject]
    protected IReportsClient Reports { get; set; } = default!;

    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    [Inject]
    protected UnreadNumbers Unread { get; set; } = default!;

    [Inject]
    private ICatalogClient Catalog { get; set; } = default!;

    [Inject]
    private LocationPreference Location { get; set; } = default!;

    [CascadingParameter]
    private Task<AuthenticationState> AuthState { get; set; } = default!;

    protected IReadOnlyList<ReportBranchInfo> Branches { get; private set; } = [];

    /// <summary>Why the location box is empty, when its locations could not be read.</summary>
    protected string? BranchError { get; private set; }

    protected IReadOnlyList<BrandSummary> Brands { get; private set; } = [];

    protected IReadOnlyList<CategorySummary> Categories { get; private set; } = [];

    protected Guid? BranchId { get; private set; }

    protected bool MayPickCards { get; private set; }

    protected bool MayPickParty { get; private set; }

    protected System.Security.Claims.ClaimsPrincipal Viewer { get; private set; } = new();

    protected List<TRow> Rows { get; private set; } = [];

    /// <summary>The last page's answer: its totals are those of everything the filters keep.</summary>
    protected TList? Answer { get; private set; }

    protected int Total { get; private set; }

    /// <summary>How many rows were read, for "Daha fazla göster".</summary>
    protected int Shown => read;

    protected bool Loading { get; private set; } = true;

    /// <summary>
    /// The filters are those of the address, or the ones the page opens with. Until then the boxes (ReportFilters) and the Excel button are off, and a choice that
    /// comes in all the same is left out: it would write an address over the one that is still being read.
    /// </summary>
    protected bool Opened { get; private set; }

    /// <summary>Why there is no list.</summary>
    protected string? Error { get; private set; }

    /// <summary>Why "Daha fazla göster" brought nothing: said beside the button, the list above it stays.</summary>
    protected string? MoreError { get; private set; }

    /// <summary>New filter boxes for each address: what somebody typed in the old ones and nobody could read goes with them.</summary>
    protected int AddressTurn { get; private set; }

    /// <summary>The page's own address, without filters.</summary>
    protected abstract string Path { get; }

    /// <summary>The page's address with the filters of the moment.</summary>
    protected abstract string Address { get; }

    /// <summary>A filter that can be read but not used; the list is then not asked for.</summary>
    protected virtual string? Problem => null;

    /// <summary>
    /// Takes the page's filters from an address, all of them before its first await; a name it then looks up for a box it takes only
    /// while <paramref name="current"/> says the address was not overtaken. <paramref name="defaults"/>: the address has no filter at all.
    /// </summary>
    protected abstract Task ReadFiltersAsync(IReadOnlyDictionary<string, string> address, bool defaults, Func<bool> current);

    protected abstract Task<ApiResult<TList>> AskAsync(int skip, int take);

    protected abstract (IReadOnlyList<TRow> Items, int Total) PageOf(TList list);

    /// <summary>What a row is told apart by, when the row says it: a row that moved to the next page meanwhile is not shown twice.</summary>
    protected virtual object? KeyOf(TRow row) => null;

    /// <summary>The page's own lookups for its boxes, once.</summary>
    protected virtual Task PrepareAsync() => Task.CompletedTask;

    protected override async Task OnInitializedAsync()
    {
        Viewer = (await AuthState).User;
        MayPickCards = Viewer.HasPermission(CatalogPermissions.ProductsView);
        MayPickParty = Viewer.HasPermission(PartiesPermissions.PartiesView);

        var branchList = Reports.GetBranchesAsync();
        var brandList = MayPickCards ? Catalog.GetBrandsAsync() : null;
        var categoryList = MayPickCards ? Catalog.GetCategoriesAsync() : null;
        var own = PrepareAsync();

        var visible = await branchList;
        Branches = visible.Value ?? [];
        BranchError = visible.Succeeded ? null : visible.ErrorText;
        if (brandList is not null && await brandList is { Succeeded: true } brands)
        {
            Brands = [.. brands.Value!.OrderBy(b => b.Name, StringComparer.Create(OperationTexts.Turkish, ignoreCase: true))];
        }

        if (categoryList is not null && await categoryList is { Succeeded: true } categories)
        {
            Categories = categories.Value!;
        }

        await own;
        if (disposed)
        {
            // Left during the lookups: neither the address handler nor the first load (review 17 fix round N-6).
            return;
        }

        Navigation.LocationChanged += AddressChanged;
        await OpenAsync(Navigation.Uri);
    }

    public void Dispose()
    {
        disposed = true;
        Navigation.LocationChanged -= AddressChanged;
        GC.SuppressFinalize(this);
    }

    /// <summary>A link to this page from this page (the menu, the browser's back) reads the filters again.</summary>
    private void AddressChanged(object? sender, LocationChangedEventArgs args)
    {
        if (ReportTexts.SameAddress(args.Location, written)
            || !new Uri(args.Location).AbsolutePath.Equals(Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Another address was opened over the page's own: coming back to that one is news again.
        written = null;
        _ = InvokeAsync(async () =>
        {
            await OpenAsync(args.Location);
            StateHasChanged();
        });
    }

    private async Task OpenAsync(string uri)
    {
        var mine = ++generation;
        Clear();
        (Loading, Opened) = (true, false);
        AddressTurn++;
        Unread.Forget(null);

        var address = ReportTexts.ParseQuery(uri);
        var branch = address.TryGetValue("lokasyon", out var said) && Guid.TryParse(said, out var id) && Branches.Any(b => b.Id == id) ? id : (Guid?)null;
        if (address.Count == 0)
        {
            // The browser is asked: meanwhile the old list is gone and the page says that it loads.
            StateHasChanged();
            branch = await Location.InitialAsync([.. Branches.Select(b => b.Id)]);
            if (mine != generation)
            {
                return;
            }
        }

        BranchId = branch;
        var filters = ReadFiltersAsync(address, address.Count == 0, () => mine == generation);
        Opened = true;

        // The boxes show what the list is asked with before the answer is in.
        StateHasChanged();
        await filters;
        if (mine == generation)
        {
            await LoadAsync();
        }
    }

    protected async Task BranchChangedAsync(Guid? value)
    {
        BranchId = value;
        await Location.RememberAsync(value);
        await ApplyAsync();
    }

    /// <summary>Writes the filters into the address (no new history entry) and reads the list again.</summary>
    protected async Task ApplyAsync()
    {
        if (disposed || !Opened)
        {
            // A choice made on a page that was left meanwhile would bring that page back.
            return;
        }

        if (!Unread.Any(null) && Problem is null)
        {
            written = Navigation.ToAbsoluteUri(Address).AbsoluteUri;
            Navigation.NavigateTo(written, replace: true);
        }

        await LoadAsync();
    }

    protected async Task MoreAsync()
    {
        if (!Loading)
        {
            await FetchAsync(generation);
        }
    }

    private async Task LoadAsync()
    {
        var mine = ++generation;
        Clear();
        if ((Problem ?? (Unread.Any(null) ? UnreadMessage : null)) is { } problem)
        {
            // Without the filter nobody can read, the answer would be that of another question.
            (Error, Loading) = (problem, false);
            return;
        }

        // After an await (the location is remembered first) nothing else draws the emptied list before the answer.
        Loading = true;
        StateHasChanged();
        await FetchAsync(mine);
    }

    private void Clear()
    {
        (Rows, Answer, read, Total) = ([], null, 0, 0);
        (Error, MoreError) = (null, null);
    }

    private async Task FetchAsync(int mine)
    {
        Loading = true;
        MoreError = null;
        var page = await AskAsync(read, ReportLimits.DefaultTake);
        if (mine != generation)
        {
            return;
        }

        Loading = false;
        if (!page.Succeeded)
        {
            Error = read == 0 ? page.ErrorText : null;
            MoreError = read == 0 ? null : page.ErrorText;
            return;
        }

        Answer = page.Value!;
        var (items, total) = PageOf(Answer);
        var known = Rows.Select(KeyOf).Where(key => key is not null).ToHashSet();
        Rows.AddRange(items.Where(row => KeyOf(row) is not { } key || !known.Contains(key)));
        read += items.Count;

        // A list that became shorter meanwhile gives an empty page: there is no more to ask for.
        Total = items.Count == 0 ? read : total;
    }
}
