using System.Globalization;
using System.Text.RegularExpressions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>Turkish texts and small rules the stock operation screens share (issue 11).</summary>
public static partial class OperationTexts
{
    /// <summary>The currencies a sale price can be in; the first is the default.</summary>
    public static readonly IReadOnlyList<string> Currencies = Otomasyon.Modules.Catalog.Contracts.Currencies.All;

    public const string DefaultCurrency = "TRY";

    public static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>A date as the screens write it (03.11.2026).</summary>
    public static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", Turkish);

    /// <summary>A price with two decimals (125,00).</summary>
    public static string Price(decimal price) => price.ToString("N2", Turkish);

    /// <summary>The currency as people write it in Turkey.</summary>
    public static string CurrencySymbol(string currency) => currency switch
    {
        "TRY" => "TL",
        _ => currency,
    };

    /// <summary>The band of a refusal for lack of stock: "Rafta 3 var, 5 istendi."</summary>
    public static string Insufficient(decimal available, decimal requested, string unit) =>
        $"Rafta {SearchNames.Number(available)} {unit} var, {SearchNames.Number(requested)} {unit} istendi.".Replace("  ", " ", StringComparison.Ordinal);

    /// <summary>"Süresi doldu · 3 gün": how many days past its last day a reservation is.</summary>
    public static string ExpiredFor(DateOnly expiresAt, DateOnly today) => $"Süresi doldu · {Math.Max(1, today.DayNumber - expiresAt.DayNumber)} gün";

    /// <summary>The line a field of the API names (<c>lines[2].quantity</c> → 2); null for a header field.</summary>
    public static int? LineOf(string field) =>
        LinePattern().Match(field) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    /// <summary>The messages of a failure that belong to no line (shown above the form).</summary>
    public static IReadOnlyList<string> HeaderErrors(ApiResult result, IReadOnlyCollection<string>? shownElsewhere = null) =>
        result.Fields.Count == 0
            ? result.Errors
            : [.. result.Fields.Where(f => LineOf(f.Key) is null && shownElsewhere?.Contains(f.Key) != true).SelectMany(f => f.Value)];

    /// <summary>The first message of a header field (<c>partyId</c>), to show under its box.</summary>
    public static string? FieldError(ApiResult? result, string field) =>
        result?.Fields.TryGetValue(field, out var messages) == true && messages.Count > 0 ? messages[0] : null;

    /// <summary>The first message of a line field (<c>lines[0].toBinId</c>).</summary>
    public static string? LineError(ApiResult? result, int line, string field) => FieldError(result, $"lines[{line}].{field}");

    /// <summary>The messages of a failure for one line.</summary>
    public static IReadOnlyList<string> LineErrors(ApiResult? result, int line) => result?.ErrorsOf($"lines[{line}]") ?? [];

    /// <summary>The line a refusal for lack of stock was about (the field of the 409 or 400), or the first.</summary>
    public static int ShortLine(ApiResult result) => result.Fields.Keys.Select(LineOf).FirstOrDefault(l => l is not null) ?? 0;

    /// <summary>
    /// "AA01 · Açık · 3 adet" per written line: what the band of a saved operation says. <paramref name="binCode"/> names a
    /// bin by id (null when unknown).
    /// </summary>
    public static string Summary(StockOperationResult result, Func<Guid, string?> binCode, StockLookups lookups, Func<Guid, string> unitOf) =>
        string.Join(" ; ", result.Lines.Select(line =>
        {
            var bin = (line.ToBinId ?? line.FromBinId) is { } id ? binCode(id) : null;
            var condition = (line.ToConditionId ?? line.FromConditionId) is { } c ? lookups.ConditionName(c) : null;
            var parts = new[] { bin, condition, $"{SearchNames.Number(line.Quantity)} {unitOf(line.ProductId)}".Trim() };
            return string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));
        }));

    /// <summary>The name of an area or a shelf bin as the forms write it.</summary>
    public static string BinName(BinInfo bin) => bin.Kind == BinKind.Shelf ? bin.Code : Otomasyon.Web.Ui.Inventory.BinNames.KindOf(bin.Kind);

    [GeneratedRegex(@"^lines\[(\d+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex LinePattern();
}
