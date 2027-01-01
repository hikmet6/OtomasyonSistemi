using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The query strings of the lists that have an Excel file, letter for letter with every filter set: what the list asks for and
/// what "Excel'e aktar" sends name the same filters, so the file holds what the screen shows. Pure.
/// </summary>
public sealed class ListFilterTests
{
    private const string Typed = " Çı&=+ 01/ ";
    private const string Text = "%C3%87%C4%B1%26%3D%2B%2001%2F";

    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Bin = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 11, 3);
    private static readonly DateOnly To = new(2026, 12, 31);

    [Fact]
    public void Shelf_counts()
    {
        var query = new CountListQuery(CountState.Pending, Branch, Typed, 100, 50, Bin);

        Assert.Equal($"state=pending&skip=100&take=50&branchId={Branch}&q={Text}&binId={Bin}", query.ToQueryString());
        Assert.Equal($"state=pending&branchId={Branch}&q={Text}&binId={Bin}", query.Filters());
        Assert.Equal("state=open", new CountListQuery(Code: "  ").Filters());
    }

    [Fact]
    public void Count_differences()
    {
        var query = new CountDifferenceQuery(Branch, From, To, Product, Bin, 200, 100);
        var filters = $"branchId={Branch}&from=2026-11-03&to=2026-12-31&productId={Product}&binId={Bin}";

        Assert.Equal("skip=200&take=100&" + filters, query.ToQueryString());
        Assert.Equal(filters, query.Filters());
        Assert.Null(new CountDifferenceQuery().Filters());
    }

    [Fact]
    public void Goods_not_found()
    {
        var query = new MissingQuery(Branch, From, To, Product, Bin, ShelfMissState.Counted, 200, 100);
        var filters = $"branchId={Branch}&from=2026-11-03&to=2026-12-31&productId={Product}&binId={Bin}&state=counted";

        Assert.Equal("skip=200&take=100&" + filters, query.ToQueryString());
        Assert.Equal(filters, query.Filters());
        Assert.Equal(("skip=0&take=100", null), (new MissingQuery().ToQueryString(), new MissingQuery().Filters()));
    }

    [Fact]
    public void Delivery_slips()
    {
        var query = new DeliveryNoteQuery(Branch, Party, DeliveryNoteSource.Counter, Typed, From, To, 50, 50, MissingRate: true);
        var filters = $"branchId={Branch}&partyId={Party}&source=counter&q={Text}&from=2026-11-03&to=2026-12-31&missingRate=true";

        Assert.Equal("skip=50&take=50&" + filters, query.ToQueryString());
        Assert.Equal(filters, query.Filters());
        Assert.Null(new DeliveryNoteQuery(Code: "  ").Filters());
    }

    /// <summary>The file names the type after the text, the list before it.</summary>
    [Fact]
    public void Orders()
    {
        var query = new OrderListQuery(OrderState.Arrived, Branch, Party, Typed, 50, 50, CustomerOrderType.Order);

        Assert.Equal($"state=arrived&skip=50&take=50&branchId={Branch}&partyId={Party}&type=Order&q={Text}", query.ToQueryString());
        Assert.Equal($"state=arrived&branchId={Branch}&partyId={Party}&q={Text}&type=Order", query.Filters());
        Assert.Equal("state=open", new OrderListQuery(Code: "  ").Filters());
    }

    /// <summary>The file is told that Ayrılanlar does not count, the list only that it does.</summary>
    [Fact]
    public void Outgoing_goods()
    {
        var query = new OutgoingQuery(Branch, Party, true, Typed, 50, 50);
        var filters = $"branchId={Branch}&partyId={Party}&includeReserved=true&q={Text}";

        Assert.Equal("skip=50&take=50&" + filters, query.ToQueryString());
        Assert.Equal(filters, query.Filters());
        Assert.Equal(("skip=0&take=50", "includeReserved=false"), (new OutgoingQuery(Code: "  ").ToQueryString(), new OutgoingQuery(Code: "  ").Filters()));
    }

    [Fact]
    public void Pick_lists()
    {
        var query = new PickListQuery(PickListState.Closed, Branch, Typed, 50, 50);

        Assert.Equal($"state=closed&skip=50&take=50&branchId={Branch}&q={Text}", query.ToQueryString());
        Assert.Equal($"state=closed&branchId={Branch}&q={Text}", query.Filters());
        Assert.Equal("state=open", new PickListQuery(Code: "  ").Filters());
    }

    [Fact]
    public void Putaway_lists()
    {
        var query = new PutawayListQuery(PutawayState.Closed, Branch, Product, Typed, 50, 50);

        Assert.Equal($"state=closed&skip=50&take=50&branchId={Branch}&productId={Product}&q={Text}", query.ToQueryString());
        Assert.Equal($"state=closed&branchId={Branch}&productId={Product}&q={Text}", query.Filters());
        Assert.Equal("state=open", new PutawayListQuery(Code: "  ").Filters());
    }

    [Fact]
    public void Goods_receipts()
    {
        var query = new ReceiptListQuery(ReceiptState.Awaiting, Branch, Party, From, To, Product, Typed, 50, 50);
        var filters = $"branchId={Branch}&supplierId={Party}&from=2026-11-03&to=2026-12-31&productId={Product}&q={Text}";

        Assert.Equal("state=awaiting&skip=50&take=50&" + filters, query.ToQueryString());
        Assert.Equal("state=awaiting&" + filters, query.Filters());
        Assert.Equal("state=open", new ReceiptListQuery(Text: "  ").Filters());
    }

    [Fact]
    public void Discrepancies()
    {
        var query = new DiscrepancyQuery(DiscrepancyState.Decided, Branch, DiscrepancyType.Excess, Party, From, To, Product, 50, 50);
        var filters = $"branchId={Branch}&type=Excess&supplierId={Party}&from=2026-11-03&to=2026-12-31&productId={Product}";

        Assert.Equal("state=decided&skip=50&take=50&" + filters, query.ToQueryString());
        Assert.Equal("state=decided&" + filters, query.Filters());
        Assert.Equal("state=open", new DiscrepancyQuery().Filters());
    }

    [Fact]
    public void Transfers()
    {
        var query = new TransferQuery(TransferState.Preparing, TransferDirection.Out, Branch, Typed, 50, 50);

        Assert.Equal($"state=preparing&direction=out&skip=50&take=50&branchId={Branch}&q={Text}", query.ToQueryString());
        Assert.Equal($"state=preparing&direction=out&branchId={Branch}&q={Text}", query.Filters());
        Assert.Equal("state=open&direction=all", new TransferQuery(Code: "  ").Filters());
        Assert.Equal($"skip=50&take=50&branchId={Branch}&q={Text}", new OutgoingTransferQuery(Branch, Typed, 50, 50).ToQueryString());
    }

    /// <summary>The file names the kind after the location, the list first.</summary>
    [Fact]
    public void Cards_outside_their_levels()
    {
        var query = new MinMaxQuery(MinMaxKind.Above, Branch, Typed, 50, 50);

        Assert.Equal($"kind=above&skip=50&take=50&branchId={Branch}&q={Text}", query.ToQueryString());
        Assert.Equal($"branchId={Branch}&kind=above&q={Text}", query.Filters());
        Assert.Equal("kind=below", new MinMaxQuery(Text: "  ").Filters());
    }
}
