using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Web.Ui.Catalog;

namespace Otomasyon.IntegrationTests;

/// <summary>What the product card says of a full code's base code, and how it groups the equivalents. Pure.</summary>
public sealed class ProductCardTextsTests
{
    private static readonly BaseCodeSummary Sized = new(Guid.NewGuid(), "6204", "6204", Guid.NewGuid(), [new AttributeValue(Guid.NewGuid(), 20, null)]);
    private static readonly BaseCodeSummary Bare = Sized with { Id = Guid.NewGuid(), Code = "6205", CanonicalCode = "6205", Values = [] };
    private static readonly BaseCodeSummary Belt = Bare with
    {
        Id = Guid.NewGuid(), Code = "SPA 1000", CanonicalCode = "SPA1000",
        Belt = new BeltSpecSummary(Guid.NewGuid(), "SPA", default, 1000, default, null, null, null, null, null),
    };

    private static (string Text, Color Color)? Note(DesignationPreview read, BaseCodeSummary? chosen = null) =>
        BaseCodeNotes.Of(read, chosen?.Id, [Sized, Bare, Belt]);

    private static DesignationPreview Read(ParseStatus status, string? baseCode = null, string? canonical = null) =>
        new(status, baseCode, canonical, null, [], null, canonical);

    [Fact]
    public void A_code_no_base_code_was_read_from_asks_for_one_by_hand()
    {
        Assert.Equal(("Tam koddan ana kod okunamadı; gerekiyorsa ana kodu elle seçin (kart Elle işaretlenir).", Color.Warning), Note(Read(ParseStatus.Ambiguous)));
        Assert.Null(Note(Read(ParseStatus.Manual)));
    }

    [Fact]
    public void A_base_code_read_without_certainty_opens_none() =>
        Assert.Equal(
            ("Tam koddan ana kod kesin okunamadı; kart Belirsiz kalır ve kaydedince ana kod açılmaz.", Color.Warning),
            Note(Read(ParseStatus.Ambiguous, "608")));

    [Fact]
    public void A_base_code_chosen_by_hand_only_says_that_it_has_no_dimensions()
    {
        Assert.Equal(("6205 ana kodunun ölçüsü girilmemiş; ölçü aramasında görünmez. Ana Kodlar ekranından girin.", Color.Warning), Note(Read(ParseStatus.Ambiguous), Bare));
        Assert.Equal(("6205 ana kodunun ölçüsü girilmemiş; ölçü aramasında görünmez. Ana Kodlar ekranından girin.", Color.Warning), Note(Read(ParseStatus.Manual), Bare));
        Assert.Null(Note(Read(ParseStatus.Ambiguous), Sized));
        Assert.Null(Note(Read(ParseStatus.Ambiguous), Belt));
    }

    [Fact]
    public void Another_base_code_than_the_chosen_one_is_an_error()
    {
        var read = Read(ParseStatus.Parsed, "6204", "6204");

        Assert.Equal(("Tam kod 6204 ana kodunu gösteriyor; seçilen ana kod 6205. Seçimi kaldırın ya da düzeltin.", Color.Error), Note(read, Bare));
        Assert.Equal(
            ("Tam kod 6204 ana kodunu gösteriyor; seçilen ana kod ?. Seçimi kaldırın ya da düzeltin.", Color.Error),
            Note(read, Bare with { Id = Guid.NewGuid() })); // could not be read
        Assert.Equal(Color.Error, Note(Read(ParseStatus.Parsed, "9999", "9999"), Sized)?.Color); // not there yet: still the choice first
    }

    [Fact]
    public void A_base_code_that_is_not_there_is_opened_on_save() =>
        Assert.Equal(
            ("9999 ana kodu yok; kaydedince açılır. Ölçülerini sonra Ana Kodlar ekranından girin.", Color.Info),
            Note(Read(ParseStatus.Parsed, "9999", "9999")));

    [Fact]
    public void A_base_code_that_is_there_only_says_that_it_has_no_dimensions()
    {
        const string bare = "6205 ana kodunun ölçüsü girilmemiş; ölçü aramasında görünmez. Ana Kodlar ekranından girin.";

        Assert.Equal((bare, Color.Warning), Note(Read(ParseStatus.Parsed, "6205", "6205")));
        Assert.Equal((bare, Color.Warning), Note(Read(ParseStatus.Parsed, "6205", "6205"), Bare));
        Assert.Null(Note(Read(ParseStatus.Parsed, "6204", "6204"), Sized));
        Assert.Null(Note(Read(ParseStatus.Parsed, "SPA 1000", "SPA1000")));
    }

    [Fact]
    public void The_equivalents_are_counted_over_every_list_and_reading_and_one_full_list_means_there_may_be_more()
    {
        static IReadOnlyList<EquivalentProduct> Cards(int count) =>
            [.. Enumerable.Range(0, count).Select(i => new EquivalentProduct(Guid.NewGuid(), $"RLM-{i}", "6204", Guid.NewGuid(), "6204", true))];
        var few = new ProductEquivalents("6204", ParseStatus.Ambiguous, Cards(1), Cards(2), Cards(3), [new EquivalentReading("608 · 2RS", null, Cards(4), Cards(5))]);
        var full = few with { Readings = [new EquivalentReading("608 · 2RS", null, [], Cards(CatalogLists.Equivalents))] };

        Assert.Equal([("Eşdeğer", 1), ("Koşullu", 2), ("Grup", 3)], EquivalentRows.Lists(few).Select(l => (l.Title, l.Rows.Count)));
        Assert.Equal([("Eşdeğer", 4), ("Koşullu", 5)], EquivalentRows.Lists(few.Readings![0]).Select(l => (l.Title, l.Rows.Count)));
        Assert.Equal((15, false), (EquivalentRows.Count(few), EquivalentRows.Cut(few)));
        Assert.True(EquivalentRows.Cut(full));
        Assert.True(EquivalentRows.Cut(few with { Group = Cards(CatalogLists.Equivalents) }));
    }
}
