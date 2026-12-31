using System.Globalization;
using System.Text.RegularExpressions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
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

    /// <summary>A date that may be missing: "—" when there is none.</summary>
    public static string Date(DateOnly? date) => date is { } day ? Date(day) : "—";

    /// <summary>A moment in Istanbul, whatever the clock of the device says (26.12.2026 14:05).</summary>
    public static string Time(DateTimeOffset at) => IstanbulTime.Of(at).ToString("dd.MM.yyyy HH:mm", Turkish);

    /// <summary>
    /// How a quantity box shows its number: no trailing zeros, so a whole-number unit (Adet) never reads "3,000" and a
    /// fraction shows only its own decimals (browser check B1). Quantities have at most three decimals.
    /// </summary>
    public const string QuantityFormat = "0.###";

    /// <summary>A quantity without the trailing zeros its stored scale carries (3.000 → 3), for a box it prefills.</summary>
    public static decimal Plain(decimal value) => value / 1.000000000000000000000000000000000m;

    /// <summary>A rate a box is prefilled with, without its trailing zeros (48.500000 → 48,5).</summary>
    public static decimal? Plain(decimal? value) => value is { } known ? Plain(known) : null;

    /// <summary>
    /// A price with two decimals at least (125,00) and four at most, as many as one may type (0,0125). One kept per base unit may
    /// have more (8,33333333 is shown as 8,3333): an amount is worked out from the price itself, never from this text.
    /// </summary>
    public static string Price(decimal price) => price.ToString("#,##0.00##", Turkish);

    /// <summary>The price with every decimal it is kept with, for the windows that correct it.</summary>
    public static string KeptPrice(decimal price) => price.ToString("#,##0.00######", Turkish);

    /// <summary>The purchase price box names the unit the price is for: "Alış fiyatı (1 Koli)" (T2-01, K11).</summary>
    public static string PurchasePriceLabel(string unitName) => string.IsNullOrWhiteSpace(unitName) ? "Alış fiyatı" : $"Alış fiyatı (1 {unitName})";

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

    /// <summary>
    /// The messages a refused form shows in its band (review 11, M1): header messages not shown under their own box
    /// (<paramref name="shownElsewhere"/>), and every line message of a field the screen draws no box for
    /// (<paramref name="lineFields"/>, e.g. <c>quantity</c>), so no refusal is swallowed. With
    /// <paramref name="numberLines"/> a line message reads "Satır 2: …", counted by the row the user sees:
    /// <paramref name="rowOf"/> turns the index of a sent line into its row when a form sends only its filled rows
    /// (review 11 fix round, R7). <paramref name="noBox"/> says of a sent line that its row draws no box for one of those
    /// fields (a condition the card does not track): that message belongs to the band too (SOLID-10, F-bug-1).
    /// </summary>
    public static IReadOnlyList<string> BandErrors(
        ApiResult result, IReadOnlyCollection<string>? shownElsewhere, IReadOnlyCollection<string>? lineFields, bool numberLines,
        Func<int, int>? rowOf = null, Func<int, string?>? lineName = null, Func<int, string, bool>? noBox = null)
    {
        if (result.Fields.Count == 0)
        {
            return result.Errors;
        }

        var messages = new List<string>();
        foreach (var (field, texts) in result.Fields)
        {
            if (LineOf(field) is { } line)
            {
                var name = field.IndexOf('.', StringComparison.Ordinal) is var dot and >= 0 ? field[(dot + 1)..] : string.Empty;
                if (lineFields?.Contains(name) != true || noBox?.Invoke(line, name) == true)
                {
                    messages.AddRange(texts.Select(text => numberLines ? $"{lineName?.Invoke(line) ?? $"Satır {(rowOf?.Invoke(line) ?? line) + 1}"}: {text}" : text));
                }
            }
            else if (shownElsewhere?.Contains(field) != true)
            {
                messages.AddRange(texts);
            }
        }

        return messages;
    }

    /// <summary>
    /// The band of a refusal for lack of stock: the API's own words for the line that ran short when it gave them ("Bu
    /// lokasyonda 3 var…", "AA01 rafında…"; review 11, N3), else "Rafta 3 var, 5 istendi.".
    /// </summary>
    public static string Shortage(ApiResult result, decimal available, decimal requested, string unit) =>
        FieldError(result, $"lines[{ShortLine(result)}].quantity") ?? Insufficient(available, requested, unit);

    /// <summary>What going past the allocation does, asked before it is done (T2-03): which orders may lose goods.</summary>
    public static string OverrideQuestion(ApiResult refusal) =>
        $"Bu mal şu siparişlere tahsisli: {string.Join(", ", refusal.Orders.Select(o => $"{o.Code} ({SearchNames.Number(o.Quantity)})"))}. "
        + "Devam ederseniz tahsisleri azalır ve o kadar ürün yeniden beklemeye geçer. Bu değişiklik siparişin geçmişine yazılır.";

    /// <summary>The first message of a header field (<c>partyId</c>), to show under its box.</summary>
    public static string? FieldError(ApiResult? result, string field) =>
        result?.Fields.TryGetValue(field, out var messages) == true && messages.Count > 0 ? messages[0] : null;

    /// <summary>
    /// The messages of a failure that no box of the form shows (<paramref name="boxes"/> are the fields that have one). A 409
    /// names a field too ("version", "receipt"), so a form must not take "a field was named" for "a box shows it".
    /// </summary>
    public static IReadOnlyList<string> OtherErrors(ApiResult? result, IReadOnlyCollection<string> boxes) =>
        result is null ? []
        : result.Fields.Count == 0 ? result.Errors
        : [.. result.Fields.Where(f => !boxes.Contains(f.Key)).SelectMany(f => f.Value)];

    /// <summary>
    /// The other locations that can sell the product, named when this one has nothing to sell, allocated goods or not, or less than
    /// <paramref name="wanted"/> (T2-08).
    /// </summary>
    public static IEnumerable<BranchStockLevels> OtherLocations(ProductStockLevels levels, Guid here, decimal wanted = 0) =>
        levels.Branches.Any(b => b.BranchId == here && b.Available > 0 && b.Available >= wanted) ? [] : levels.Branches.Where(b => b.BranchId != here && b.Available > 0);

    /// <summary>What another location has of the product; how it is brought here only to who can do it with a transfer and has no button for it.</summary>
    public static string StockThere(string branchName, decimal available, string unit, bool byTransfer) =>
        $"{branchName} lokasyonunda {SearchNames.Number(available)} {unit} var{(byTransfer ? " (buraya getirmek için: Transferler sayfası)" : null)}";

    /// <summary>The first message of a line field (<c>lines[0].toBinId</c>).</summary>
    public static string? LineError(ApiResult? result, int line, string field) => FieldError(result, $"lines[{line}].{field}");

    /// <summary>Why a page has no locations to choose from; null when they were read.</summary>
    public static string? LocationsNotRead(ApiResult read) => read.Succeeded ? null : $"Lokasyonlar okunamadı: {read.ErrorText}";

    /// <summary>Why a form has no storage conditions to choose from; null when they were read.</summary>
    public static string? ConditionsNotRead(ApiResult read) => read.Succeeded ? null : $"Muhafaza durumları okunamadı: {read.ErrorText}";

    /// <summary>Why a form has no reasons to choose from; null when they were read.</summary>
    public static string? ReasonsNotRead(ApiResult read) => read.Succeeded ? null : $"Gerekçeler okunamadı: {read.ErrorText}";

    /// <summary>The same for goods that have no condition yet: sent without one, the server gives them the default.</summary>
    public static string? DefaultGiven(string? notRead) => notRead is null ? null : $"{notRead} Mal varsayılan durumla kaydedilir.";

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

    /// <summary>
    /// "AA01 → AA04 · Açık · 2 adet" per written line of a move: where each line was taken from (the smart pick's shelf
    /// when the form named none; review 11, I1) and where it went.
    /// </summary>
    public static string MoveSummary(StockOperationResult result, Func<Guid, string?> binCode, StockLookups lookups, Func<Guid, string> unitOf) =>
        string.Join(" ; ", result.Lines.Select(line =>
        {
            var from = line.FromBinId is { } source ? binCode(source) : null;
            var to = line.ToBinId is { } target ? binCode(target) : null;
            var place = from is not null && to is not null ? $"{from} → {to}" : from ?? to;
            var condition = (line.ToConditionId ?? line.FromConditionId) is { } c ? lookups.ConditionName(c) : null;
            var parts = new[] { place, condition, $"{SearchNames.Number(line.Quantity)} {unitOf(line.ProductId)}".Trim() };
            return string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));
        }));

    /// <summary>The name of an area or a shelf bin as the forms write it.</summary>
    public static string BinName(BinInfo bin) => bin.Kind == BinKind.Shelf ? bin.Code : Otomasyon.Web.Ui.Inventory.BinNames.KindOf(bin.Kind);

    /// <summary>
    /// What a counted shelf says on Raf Sorgula and under a bin box (issue 12; the engine refuses the operation itself):
    /// entries too only when the setting locks them (review 12, platform I2), as the bin itself says
    /// (<see cref="BinInfo.EntryLocked"/>, re-review 12 m-1).
    /// </summary>
    public static string CountLockedHint(bool entryLocked, BinKind place = BinKind.Shelf) =>
        (place == BinKind.Shelf ? "Bu raf" : Otomasyon.Web.Ui.Inventory.BinNames.KindOf(place))
        + (entryLocked ? " sayımda; mal girişi ve çıkışı kilitli." : " sayımda; sayım bitene kadar mal çıkışı kilitli.");

    [GeneratedRegex(@"^lines\[(\d+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex LinePattern();
}
