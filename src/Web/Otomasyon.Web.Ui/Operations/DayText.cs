using System.Globalization;
using MudBlazor;
using MudBlazor.Utilities.Exceptions;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>Reads and writes a day as the library does, but says in Turkish what it cannot read.</summary>
internal sealed class DayText : IReversibleConverter<DateTime?, string?>
{
    public const string Format = "dd.MM.yyyy";

    public const string UnreadableMessage = "Tarih okunamadı; gün.ay.yıl olarak yazın (05.12.2026).";

    public static bool TryRead(string? text, out DateTime day) => DateTime.TryParseExact(text, Format, OperationTexts.Turkish, DateTimeStyles.None, out day);

    public string? Convert(DateTime? input) => input?.ToString(Format, OperationTexts.Turkish);

    public DateTime? ConvertBack(string? input) =>
        string.IsNullOrWhiteSpace(input) ? null : TryRead(input, out var day) ? day : throw new ConversionException(UnreadableMessage);
}
