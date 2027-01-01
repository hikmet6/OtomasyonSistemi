using System.Text.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the screens read carries the version of its row. Two readings of an unchanged row are equal, as they were before they
/// had one: selections, boxes and "is this news" compare them by value, and an array alone would compare by reference.
/// </summary>
public sealed class VersionedRecordTests
{
    private static readonly Guid Id = Guid.NewGuid();

    private static readonly EquivalentProduct Card = new(Id, "RLM-1", "6205", Id, "6205", true);

    private static readonly Dictionary<string, Func<byte[]?, object>> Reads = new(StringComparer.Ordinal)
    {
        [nameof(BinInfo)] = v => new BinInfo(Id, Id, "DEPO", BinKind.Shelf, "AA01", null, true, true, RowVersion: v),
        [nameof(StorageConditionInfo)] = v => new StorageConditionInfo(Id, "Kutulu", 1, true, false, true, v),
        [nameof(StockReasonInfo)] = v => new StockReasonInfo(Id, "Kırık", StockReasonScope.Waste, false, 1, true, v),
        [nameof(UnitSummary)] = v => new UnitSummary(Id, "Adet", "ad", false, v),
        [nameof(BrandSummary)] = v => new BrandSummary(Id, "SKF", true, v),
        [nameof(BaseCodeAliasSummary)] = v => new BaseCodeAliasSummary(Id, Id, "Rulman", "6806", "61806", BaseCodeAliasKind.Full, null, v),
        [nameof(BaseCodeRuleSummary)] = v => new BaseCodeRuleSummary(Id, Id, "Rulman", "68##", "618##", null, v),
        [nameof(EquivalenceOverrideSummary)] = v => new EquivalenceOverrideSummary(Id, Card, Card, EquivalenceOverrideKind.Equivalent, null, v),
        [nameof(CompanyDetails)] = v => new CompanyDetails("Örnek", "Sanayi Mah.", Logo: new("ab", "image/png"), RowVersion: v),
        [nameof(PartySummary)] = v => new PartySummary(
            Id, "C-000001", "Çelik", PartyKind.Company, null, null, null, null, null, true, false, true, DateTimeOffset.UnixEpoch, null, v),
        [nameof(ContactInfo)] = v => new ContactInfo(Id, Id, "Ali Veli", null, null, null, null, null, true, v),
        [nameof(ActivityInfo)] = v => new ActivityInfo(
            Id, Id, ActivityKind.Phone, DateTimeOffset.UnixEpoch, null, null, "Arandı", DateTimeOffset.UnixEpoch, null, null, null, v),
        [nameof(QuoteRevisionInfo)] = v => Revision(v),
        [nameof(QuoteSettingsInfo)] = v => new QuoteSettingsInfo(15, 20, null, null, "Koşul", null, RowVersion: v),
        [nameof(CustomerDiscountsInfo)] = v => new CustomerDiscountsInfo(10, [new(Id, null, "SKF", 5)], DateTimeOffset.UnixEpoch, "Ayşe", v),
        [nameof(QuoteDetail)] = v => new QuoteDetail(
            Id, "TK-000001", Id, "Çelik", QuoteStatus.Draft, false, null, true, null, null, null, null, null, DateTimeOffset.UnixEpoch, null,
            Revision([9]), [new(1, Day, Day, null, null)], [new(QuoteEventKind.Created, DateTimeOffset.UnixEpoch, null, 1, null)], v),
    };

    private static readonly DateOnly Day = new(2027, 1, 1);

    // Its lists are new ones at every reading.
    private static QuoteRevisionInfo Revision(byte[]? version, string offered = "6205 C3") => new(
        Id, 1, Day, Day, null, null, null, null, null, null, null, false, null, null, null, null, [Line("6205", [Line(offered, [])])], version);

    private static QuoteLineInfo Line(string text, IReadOnlyList<QuoteLineInfo> alternatives) =>
        new(Id, null, null, text, null, 1, Id, "Adet", null, null, 1, "TRY", 20, null, null, false, alternatives);

    public static TheoryData<string> Records => [.. Reads.Keys];

    [Fact]
    public void A_revision_with_another_alternative_is_another() => Assert.NotEqual(Revision([1]), Revision([1], offered: "6205 2RS"));

    [Theory]
    [MemberData(nameof(Records))]
    public void Two_readings_of_an_unchanged_row_are_equal(string record)
    {
        var read = Reads[record];
        var first = read([1, 2, 3]);

        Assert.True(first.Equals(read([1, 2, 3])));
        Assert.Equal(first.GetHashCode(), read([1, 2, 3]).GetHashCode());
        Assert.True(read(null).Equals(read(null)));
        Assert.False(first.Equals(read([1, 2, 4])));
        Assert.False(first.Equals(read(null)));

        // The wire carries it as before.
        var json = JsonSerializer.Serialize(first, first.GetType(), JsonSerializerOptions.Web);
        Assert.Contains("\"rowVersion\":\"AQID\"", json, StringComparison.Ordinal);
        Assert.Equal(first, JsonSerializer.Deserialize(json, first.GetType(), JsonSerializerOptions.Web));
    }
}
