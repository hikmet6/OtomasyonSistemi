using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties.Tests;

/// <summary>Setting a party title fills its folded search key, clamped to the column length.</summary>
public sealed class PartySearchKeyTests
{
    [Fact]
    public void A_party_title_fills_its_search_key() =>
        Assert.Equal("ISTANBUL RULMAN SAHIN", new Party { Title = "İSTANBUL Rulman Şahin" }.TitleSearchKey);

    [Fact]
    public void A_key_that_would_outgrow_its_column_is_clamped() =>
        Assert.True(new Party { Title = string.Concat(Enumerable.Repeat("\U0001D15E", 100)) }.TitleSearchKey.Length <= PartyRules.TitleLength);
}
