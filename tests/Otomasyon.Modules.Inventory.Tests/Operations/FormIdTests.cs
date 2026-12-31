using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Distribution;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Putaway;
using Otomasyon.Modules.Inventory.Receiving;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Tests.Operations;

/// <summary>
/// The id a document gets from its form's key, as a fixed value per document. These ids are stored: another value for the same
/// key would open a second document for a form that was already sent, so a failure here is never fixed by changing the value.
/// </summary>
public sealed class FormIdTests
{
    private const string Key = "form-Ğ-1";
    private static readonly Guid Company = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Fact]
    public void A_key_gives_the_id_it_always_gave()
    {
        Assert.Equal(Guid.Parse("ed5f3698-8dd6-6660-ac73-d73ae72899fe"), CountRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("4b5f8396-2994-e6fd-0b03-fe5909db2943"), CountRoundRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("008d898f-92e9-f497-06b0-f4c3accb0d6f"), DistributionListRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("2de9bc81-f610-95f4-cd64-78b80b2adbab"), ReservationRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("c7bf1744-a859-fee5-3d27-fc9e8da9667c"), PickRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("67279fd5-57f8-26d3-74b5-03c80cbcd45b"), PickRules.FetchIdFor(Company, Key));
        Assert.Equal(Guid.Parse("61a5a578-5fca-61f0-35e5-8498c99feb35"), ShelfMissRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("e55aa528-3040-3486-6172-bb5bde516741"), PutawayRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("c0929f56-ff18-86ad-324c-19df48efc1d6"), ReceiptRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("8c06f0ce-2906-96a9-eaf3-9238adb6815f"), TransferRules.IdFor(Company, Key));
        Assert.Equal(Guid.Parse("904661cf-0d6a-27f2-b6aa-86378d49831c"), TransferRules.FetchIdFor(Company, Key));
        Assert.Equal(Guid.Parse("a78af57a-8d02-7aa7-e9a7-1709707d6dd1"), TransferRules.SurplusIdFor(Company, Key));
    }
}
