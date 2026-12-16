using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Tests.Operations;

/// <summary>A reason's fields, its text in the ledger and the starting list (issue 11).</summary>
public sealed class StockReasonRulesTests
{
    [Theory]
    [InlineData("", StockReasonScope.Waste, 0, "name")]
    [InlineData("  ", StockReasonScope.Waste, 0, "name")]
    [InlineData("̧́", StockReasonScope.Waste, 0, "name")]
    [InlineData("Kırık", (StockReasonScope)99, 0, "scope")]
    [InlineData("Kırık", StockReasonScope.Waste, -1, "sortOrder")]
    [InlineData("Kırık", StockReasonScope.Waste, 10000, "sortOrder")]
    public void A_broken_field_is_named(string name, StockReasonScope scope, int sortOrder, string field)
    {
        var problem = StockReasonRules.Check(new SaveStockReasonRequest(name, scope, SortOrder: sortOrder));

        Assert.Equal(field, problem?.Field);
    }

    [Fact]
    public void A_name_of_eighty_characters_is_fine_and_one_more_is_not()
    {
        Assert.Null(StockReasonRules.Check(new SaveStockReasonRequest(new string('a', 80), StockReasonScope.Waste)));
        Assert.Equal("name", StockReasonRules.Check(new SaveStockReasonRequest(new string('a', 81), StockReasonScope.Waste))?.Field);
    }

    [Fact]
    public void Names_are_unique_regardless_of_case_and_Turkish_letters_whatever_the_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal(StockReasonRules.Key("KIRIK / HASARLI"), StockReasonRules.Key("kırık / hasarlı"));
            Assert.Equal(StockReasonRules.Key("İade"), StockReasonRules.Key("iade"));
            Assert.Equal(StockReasonRules.Key("Diğer"), StockReasonRules.Key("DİĞER"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void The_ledger_text_is_the_name_with_the_note_after_a_colon()
    {
        Assert.Equal("Kayıp", StockReasonRules.Text("Kayıp", null));
        Assert.Equal("Kayıp", StockReasonRules.Text(" Kayıp ", "  "));
        Assert.Equal("Diğer: kutu ıslanmış", StockReasonRules.Text("Diğer", " kutu ıslanmış "));
    }

    [Fact]
    public void A_reason_that_requires_a_note_refuses_none_and_a_text_over_two_hundred_is_refused_not_cut()
    {
        Assert.Equal("note", StockReasonRules.CheckNote(requiresNote: true, "Diğer", " ")?.Field);
        Assert.Null(StockReasonRules.CheckNote(requiresNote: true, "Diğer", "ıslak"));
        Assert.Null(StockReasonRules.CheckNote(requiresNote: false, "Kayıp", null));
        Assert.Null(StockReasonRules.CheckNote(requiresNote: false, "Diğer", new string('x', 200 - "Diğer: ".Length)));
        Assert.Equal("note", StockReasonRules.CheckNote(requiresNote: false, "Diğer", new string('x', 201 - "Diğer: ".Length))?.Field);
    }

    [Fact]
    public void The_starting_list_covers_six_scopes_and_each_ends_with_Diger_which_needs_a_note()
    {
        Assert.Equal(
            [StockReasonScope.Waste, StockReasonScope.Correction, StockReasonScope.Damage, StockReasonScope.Adjustment, StockReasonScope.CountDifference, StockReasonScope.Reversal],
            StockReasonRules.Seed.Select(s => s.Scope).Distinct());
        foreach (var scope in StockReasonRules.Seed.GroupBy(s => s.Scope))
        {
            var last = scope.Last();
            Assert.Equal(("Diğer", true), (last.Name, last.RequiresNote));
            Assert.All(scope.SkipLast(1), s => Assert.False(s.RequiresNote));
        }

        Assert.Equal(
            ["Kırık / hasarlı", "Paslanma / bozulma", "Kayıp", "Numune / deneme", "Diğer"],
            StockReasonRules.Seed.Where(s => s.Scope == StockReasonScope.Waste).Select(s => s.Name));
        Assert.Equal(
            ["Rafta bulundu, sistemde yoktu", "Açılış stoğunda eksik kalmıştı", "Diğer"],
            StockReasonRules.Seed.Where(s => s.Scope == StockReasonScope.Adjustment).Select(s => s.Name));
        Assert.Equal(
            ["Yanlış girildi", "Mükerrer kayıt", "Diğer"],
            StockReasonRules.Seed.Where(s => s.Scope == StockReasonScope.Reversal).Select(s => s.Name));
    }
}
