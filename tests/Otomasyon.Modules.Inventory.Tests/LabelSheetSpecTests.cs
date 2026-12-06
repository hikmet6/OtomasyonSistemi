using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Tests;

public sealed class LabelSheetSpecTests
{
    public static TheoryData<string, int> Presets => new()
    {
        { "24", 24 }, { "21", 21 }, { "16", 16 }, { "14", 14 }, { "12", 12 }, { "8", 8 },
    };

    [Theory]
    [MemberData(nameof(Presets))]
    public void Every_ready_sheet_fits_an_a4_page_and_holds_its_count(string key, int perPage)
    {
        var preset = Assert.Single(LabelSheets.All, p => p.Key == key);

        Assert.Null(preset.Spec.Validate());
        Assert.Equal(perPage, preset.Spec.PerPage);
    }

    [Fact]
    public void The_24_label_sheet_fills_the_page_edge_to_edge()
    {
        var sheet = LabelSheets.Find(LabelSheets.DefaultKey)!.Spec;

        Assert.Equal(3, sheet.Columns);
        Assert.Equal(8, sheet.Rows);
        Assert.Equal(140, sheet.LeftOf(2), 3);
        Assert.Equal(297 - 37.125, sheet.TopOf(7), 3);
    }

    [Fact]
    public void Places_labels_from_the_margins_with_the_gaps()
    {
        var sheet = LabelSheets.Find("21")!.Spec;

        Assert.Equal(7.2, sheet.LeftOf(0), 3);
        Assert.Equal(7.2 + 63.5 + 2.5, sheet.LeftOf(1), 3);
        Assert.Equal(15.1 + 38.1, sheet.TopOf(1), 3);
    }

    [Theory]
    [InlineData(3, 8, 71, 37.125, 0, 0, 0, 0, "genişliğine")]
    [InlineData(3, 8, 70, 37.2, 0, 0, 0, 0, "yüksekliğine")]
    [InlineData(2, 7, 99.1, 38.1, 10, 15.1, 2.5, 0, "genişliğine")]
    [InlineData(4, 10, 14, 25, 0, 0, 0, 0, "15 mm")]
    [InlineData(4, 10, 40, 14.9, 0, 0, 0, 0, "15 mm")]
    [InlineData(0, 10, 40, 20, 0, 0, 0, 0, "Sütun")]
    [InlineData(2, 0, 40, 20, 0, 0, 0, 0, "Satır")]
    [InlineData(2, 2, 40, 20, -1, 0, 0, 0, "negatif")]
    public void A_custom_sheet_that_overflows_the_page_or_is_too_small_is_refused(
        int columns, int rows, double width, double height, double left, double top, double columnGap, double rowGap, string hint)
    {
        var message = new LabelSheetSpec(columns, rows, width, height, left, top, columnGap, rowGap).Validate();

        Assert.NotNull(message);
        Assert.Contains(hint, message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("21", "21")]
    [InlineData("eski-30", LabelSheets.DefaultKey)]
    [InlineData(null, LabelSheets.DefaultKey)]
    [InlineData("", LabelSheets.DefaultKey)]
    public void A_saved_sheet_that_is_no_longer_offered_falls_back_to_the_default_sheet(string? saved, string expected) =>
        Assert.Equal(expected, LabelSheets.FindOrDefault(saved).Key);
}
