using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using Otomasyon.Web.Ui.Layout;

namespace Otomasyon.IntegrationTests;

/// <summary>Which filter chip stands out (T2-06, B-1): the chosen one, wherever it stands and whatever colour the others have.</summary>
public sealed partial class FacetChipTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Only_the_chosen_chip_is_filled(int chosen)
    {
        await using var screen = ComponentRenderer.Create();
        RenderFragment chips = tree =>
        {
            foreach (var (value, color) in new[] { (1, Color.Default), (2, Color.Error), (3, Color.Default) })
            {
                tree.OpenComponent<FacetChip<int>>(0);
                tree.AddAttribute(1, nameof(FacetChip<int>.Value), value);
                tree.AddAttribute(2, nameof(FacetChip<int>.Color), color);
                tree.AddAttribute(3, nameof(FacetChip<int>.ChildContent), (RenderFragment)(text => text.AddContent(0, $"Chip {value}")));
                tree.CloseComponent();
            }
        };
        var root = await screen.ShowAsync<FacetChips<int>>(new()
        {
            [nameof(FacetChips<int>.Selected)] = chosen,
            [nameof(FacetChips<int>.SelectedChanged)] = EventCallback.Factory.Create<int>(this, _ => { }),
            [nameof(FacetChips<int>.ChildContent)] = chips,
        });

        var html = await screen.HtmlAsync(root);
        var drawn = Chip().Matches(html).Select(m => (Filled: m.Value.Contains("mud-chip-filled", StringComparison.Ordinal), Outlined: m.Value.Contains("mud-chip-outlined", StringComparison.Ordinal),
            Primary: m.Value.Contains("mud-chip-color-primary", StringComparison.Ordinal))).ToList();
        Assert.True(Enumerable.Range(1, 3).Select(i => (i == chosen, i != chosen, i == chosen)).SequenceEqual(drawn), html);
        Assert.Contains("mud-chip-color-error", chosen == 2 ? "mud-chip-color-error" : html, StringComparison.Ordinal);
    }

    /// <summary>A set of chips to choose one from goes through the shared one; on its own the library marks the wrong ones.</summary>
    [Fact]
    public void Every_single_choice_of_chips_is_the_shared_one()
    {
        var own = Directory.EnumerateFiles(RepoFiles.WebUi, "*.razor", System.IO.SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .Where(f => Choice().IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName);

        Assert.Equal(["FacetChips.razor"], own);
    }

    [GeneratedRegex("""class="mud-chip [^"]*""")]
    private static partial Regex Chip();

    [GeneratedRegex("""<MudChipSet\b[^>]*SelectionMode="SelectionMode\.SingleSelection""")]
    private static partial Regex Choice();
}
