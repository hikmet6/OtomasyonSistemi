using System.Globalization;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Search;

/// <summary>
/// The search API (issue 08) as the screens use it: the layered search, the identifier lookup of the keyboard-wedge
/// reader, the card of the detail panel and the device the browser runs on. Kept apart from <c>ICatalogClient</c>. The web
/// client implements it over HTTP; the future desktop app supplies its own. Every call returns a result instead of throwing,
/// except that a cancelled call throws <see cref="OperationCanceledException"/>.
/// </summary>
public interface ISearchClient
{
    Task<ApiResult<SearchResponse>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<SearchResolveResult>> ResolveAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>The card with its barcodes, alternative codes and units (<c>GET /api/products/{id}</c>).</summary>
    Task<ApiResult<ProductSummary>> GetProductAsync(Guid id);

    /// <summary>The approved device this browser is, with its location; every field empty when it is none.</summary>
    Task<ApiResult<CurrentDeviceResponse>> GetCurrentDeviceAsync();
}

/// <summary>One call of <c>GET /api/search</c>; <see cref="Layer"/> with <see cref="Group"/> asks for one more page of one layer.</summary>
public sealed record SearchQuery(
    string? Text,
    Guid? BranchId = null,
    Guid? CategoryId = null,
    Guid? BrandId = null,
    IReadOnlyList<string>? Classes = null,
    decimal? Bore = null,
    decimal? Outer = null,
    decimal? Width = null,
    SearchLayer? Layer = null,
    int? Group = null,
    int Skip = 0,
    int? Take = null)
{
    /// <summary>The query string of the call; numbers in the invariant culture so a decimal comma never reaches the API.</summary>
    public string ToQueryString()
    {
        var parts = new List<string>();
        void Add(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                parts.Add($"{name}={Uri.EscapeDataString(value)}");
            }
        }

        // A blank at the end stays: it ends the token being typed (review 08 M2).
        Add("q", Text?.TrimStart());
        Add("branchId", BranchId?.ToString());
        Add("categoryId", CategoryId?.ToString());
        Add("brandId", BrandId?.ToString());
        foreach (var name in Classes ?? [])
        {
            Add("classes", name);
        }

        Add("bore", Bore?.ToString(CultureInfo.InvariantCulture));
        Add("outer", Outer?.ToString(CultureInfo.InvariantCulture));
        Add("width", Width?.ToString(CultureInfo.InvariantCulture));
        Add("layer", Layer is { } layer ? ((int)layer).ToString(CultureInfo.InvariantCulture) : null);
        Add("group", Group?.ToString(CultureInfo.InvariantCulture));
        Add("skip", Skip > 0 ? Skip.ToString(CultureInfo.InvariantCulture) : null);
        Add("take", Take?.ToString(CultureInfo.InvariantCulture));
        return string.Join("&", parts);
    }
}

/// <summary>Turkish names, texts and colors of the search screens.</summary>
public static class SearchNames
{
    /// <summary>The debounce of typing (Seçilen varsayılan, issue 08).</summary>
    public const int DebounceMs = 250;

    /// <summary>The address of Ürün Ara with a query.</summary>
    public static string SearchUrl(string query) => $"/urun-ara?q={Uri.EscapeDataString(query)}";

    /// <summary>The address of Raf Sorgula opened at a bin label (B:LOKASYON:RAF).</summary>
    public static string BinQueryUrl(string label) => $"/raf-sorgula?etiket={Uri.EscapeDataString(label)}";

    public static string TitleOf(SearchLayer layer) => layer switch
    {
        SearchLayer.Exact => "Tam eşdeğer",
        SearchLayer.Conditional => "Koşullu eşdeğer (kullanım koşuluna dikkat)",
        SearchLayer.SameBaseWithQuery => "Aynı ana kodda, yazdığınız eklerle",
        SearchLayer.SameBaseOther => "Aynı ana kodun diğer varyantları",
        SearchLayer.SameSize => "Aynı ebatta, farklı ana kod",
        SearchLayer.Dimension => "Ölçüye uyanlar",
        SearchLayer.Text => "Metin eşleşmeleri",
        SearchLayer.Filter => "Süzgece uyan kartlar",
        _ => string.Empty,
    };

    public static string Of(SearchMatch match) => match switch
    {
        SearchMatch.Barcode => "barkod",
        SearchMatch.InternalCode => "iç kod",
        SearchMatch.AltCode => "alternatif kod",
        SearchMatch.Key => "eşdeğerlik anahtarı",
        SearchMatch.Conditional => "koşullu eşdeğer",
        SearchMatch.Exception => "kart istisnası",
        SearchMatch.Group => "eşdeğer grubu",
        SearchMatch.BaseCode => "ana kod",
        SearchMatch.Size => "ölçü",
        _ => "metin",
    };

    /// <summary>
    /// "7 adet · tahsisli 5 · Gelenler'de 3": what is free (Satılabilir), what is set aside for orders and what stands in
    /// Gelenler. The last two are said apart, since what is in Gelenler may itself be allocated (T2-03).
    /// </summary>
    public static string AvailableText(decimal available, decimal allocated, decimal incoming, string unit)
    {
        var text = $"{Number(available)} {unit}".TrimEnd();
        text = allocated > 0 ? $"{text} · tahsisli {Number(allocated)}" : text;
        return incoming > 0 ? $"{text} · Gelenler'de {Number(incoming)}" : text;
    }

    /// <summary>A quantity without trailing zeros, in Turkish (2,5).</summary>
    public static string Number(decimal value) => value.ToString("0.###", CultureInfo.GetCultureInfo("tr-TR"));

    /// <summary>
    /// The color band of a storage condition, from its priority (consumed first = warm): 1–3 warm, 4–5 blue, 6 and up
    /// neutral, "Belirtilmemiş" gray. The color only backs the name, which is always written out.
    /// </summary>
    public static Color ConditionColor(int priority, bool unspecified) =>
        unspecified ? Color.Dark : priority <= 3 ? Color.Warning : priority <= 5 ? Color.Info : Color.Default;

    /// <summary>The areas next to the available stock that a card's row only marks, each with its count when above zero.</summary>
    public static IEnumerable<(string Name, decimal Quantity)> Areas(decimal reserved, decimal outgoing, decimal inTransit, decimal damaged)
    {
        if (reserved > 0)
        {
            yield return ("Ayrılanlar", reserved);
        }

        if (outgoing > 0)
        {
            yield return ("Gidecekler", outgoing);
        }

        if (inTransit > 0)
        {
            yield return ("Yoldaki", inTransit);
        }

        if (damaged > 0)
        {
            yield return ("Hasarlı", damaged);
        }
    }

    /// <summary>The text of a document a balance is tied to (Ayrılanlar: "Ayırma" or "Müşteri siparişi").</summary>
    public static string DocumentText(DocumentRef document) => document.Kind switch
    {
        DocumentKind.Reservation => "Ayırma",
        DocumentKind.CustomerOrder => "Müşteri siparişi",
        DocumentKind.Transfer => "Transfer",
        DocumentKind.GoodsReceipt => "Mal kabul",
        DocumentKind.CountSession => "Sayım",
        DocumentKind.OpeningImport => "Açılış",
        _ => string.Empty,
    };

    /// <summary>The same with the document's code when the screen has it: "Müşteri siparişi · MS-000001".</summary>
    public static string DocumentText(DocumentRef document, string? code) =>
        DocumentText(document) is { Length: > 0 } text && code is { Length: > 0 } ? $"{text} · {code}" : DocumentText(document);
}
