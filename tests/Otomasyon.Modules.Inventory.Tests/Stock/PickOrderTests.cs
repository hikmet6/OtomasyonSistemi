using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Tests.Stock;

public sealed class PickOrderTests
{
    private static readonly Guid Here = Guid.NewGuid();
    private static readonly Guid There = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 7);

    [Fact]
    public void Open_goods_received_today_go_before_boxed_goods_from_last_year()
    {
        var boxedOld = Candidate("AA01", priority: 6, received: Today.AddYears(-1));
        var openNew = Candidate("AA02", priority: 1, received: Today);

        var order = PickOrder.Sort([boxedOld, openNew], Here);

        Assert.Equal([openNew, boxedOld], order);
    }

    [Fact]
    public void Within_one_condition_the_older_receipt_goes_first()
    {
        var newer = Candidate("AA01", priority: 6, received: Today);
        var older = Candidate("AA02", priority: 6, received: Today.AddDays(-30));

        Assert.Equal([older, newer], PickOrder.Sort([newer, older], Here));
    }

    [Fact]
    public void On_the_same_date_a_shelf_goes_before_incoming()
    {
        var incoming = Candidate(BinAreas.IncomingCode, kind: BinKind.Incoming);
        var shelf = Candidate("ZZ99");

        Assert.Equal([shelf, incoming], PickOrder.Sort([incoming, shelf], Here));
    }

    [Fact]
    public void Of_a_documents_areas_Gidecekler_is_emptied_before_Ayrilanlar_whatever_the_condition_or_date()
    {
        var setAside = Candidate(BinAreas.ReservedCode, priority: 1, received: Today.AddYears(-1), kind: BinKind.Reserved);
        var picked = Candidate(BinAreas.OutgoingCode, priority: 6, received: Today, kind: BinKind.Outgoing);

        Assert.Equal([picked, setAside], PickOrder.Sort([setAside, picked], Here));
    }

    /// <summary>T2-05, K7: the whole shelf goes last at its location, whatever lies on it, but it is still there when nothing else is.</summary>
    [Fact]
    public void A_shelf_waiting_for_its_count_goes_last_at_its_location_whatever_the_condition_or_date()
    {
        var pending = Candidate("AA01", priority: 1, received: Today.AddYears(-1)) with { CountPending = true };
        var boxedNew = Candidate("ZZ99", priority: 6, received: Today);
        var incoming = Candidate(BinAreas.IncomingCode, received: Today, kind: BinKind.Incoming);
        var elsewhere = Candidate("AA01", priority: 1, received: Today.AddYears(-2), branch: There);

        Assert.Equal([boxedNew, incoming, pending, elsewhere], PickOrder.Sort([elsewhere, pending, incoming, boxedNew], Here));
    }

    [Fact]
    public void Then_bins_go_in_natural_code_order()
    {
        var aa10 = Candidate("AA10");
        var aa2 = Candidate("AA2");
        var ab1 = Candidate("AB1");

        Assert.Equal([aa2, aa10, ab1], PickOrder.Sort([ab1, aa10, aa2], Here));
    }

    [Fact]
    public void The_preferred_location_goes_first_whatever_the_condition()
    {
        var elsewhere = Candidate("AA01", priority: 1, received: Today.AddYears(-2), branch: There);
        var here = Candidate("AA01", priority: 6, received: Today);

        Assert.Equal([here, elsewhere], PickOrder.Sort([elsewhere, here], Here));
    }

    [Fact]
    public void The_order_holds_under_the_turkish_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            var i1 = Candidate("I1");
            var ii = Candidate("II");
            var h = Candidate("H9");

            Assert.Equal([h, i1, ii], PickOrder.Sort([ii, i1, h], Here));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Allocating_takes_from_the_first_rows_until_the_quantity_is_met()
    {
        var first = Candidate("AA01", quantity: 3);
        var second = Candidate("AA02", quantity: 4);
        var third = Candidate("AA03", quantity: 10);

        var picks = PickOrder.Allocate([first, second, third], 5m);

        Assert.Equal([(first, 3m), (second, 2m)], picks.Select(p => (p.Candidate, p.Take)));
    }

    [Fact]
    public void Allocating_more_than_there_is_returns_what_there_is()
    {
        var only = Candidate("AA01", quantity: 3);

        var picks = PickOrder.Allocate([only], 5m);

        Assert.Equal(3m, picks.Sum(p => p.Take));
    }

    private static PickCandidate Candidate(
        string code, int priority = 6, DateOnly? received = null, BinKind kind = BinKind.Shelf, Guid? branch = null, decimal quantity = 10m) =>
        new(Guid.NewGuid(), Guid.NewGuid(), branch ?? Here, Guid.NewGuid(), kind, NaturalCode.SortKey(code), code,
            Guid.NewGuid(), received ?? Today, Guid.NewGuid(), priority, quantity, DocumentRef.None);
}
