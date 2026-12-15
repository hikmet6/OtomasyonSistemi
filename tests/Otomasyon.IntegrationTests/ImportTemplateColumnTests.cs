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
}
