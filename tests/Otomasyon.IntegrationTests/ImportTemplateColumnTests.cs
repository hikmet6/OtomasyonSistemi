using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.SharedKernel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Every registered import template's own columns (review 14, platform N6): the reader gives a folded header to the first
/// column that claims it and drops a clashing alias silently, so no header or alias of a template may fold like another.
/// </summary>
public sealed class ImportTemplateColumnTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task No_template_has_two_headers_or_aliases_that_fold_alike()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var templates = scope.ServiceProvider.GetServices<IImportTemplate>().ToList();

        Assert.NotEmpty(templates);
        foreach (var template in templates)
        {
            var clashes = template.Columns
                .SelectMany(column => column.Aliases.Prepend(column.Header))
                .GroupBy(header => SearchText.Fold(header), StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => string.Join(" = ", group))
                .ToList();
            Assert.True(clashes.Count == 0, $"{template.Key}: {string.Join("; ", clashes)}");
        }
    }

    /// <summary>The symbols a template's texts may use; any other symbol or control character is a slip (a C# "\x27de" is U+27DE).</summary>
    private const string AllowedSymbols = "−×±≤≥↔→€₺°›*+=<>|'";

    [Fact]
    public async Task No_template_text_carries_a_stray_symbol()
    {
        // Issue 13's Kayış Profilleri guide read "poly-V⟞ boş": a "\x27de" escape takes four hex digits (review 14 B3).
        await using var scope = factory.Services.CreateAsyncScope();
        var stray = new List<string>();
        foreach (var template in scope.ServiceProvider.GetServices<IImportTemplate>())
        {
            var texts = template.Columns
                .SelectMany(column => column.Aliases.Concat([column.Header, column.Description, column.Example]))
                .Concat(template.GuideNotes)
                .Append(template.Title);
            stray.AddRange(texts.Where(text => text.Any(IsStray)).Select(text => $"{template.Key}: {text}"));
        }

        Assert.True(stray.Count == 0, string.Join(Environment.NewLine, stray));
    }

    private static bool IsStray(char c) =>
        !AllowedSymbols.Contains(c, StringComparison.Ordinal)
        && char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.MathSymbol or System.Globalization.UnicodeCategory.OtherSymbol
            or System.Globalization.UnicodeCategory.ModifierSymbol or System.Globalization.UnicodeCategory.Control
            or System.Globalization.UnicodeCategory.PrivateUse or System.Globalization.UnicodeCategory.OtherNotAssigned
            or System.Globalization.UnicodeCategory.Surrogate;
}
