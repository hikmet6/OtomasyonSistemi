using System.Globalization;

namespace Otomasyon.Web.Ui.Excel;

/// <summary>
/// The query string an "Excel'e aktar" button sends: the list screen's current filters under the names its export source
/// reads (issue 13 fix round, platform I1), so the file holds what the screen shows. A list's own request is written with it
/// too. Empty values are left out.
/// </summary>
public static class ExcelQuery
{
    public static string? Of(params (string Name, object? Value)[] filters)
    {
        var parts = new List<string>();
        foreach (var (name, value) in filters)
        {
            var text = value switch
            {
                null => null,
                string s => string.IsNullOrWhiteSpace(s) ? null : s.Trim(),
                bool flag => flag ? "true" : "false",
                Enum choice => choice.ToString(),
                DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateTime day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString(),
            };

            if (text is not null)
            {
                parts.Add($"{name}={Uri.EscapeDataString(text)}");
            }
        }

        return parts.Count == 0 ? null : string.Join("&", parts);
    }
}
