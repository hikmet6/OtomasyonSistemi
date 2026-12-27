using System.Text.RegularExpressions;
using MudBlazor;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Where a list opens (T2-04, B-8). The library puts the list's transform side on the box's anchor side, and measures it
/// before it is as narrow as the box: "left" on "center" pushes half of it off a phone's screen, whose browser then widens the
/// page to twice its width and the list can no longer be reached. A list names both sides alike, or none.
/// </summary>
public sealed partial class PopoverOriginTests
{
    [Fact]
    public void A_list_opens_on_the_side_of_the_box_it_hangs_from()
    {
        var askew = Directory.EnumerateFiles(RepoFiles.WebUi, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .Select(f => (File: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .Select(f => (f.File, Named: Origin().Count(f.Text), Aligned: AlignedOrigins().Count(f.Text) * 2))
            .Where(f => f.Named != f.Aligned)
            .Select(f => f.File);

        Assert.Empty(askew);
    }

    /// <summary>The boxes that name nothing rely on the library's own sides; an update that changes them shows here.</summary>
    [Fact]
    public void The_librarys_own_sides_are_alike()
    {
        var (select, search, date) = (new MudSelect<string>(), new MudAutocomplete<string>(), new MudDatePicker());

        Assert.Equal((MudBlazor.Origin.BottomLeft, MudBlazor.Origin.TopLeft), (select.AnchorOrigin, select.TransformOrigin));
        Assert.Equal((MudBlazor.Origin.BottomLeft, MudBlazor.Origin.TopLeft), (search.AnchorOrigin, search.TransformOrigin));
        Assert.Equal((MudBlazor.Origin.BottomLeft, MudBlazor.Origin.TopLeft), (date.AnchorOrigin, date.TransformOrigin));
    }

    [GeneratedRegex(@"\b(?:Anchor|Transform)Origin=")]
    private static partial Regex Origin();

    [GeneratedRegex("""\bAnchorOrigin="Origin\.\w+?(?<side>Left|Center|Right)"\s+TransformOrigin="Origin\.\w+?\k<side>"(?=\s)""")]
    private static partial Regex AlignedOrigins();
}
