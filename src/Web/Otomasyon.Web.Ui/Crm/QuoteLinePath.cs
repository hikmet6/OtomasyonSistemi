using System.Globalization;
using System.Text.RegularExpressions;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>A field of a line as the API names it, <c>lines[1].alternatives[0].netPrice</c>; the places count from zero.</summary>
/// <param name="Alternative">Null for the main line itself.</param>
public sealed partial record QuoteLinePath(int Line, int? Alternative, string Field)
{
    /// <summary>"Satır 2 (alternatif)".</summary>
    public string Name => $"Satır {Line + 1}{(Alternative is null ? null : " (alternatif)")}";

    /// <summary>Null for a field of no line.</summary>
    public static QuoteLinePath? Read(string field) => LineField().Match(field) is { Success: true } path
        ? new(Number(path.Groups["line"]), path.Groups["other"] is { Success: true } other ? Number(other) : null, path.Groups["name"].Value)
        : null;

    private static int Number(Group digits) => int.Parse(digits.Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^lines\[(?<line>\d{1,4})\](?:\.alternatives\[(?<other>\d{1,4})\])?(?:\.(?<name>\w+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex LineField();
}
