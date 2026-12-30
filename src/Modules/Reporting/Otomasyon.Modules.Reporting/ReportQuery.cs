using System.Globalization;
using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Reporting;

/// <summary>
/// A report refuses the request (issue 15, K7): a filter it cannot read (400), a location the user may not see (403), a
/// movement that is not there (404). The screen's endpoint answers it; the Excel export turns it into its own refusal.
/// </summary>
internal sealed class ReportRefusedException(int status, string message, string field) : Exception(message)
{
    public int Status { get; } = status;

    public string Field { get; } = field;

    public static ReportRefusedException Invalid(string field, string? message = null) =>
        new(StatusCodes.Status400BadRequest, message ?? ReportRules.BadFilterMessage, field);

    public IResult ToHttp() => Status switch
    {
        StatusCodes.Status400BadRequest => Results.ValidationProblem(new Dictionary<string, string[]> { [Field] = [Message] }),
        _ => Results.Problem(statusCode: Status, title: Message, detail: Message),
    };
}

/// <summary>
/// The filters of a report as the screen sends them in the query string, by the names the Excel export reads too
/// (issue 13, <c>ExcelQuery.Of</c>): one parser for both, so the file is the screen. A filter that is there but cannot
/// be read is refused, never ignored.
/// </summary>
internal sealed class ReportQuery(IReadOnlyDictionary<string, string> parameters)
{
    public static ReportQuery From(HttpRequest request) =>
        new(request.Query.ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.OrdinalIgnoreCase));

    public string? Text(string name) =>
        parameters.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    public Guid? Id(string name) => Read(name, text => Guid.TryParse(text, out var id) ? id : (Guid?)null);

    public bool? Flag(string name) => Read(name, text => bool.TryParse(text, out var flag) ? flag : (bool?)null);

    public int? Integer(string name) =>
        Read(name, text => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : (int?)null);

    /// <summary>A whole number between <paramref name="min"/> and <paramref name="max"/>; anything else is refused with <paramref name="message"/>.</summary>
    public int? Integer(string name, int min, int max, string message) =>
        Text(name) is null ? null
        : Integer(name) is { } number && number >= min && number <= max ? number
        : throw ReportRefusedException.Invalid(name, message);

    public TEnum? Enum<TEnum>(string name)
        where TEnum : struct, Enum =>
        Read(name, text => System.Enum.TryParse<TEnum>(text, ignoreCase: true, out var value) && System.Enum.IsDefined(value) ? value : (TEnum?)null);

    /// <summary>
    /// A day, <c>yyyy-MM-dd</c>, between <see cref="ReportRules.FirstDay"/> and <see cref="ReportRules.LastDay"/>: a day
    /// outside them is refused (400) rather than left to overflow when it becomes an instant (review 15, M-2).
    /// </summary>
    public DateOnly? Date(string name)
    {
        var date = Read(name, text => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : (DateOnly?)null);
        return date is { } day && (day < ReportRules.FirstDay || day > ReportRules.LastDay)
            ? throw ReportRefusedException.Invalid(name, ReportRules.DateRangeMessage)
            : date;
    }

    /// <summary>The page: <c>skip</c> from 0, <c>take</c> from 1 to <paramref name="maxTake"/> (the screen 200, the export more).</summary>
    public (int Skip, int Take) Page(int maxTake = ReportLimits.MaxTake)
    {
        var skip = Integer("skip") ?? 0;
        if (skip < 0)
        {
            throw ReportRefusedException.Invalid("skip", "Atlanacak satır sayısı eksi olamaz.");
        }

        var take = Integer("take") ?? ReportLimits.DefaultTake;
        if (take < 1 || take > maxTake)
        {
            throw ReportRefusedException.Invalid("take", $"Bir sayfada 1 ile {maxTake} arası satır istenebilir.");
        }

        return (skip, take);
    }

    /// <summary>
    /// The days <c>from</c> and <c>to</c> (Istanbul days, both included) as instants: from the start of the first day
    /// to the start of the day after the last.
    /// </summary>
    public (DateTimeOffset? Start, DateTimeOffset? End) Days(string fromName = "from", string toName = "to")
    {
        var from = Date(fromName);
        var to = Date(toName);
        if (from > to)
        {
            throw ReportRefusedException.Invalid(toName, ReportRules.BackwardsMessage);
        }

        return (from is { } first ? ReportRules.StartOf(first) : null, to is { } last ? ReportRules.StartOf(last.AddDays(1)) : null);
    }

    private T? Read<T>(string name, Func<string, T?> parse)
        where T : struct =>
        Text(name) is not { } text ? null : parse(text) ?? throw ReportRefusedException.Invalid(name);
}

/// <summary>
/// The Istanbul day a report counts back from (T2-11). It is read once per request: every page of a file then counts from the
/// same day, also when midnight falls between two of them.
/// </summary>
internal sealed class ReportDay(TimeProvider clock)
{
    private DateOnly? today;

    public DateOnly Today => today ??= IstanbulTime.DayOf(clock.GetUtcNow());

    /// <summary>The days from <paramref name="day"/> to today.</summary>
    public int Since(DateOnly day) => Today.DayNumber - day.DayNumber;
}

/// <summary>The reports' fixed texts and small pure rules.</summary>
internal static class ReportRules
{
    public const string BadFilterMessage = "Süzgeç geçersiz; sayfayı yenileyip yeniden deneyin.";

    public const string BackwardsMessage = "Bitiş tarihi başlangıçtan önce olamaz.";

    public const string DateRangeMessage = "Tarih 01.01.2000 ile 31.12.2100 arasında olmalı.";

    public static readonly DateOnly FirstDay = new(2000, 1, 1);

    public static readonly DateOnly LastDay = new(2100, 12, 31);

    /// <summary>The same words as the stock reads of Inventory (Raf Sorgula, Ürün Ara).</summary>
    public const string NoStockAccessMessage = "Bu lokasyonun stoğuna erişiminiz yok.";

    /// <summary>The instant an Istanbul day starts (local midnight).</summary>
    public static DateTimeOffset StartOf(DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, IstanbulTime.Zone.GetUtcOffset(midnight));
    }

    /// <summary>
    /// A code as the catalog stores its normalized designation, for a "contains" filter: upper case without the culture
    /// (a Turkish <c>i</c> stays <c>I</c>), blanks, hyphens and dots removed, a slash kept only between two digits.
    /// A copy of Catalog's internal <c>CodeNormalizer</c>: if that normalization changes, change this with it (review 15, N-4).
    /// </summary>
    public static string NormalizeCode(string text)
    {
        var kept = new System.Text.StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c) && c is not ('-' or '.'))
            {
                kept.Append(c is 'İ' or 'ı' ? 'I' : char.ToUpperInvariant(c));
            }
        }

        var folded = kept.ToString();
        var result = new System.Text.StringBuilder(folded.Length);
        for (var i = 0; i < folded.Length; i++)
        {
            if (folded[i] == '/' && !(i > 0 && i < folded.Length - 1 && char.IsAsciiDigit(folded[i - 1]) && char.IsAsciiDigit(folded[i + 1])))
            {
                continue;
            }

            result.Append(folded[i]);
        }

        return result.ToString();
    }
}
