using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>What the putaway screens decide without a server (T2-02 fix round): which signals concern them, where the new-list form starts, what the scan panel offers and says.</summary>
public sealed class PutawayScreenTests
{
    private static readonly Guid ListId = Guid.NewGuid();
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();

    private static PutawayLine Line(bool usable, params string[] alternatives) => new(
        Guid.NewGuid(), 1, Product, "RLM-1", "6205", Guid.NewGuid(), "Adet", Guid.NewGuid(), "Kutulu", 10, 0, 10, 10,
        Guid.NewGuid(), "AA01", "AA01", usable, [.. alternatives.Select(a => new PutawayShelf(Guid.NewGuid(), a, 3))], []);

    private static readonly PutawayDetail Detail = new(
        new PutawayListItem(ListId, "RL-000001", Branch, "DEPO", DocumentRef.None, DateTimeOffset.UnixEpoch, null, true, null, null, null, 1, 10, 0, 10, null),
        [Line(true)]);

    private static LiveSignal Stock(Guid product, Guid branch, bool wide = false) => new(LiveTopic.Stock, [product], [], [branch], Guid.NewGuid(), wide);

    [Fact]
    public void The_detail_reads_again_for_its_own_list_and_for_stock_of_its_products_at_its_location()
    {
        Assert.True(PutawayScreen.Concerns(new LiveSignal(LiveTopic.Putaway, [], [], [], ListId), ListId, Detail));
        Assert.True(PutawayScreen.Concerns(LiveSignal.Everything(LiveTopic.Putaway), ListId, Detail));
        Assert.False(PutawayScreen.Concerns(new LiveSignal(LiveTopic.Putaway, [], [], [], Guid.NewGuid()), ListId, Detail));

        // A stock signal names its movement as the document, never the list.
        Assert.True(PutawayScreen.Concerns(Stock(Product, Branch), ListId, Detail));
        Assert.True(PutawayScreen.Concerns(Stock(Guid.NewGuid(), Branch, wide: true), ListId, Detail));
        // Nothing shown (a list that is not there, or not the user's): stock never asks for it again, a putaway signal does.
        Assert.False(PutawayScreen.Concerns(Stock(Guid.NewGuid(), Guid.NewGuid()), ListId, null));
        Assert.False(PutawayScreen.Concerns(Stock(Product, Branch, wide: true), ListId, null));
        Assert.True(PutawayScreen.Concerns(LiveSignal.Everything(LiveTopic.Putaway), ListId, null));
        Assert.False(PutawayScreen.Concerns(Stock(Guid.NewGuid(), Branch), ListId, Detail));
        Assert.False(PutawayScreen.Concerns(Stock(Product, Guid.NewGuid()), ListId, Detail));
    }

    [Fact]
    public void A_receipt_reads_again_for_itself_and_once_it_has_goods_to_shelve_for_their_stock()
    {
        var id = Guid.NewGuid();
        var line = new ReceiptLineDetail(Guid.NewGuid(), 1, Product, "RLM-1", "6205", "Adet", false, null, null, null, 5, 5, 0, "1");
        var receipt = new ReceiptDetail(
            id, "MK-000001", Branch, "DEPO", Guid.NewGuid(), "Tedarikçi", null, new DateOnly(2026, 12, 1), null, ReceiptStatus.Controlled, "Kontrol edildi",
            null, null, null, null, null, null, DateTimeOffset.UnixEpoch, null, "1", false, false, false, [line], [])
        { Shelving = ShelvingState.Waiting };

        Assert.True(PutawayScreen.ReceiptConcerns(new LiveSignal(LiveTopic.Receiving, [], [], [], id), id, receipt));
        Assert.True(PutawayScreen.ReceiptConcerns(LiveSignal.Everything(LiveTopic.Receiving), id, receipt));
        Assert.False(PutawayScreen.ReceiptConcerns(new LiveSignal(LiveTopic.Receiving, [], [], [], Guid.NewGuid()), id, receipt));

        // A shelving of its goods, and one taken back once it was all shelved.
        Assert.True(PutawayScreen.ReceiptConcerns(Stock(Product, Branch), id, receipt));
        Assert.True(PutawayScreen.ReceiptConcerns(Stock(Product, Branch), id, receipt with { Shelving = ShelvingState.Shelved }));
        Assert.False(PutawayScreen.ReceiptConcerns(Stock(Guid.NewGuid(), Branch), id, receipt));
        Assert.False(PutawayScreen.ReceiptConcerns(Stock(Product, Guid.NewGuid()), id, receipt));

        // Before the control stock says nothing about it, and its forms may be open.
        Assert.False(PutawayScreen.ReceiptConcerns(Stock(Product, Branch), id, receipt with { Shelving = ShelvingState.NothingToShelve }));
        // An order opened for its product: "bekleyen sipariş" on the receipt, before the control too (T2-03).
        Assert.True(PutawayScreen.ReceiptConcerns(new LiveSignal(LiveTopic.Reservations, [Product], [], [Branch], Guid.NewGuid()), id, receipt with { Shelving = ShelvingState.NothingToShelve }));
        Assert.False(PutawayScreen.ReceiptConcerns(new LiveSignal(LiveTopic.Reservations, [Guid.NewGuid()], [], [Branch], Guid.NewGuid()), id, receipt));
        Assert.False(PutawayScreen.ReceiptConcerns(Stock(Product, Branch), id, null));
    }

    [Fact]
    public void The_receipt_s_link_carries_its_location_and_the_form_starts_there()
    {
        var (receipt, elsewhere) = (Guid.NewGuid(), Guid.NewGuid());

        Assert.Equal($"/raflama/yeni?kaynakTuru=4&kaynakNo={receipt}&lokasyon={Branch}", PutawayTexts.NewFor(new DocumentRef(DocumentKind.GoodsReceipt, receipt), Branch));
        Assert.Equal((Branch, null), PutawayScreen.StartAt(Branch, [elsewhere, Branch], remembered: elsewhere));
        Assert.Equal((null, PutawayTexts.NoOperate), PutawayScreen.StartAt(Branch, [elsewhere], remembered: elsewhere));
        Assert.Equal((elsewhere, null), PutawayScreen.StartAt(null, [Branch, elsewhere], remembered: elsewhere));
        Assert.Equal((Branch, null), PutawayScreen.StartAt(null, [Branch, elsewhere], remembered: null));
        Assert.Equal((null, null), PutawayScreen.StartAt(null, [], remembered: null));
    }

    [Fact]
    public void Locations_that_could_not_be_read_are_said_so_and_are_not_taken_for_no_permission()
    {
        const string failed = "Sunucuya ulaşılamadı.";

        Assert.Equal((null, failed), PutawayScreen.StartAt(Branch, null, remembered: null, failed));
        Assert.Equal((null, failed), PutawayScreen.StartAt(null, null, remembered: Branch, failed));

        Assert.True(new OperableBranches(null).Allows(Branch));
        Assert.True(new OperableBranches([Branch]).Allows(Branch));
        Assert.False(new OperableBranches([Guid.NewGuid()]).Allows(Branch));
        Assert.False(new OperableBranches([]).Allows(Branch));
    }

    [Fact]
    public void The_pages_of_a_document_ask_for_the_right_to_work_at_its_location()
    {
        static OperableBranches Read(params BinBranchSummary[] seen) => OperableBranches.Of(ApiResult<IReadOnlyList<BinBranchSummary>>.Success(seen));
        var shop = new BinBranchSummary(Branch, "MAGAZA", "Mağaza", CanOperate: true, 1, 1);

        Assert.True(Read(shop).Allows(Branch));
        Assert.False(Read(shop with { CanOperate = false }).Allows(Branch));
        Assert.False(Read().Allows(Branch));
        Assert.True(OperableBranches.Of(ApiResult<IReadOnlyList<BinBranchSummary>>.Failed(["Sunucuya ulaşılamadı."])).Allows(Branch));
    }

    [Fact]
    public void A_shelf_read_again_reaches_the_form_when_its_count_ended()
    {
        var counted = new BinInfo(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true, CountLocked: true);

        Assert.True(BinInput.IsNews(counted, counted with { CountLocked = false }));
        Assert.True(BinInput.IsNews(null, counted));
        Assert.True(BinInput.IsNews(counted, null));
        Assert.False(BinInput.IsNews(counted, counted with { }));
        Assert.False(BinInput.IsNews(null, null));
    }

    /// <summary>Two readings of a shelf nobody changed bring two arrays; a save that changed nothing the form shows is no news either.</summary>
    [Fact]
    public void The_same_shelf_read_twice_is_no_news()
    {
        var held = new BinInfo(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true, RowVersion: [1, 2, 3, 4, 5, 6, 7, 8]);

        Assert.False(BinInput.IsNews(held, held with { RowVersion = [1, 2, 3, 4, 5, 6, 7, 8] }));
        Assert.False(BinInput.IsNews(held, held with { RowVersion = [8, 7, 6, 5, 4, 3, 2, 1] }));
        Assert.True(BinInput.IsNews(held, held with { RowVersion = [1, 2, 3, 4, 5, 6, 7, 8], IsActive = false }));
    }

    [Fact]
    public void The_scan_panel_offers_the_stored_shelf_only_while_it_can_be_used_else_the_first_current_one()
    {
        Assert.Equal("AA01", PutawayScreen.ShelfToOffer(Line(usable: true, "BB01")));
        Assert.Equal("BB01", PutawayScreen.ShelfToOffer(Line(usable: false, "BB01", "CC01")));
        Assert.Null(PutawayScreen.ShelfToOffer(Line(usable: false)));
        Assert.Null(PutawayScreen.ShelfToOffer(null));
    }

    [Fact]
    public void A_counted_shelf_is_refused_before_Rafla()
    {
        var shelf = new BinInfo(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true);

        Assert.Null(PutawayScreen.ShelfProblem(null));
        Assert.Null(PutawayScreen.ShelfProblem(shelf));
        Assert.Equal(PutawayTexts.CountedShelf, PutawayScreen.ShelfProblem(shelf with { CountLocked = true }));
    }

    [Fact]
    public void A_closed_list_says_how_it_closed_in_plain_turkish()
    {
        Assert.Equal("Liste tamamlandı.", PutawayTexts.ClosedNotice(PutawayCloseKind.Completed));
        Assert.Equal("Liste kapandı: Gelenler'de mal kalmadı.", PutawayTexts.ClosedNotice(PutawayCloseKind.NothingLeft));
        Assert.Equal("Liste kapatıldı.", PutawayTexts.ClosedNotice(PutawayCloseKind.ByUser));
    }
}
