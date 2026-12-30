using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.IntegrationTests;

/// <summary>The texts the report screens and files share (issue 15): kinds, documents, "nereden nereye", amounts, addresses. Pure.</summary>
public sealed class MovementTextsTests
{
    private static readonly Guid Id = Guid.Parse("0000000a-1b2c-3d4e-5f60-718293a4b5c6");

    [Fact]
    public void Every_kind_has_a_name_and_the_filter_lists_them_all()
    {
        Assert.Equal(Enum.GetValues<MovementKind>(), MovementTexts.Kinds);
        Assert.All(MovementTexts.Kinds, kind => Assert.False(string.IsNullOrWhiteSpace(MovementTexts.KindName(kind))));
        Assert.Equal(MovementTexts.Kinds.Count, MovementTexts.Kinds.Select(MovementTexts.KindName).Distinct().Count());
        Assert.Equal("Ters hareket", MovementTexts.KindName(MovementKind.Reversal));
        Assert.Equal("Açılış stoğu", MovementTexts.KindName(MovementKind.OpeningBalance));
        Assert.Equal("Toplama", MovementTexts.KindName(MovementKind.Pick));
    }

    [Fact]
    public void A_document_reads_as_kind_and_code_and_an_opening_by_its_short_code()
    {
        Assert.Equal("Ayırma · AYR-000001", MovementTexts.DocumentLabel(DocumentKind.Reservation, Id, "AYR-000001"));
        Assert.Equal("Sayım · SAY-000012", MovementTexts.DocumentLabel(DocumentKind.CountSession, Id, "SAY-000012"));
        Assert.Equal("Açılış aktarımı · 0000000A", MovementTexts.DocumentLabel(DocumentKind.OpeningImport, Id, null));
        Assert.Equal(string.Empty, MovementTexts.DocumentLabel(DocumentKind.None, Guid.Empty, null));
    }

    [Fact]
    public void A_documents_code_is_kept_apart_so_it_does_not_break()
    {
        Assert.Equal(("Müşteri siparişi · ", "MS-000004"), ReportTexts.DocumentParts("Müşteri siparişi · MS-000004"));
        Assert.Equal((string.Empty, string.Empty), ReportTexts.DocumentParts(string.Empty));
    }

    [Fact]
    public void Only_an_order_and_a_count_link_to_their_screen()
    {
        Assert.Equal($"/siparisler/{Id}", MovementTexts.DocumentLink(DocumentKind.Reservation, Id));
        Assert.Equal($"/siparisler/{Id}", MovementTexts.DocumentLink(DocumentKind.CustomerOrder, Id));
        Assert.Equal($"/sayim/{Id}", MovementTexts.DocumentLink(DocumentKind.CountSession, Id));
        Assert.Null(MovementTexts.DocumentLink(DocumentKind.OpeningImport, Id));
        Assert.Null(MovementTexts.DocumentLink(DocumentKind.None, Guid.Empty));
    }

    [Fact]
    public void A_side_names_the_shelf_or_the_area_the_location_and_a_tracked_condition()
    {
        Assert.Equal("AA01 · DEPO1 · Kutulu", MovementTexts.Place("AA01", BinKind.Shelf, "DEPO1", "Kutulu", false));
        Assert.Equal("AA01 · DEPO1", MovementTexts.Place("AA01", BinKind.Shelf, "DEPO1", "Belirtilmemiş", true));
        Assert.Equal("Gelenler · DEPO1", MovementTexts.Place("GELENLER", BinKind.Incoming, "DEPO1", null, true));
        Assert.Equal(
            "Ayrılanlar AYR-000001 · DEPO1",
            MovementTexts.Place("AYRILANLAR", BinKind.Reserved, "DEPO1", null, true, DocumentKind.Reservation, Id, "AYR-000001"));
        Assert.Equal(MovementTexts.None, MovementTexts.Place(null, null, "DEPO1", null, true));
    }

    [Fact]
    public void A_quantity_shows_the_unit_it_was_entered_in()
    {
        Assert.Equal("24 Adet", MovementTexts.Quantity(24, "Adet"));
        Assert.Equal("2 Koli (= 24 Adet)", MovementTexts.Quantity(24, "Adet", 2, "Koli"));
        Assert.Equal("1,5 Metre", MovementTexts.Quantity(1.5m, "Metre", 1.5m, "Metre"));
    }

    [Theory]
    [InlineData(1234, false, "1.234")]
    [InlineData(10_000, true, "10.000+")]
    [InlineData(0, false, "0")]
    public void A_capped_total_says_so(int total, bool capped, string text)
    {
        Assert.Equal(text, ReportTexts.Total(total, capped));
    }

    [Fact]
    public void A_price_shows_its_currency_and_a_foreign_rate()
    {
        Assert.Equal("12,50 TRY", ReportTexts.Price(new ReportPrice(12.5m, "TRY", null)));
        Assert.Equal("2,10 USD · kur 32,4", ReportTexts.Price(new ReportPrice(2.1m, "USD", 32.4m)));
        Assert.Equal("1.250,00 TRY", ReportTexts.Price(new ReportPrice(1250m, "TRY", null)));
        Assert.Equal(MovementTexts.None, ReportTexts.Price(null));
    }

    [Fact]
    public void The_conditions_read_in_the_order_given()
    {
        Assert.Equal(
            "Kutulu 13 · Açık 3",
            ReportTexts.Conditions([new ReportConditionQuantity(Guid.NewGuid(), "Kutulu", 13), new ReportConditionQuantity(Guid.NewGuid(), "Açık", 3)]));
        Assert.Equal(string.Empty, ReportTexts.Conditions([]));
    }

    [Fact]
    public void A_documents_movements_link_carries_its_kind_and_code()
    {
        Assert.Equal("/hareketler?belgeTuru=Reservation&belge=AYR-000001", ReportTexts.DocumentMovements(DocumentKind.Reservation, "AYR-000001"));

        var query = ReportTexts.ReadMovementAddress(ReportTexts.ParseQuery("/hareketler?belgeTuru=CountSession&belge=SAY-000012"));

        Assert.Equal(new MovementQuery(DocumentKind: DocumentKind.CountSession, Document: "SAY-000012"), query);
    }

    [Fact]
    public void The_movement_address_holds_every_filter_but_not_the_view()
    {
        var query = new MovementQuery(
            Guid.NewGuid(), new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 16), Guid.NewGuid(), Guid.NewGuid(), DocumentKind.Reservation,
            Guid.NewGuid(), "AYR-000001", Guid.NewGuid(), Guid.NewGuid(), MovementKind.Deliver);

        var address = ReportTexts.MovementAddress(query);
        var read = ReportTexts.ReadMovementAddress(ReportTexts.ParseQuery(address));

        Assert.Equal(query, read);
        Assert.DoesNotContain("gorunum", address, StringComparison.Ordinal);
        Assert.Equal("/hareketler", ReportTexts.MovementAddress(new MovementQuery()));
    }

    [Fact]
    public void A_value_the_address_cannot_read_is_left_out()
    {
        var query = ReportTexts.ReadMovementAddress(
            ReportTexts.ParseQuery("/hareketler?lokasyon=xyz&baslangic=16.12.2026&tur=99&belgeTuru=1&urun=&belge=%20"));

        Assert.Equal(new MovementQuery(), query);
    }

    [Fact]
    public void The_api_filters_use_the_api_names()
    {
        var product = Guid.NewGuid();

        Assert.Equal(
            $"from=2026-12-01&productId={product}&documentKind=Reservation&document=AYR-000001&kind=Sale",
            new MovementQuery(From: new DateOnly(2026, 12, 1), ProductId: product, DocumentKind: DocumentKind.Reservation, Document: "AYR-000001", Kind: MovementKind.Sale).Filters());
        Assert.Null(new MovementQuery().Filters());
        Assert.Equal("q=6204&onlyAvailable=true&binKind=Incoming&prefix=A", new StockReportQuery(Text: "6204", OnlyAvailable: true, BinKind: BinKind.Incoming, Prefix: "A").Filters());
    }

    [Fact]
    public void The_stock_address_holds_every_filter_but_not_the_view()
    {
        var query = new StockReportQuery(
            Guid.NewGuid(), Guid.NewGuid(), "6204 2RS", Guid.NewGuid(), Guid.NewGuid(), true, Guid.NewGuid(), BinKind.Reserved, Guid.NewGuid(),
            new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), true, "AB");

        var address = ReportTexts.StockAddress(ReportTexts.StockStatusPath, query);
        var read = ReportTexts.ReadStockAddress(ReportTexts.ParseQuery(address));

        Assert.StartsWith("/stok-durumu?", address, StringComparison.Ordinal);
        Assert.Equal(query, read);
        Assert.Equal("/raf-icerigi", ReportTexts.StockAddress(ReportTexts.BinContentsPath, new StockReportQuery()));
    }

    /// <summary>T2-11: the filters of the sales reports and of the reports beside them come back from their address, "all locations" and "no days" too.</summary>
    [Fact]
    public void The_addresses_of_the_new_reports_hold_every_filter()
    {
        var sales = new SaleReportQuery(
            Guid.NewGuid(), new DateOnly(2026, 10, 2), new DateOnly(2026, 12, 30), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "6004 2RS");
        var idle = new IdleStockQuery(Guid.NewGuid(), 90, Guid.NewGuid(), Guid.NewGuid(), "6004");
        var packaging = new OpenPackagingQuery(Guid.NewGuid(), Guid.NewGuid(), 365, Guid.NewGuid(), Guid.NewGuid(), "6004");
        var expired = new ExpiredReservationQuery(Guid.NewGuid(), Guid.NewGuid());

        Assert.Equal(sales, ReportTexts.ReadSaleAddress(ReportTexts.ParseQuery(ReportTexts.SaleAddress(ReportTexts.SalesByProductPath, sales))));
        Assert.Equal(idle, ReportTexts.ReadIdleAddress(ReportTexts.ParseQuery(ReportTexts.IdleAddress(idle))));
        Assert.Equal(packaging, ReportTexts.ReadPackagingAddress(ReportTexts.ParseQuery(ReportTexts.PackagingAddress(packaging))));
        Assert.Equal(expired, ReportTexts.ReadExpiredAddress(ReportTexts.ParseQuery(ReportTexts.ExpiredAddress(expired))));

        // An address without any filter opens with the defaults, so a list with none says so.
        Assert.Equal("/musteri-urun-satislari?lokasyon=tumu", ReportTexts.SaleAddress(ReportTexts.SalesByCustomerPath, new SaleReportQuery()));
        Assert.Equal(new SaleReportQuery(), ReportTexts.ReadSaleAddress(ReportTexts.ParseQuery("/musteri-urun-satislari?lokasyon=tumu&baslangic=dun&urun=6004")));
    }

    /// <summary>T2-11: the names the reports' API and their Excel files read.</summary>
    [Fact]
    public void The_new_reports_ask_with_the_api_names()
    {
        var id = Guid.NewGuid();
        Assert.Equal(
            $"branchId={id}&from=2026-10-02&to=2026-12-30&partyId={id}&productId={id}&brandId={id}&categoryId={id}&q=6004",
            new SaleReportQuery(id, new DateOnly(2026, 10, 2), new DateOnly(2026, 12, 30), id, id, id, id, "6004").Filters());
        Assert.Equal($"branchId={id}&days=90&brandId={id}&categoryId={id}&q=6004", new IdleStockQuery(id, 90, id, id, "6004").Filters());
        Assert.Equal($"branchId={id}&conditionId={id}&minDays=365&brandId={id}&categoryId={id}&q=6004", new OpenPackagingQuery(id, id, 365, id, id, "6004").Filters());
        Assert.Equal($"branchId={id}&partyId={id}", new ExpiredReservationQuery(id, id).Filters());
        Assert.Null(new SaleReportQuery().Filters());
    }

    [Fact]
    public void Amounts_are_written_per_currency_and_a_member_by_its_brand_as_long_as_that_tells_it_apart()
    {
        Assert.Equal("1.500,00 TRY · 10,50 USD", ReportTexts.Amounts([new("TRY", 1500), new("USD", 10.5m)]));
        Assert.Equal(["—", "—"], [ReportTexts.Amounts([]), ReportTexts.Amounts(null)]);
        Assert.Equal("12 Adet · 3,5 Metre", ReportTexts.Quantities([new("Adet", 12), new("Metre", 3.5m)]));

        SaleGroupMember Member(string designation, string? brand, bool active = true) => new(Guid.NewGuid(), "RLM-1", designation, brand, active, 30);
        SaleGroupMember[] members = [Member("6004 2RS", "SKF"), Member("6004-2RSR", "FAG", active: false), Member("6004 2RSH", "SKF"), Member("6004 DDU", null)];
        Assert.Equal(["SKF 6004 2RS: 30", "FAG: 30 (pasif)", "SKF 6004 2RSH: 30", "6004 DDU: 30"], members.Select(m => ReportTexts.Member(m, members)));
    }

    [Fact]
    public void The_address_the_browser_reports_back_is_the_one_written()
    {
        var written = new Uri(new Uri("https://depo.local/"), ReportTexts.StockAddress(ReportTexts.StockStatusPath, new StockReportQuery(Text: "6204 2RS çelik")));
        var reported = "https://depo.local/stok-durumu?ara=6204%202RS%20%C3%A7elik";

        Assert.NotEqual(reported, written.ToString());
        Assert.True(ReportTexts.SameAddress(reported, written.ToString()));
        Assert.True(ReportTexts.SameAddress(reported, written.AbsoluteUri));
        Assert.False(ReportTexts.SameAddress(reported, "https://depo.local/stok-durumu?ara=6204"));
        Assert.False(ReportTexts.SameAddress(reported, "https://depo.local/raf-icerigi?ara=6204%202RS%20%C3%A7elik"));
        Assert.False(ReportTexts.SameAddress(reported, null));
    }

    [Fact]
    public void A_putaway_list_is_document_seven_named_raflama_and_links_to_its_screen_for_whoever_sees_the_lists()
    {
        static System.Security.Claims.ClaimsPrincipal With(params string[] permissions) =>
            new(new System.Security.Claims.ClaimsIdentity(permissions.Select(p => new System.Security.Claims.Claim(Otomasyon.Web.Ui.Auth.UserClaims.Permission, p)), "Test"));
        var link = MovementTexts.DocumentLink(DocumentKind.PutawayList, Id);

        Assert.Equal(7, (int)DocumentKind.PutawayList);
        Assert.Equal("Raflama · RL-000001", MovementTexts.DocumentLabel(DocumentKind.PutawayList, Id, "RL-000001"));
        Assert.Equal($"/raflama/{Id}", link);
        Assert.Equal(link, ReportTexts.OpenableLink(link, With(PutawayPermissions.View)));
        Assert.Null(ReportTexts.OpenableLink(link, With(InventoryPermissions.MovementsView)));
    }

    [Fact]
    public void A_transfer_links_to_its_screen_for_whoever_sees_the_transfers_and_its_arrival_names_both_locations()
    {
        static System.Security.Claims.ClaimsPrincipal With(params string[] permissions) =>
            new(new System.Security.Claims.ClaimsIdentity(permissions.Select(p => new System.Security.Claims.Claim(Otomasyon.Web.Ui.Auth.UserClaims.Permission, p)), "Test"));
        var link = MovementTexts.DocumentLink(DocumentKind.Transfer, Id);

        Assert.Equal($"/transferler/{Id}", link);
        Assert.Equal(link, ReportTexts.OpenableLink(link, With(TransferPermissions.View)));
        Assert.Null(ReportTexts.OpenableLink(link, With(InventoryPermissions.MovementsView)));
        Assert.Equal("DEPO1", ReportTexts.Location("DEPO1", null));
        Assert.Equal("DEPO1 → DEPO2", ReportTexts.Location("DEPO1", "DEPO2"));
        Assert.Equal(MovementTexts.None, ReportTexts.Location(null, null));
    }

    [Fact]
    public void A_document_links_only_for_a_user_who_may_open_its_screen()
    {
        static System.Security.Claims.ClaimsPrincipal With(params string[] permissions) =>
            new(new System.Security.Claims.ClaimsIdentity(permissions.Select(p => new System.Security.Claims.Claim(Otomasyon.Web.Ui.Auth.UserClaims.Permission, p)), "Test"));
        var reservation = MovementTexts.DocumentLink(DocumentKind.Reservation, Id);
        var count = MovementTexts.DocumentLink(DocumentKind.CountSession, Id);

        Assert.Equal(reservation, ReportTexts.OpenableLink(reservation, With(InventoryPermissions.ReservationsView)));
        Assert.Null(ReportTexts.OpenableLink(reservation, With(InventoryPermissions.CountsView)));
        Assert.Equal(count, ReportTexts.OpenableLink(count, With(InventoryPermissions.CountsView)));
        Assert.Null(ReportTexts.OpenableLink(count, With()));
        var receipt = MovementTexts.DocumentLink(DocumentKind.GoodsReceipt, Id);
        Assert.Equal(receipt, ReportTexts.OpenableLink(receipt, With(InventoryPermissions.ReceivingView)));
        Assert.Null(ReportTexts.OpenableLink(receipt, With(InventoryPermissions.MovementsView)));
        Assert.Null(ReportTexts.OpenableLink(null, With(InventoryPermissions.ReservationsView)));
    }

    [Theory]
    [InlineData("AA01", BinKind.Shelf, "AA01 rafında")]
    [InlineData(BinAreas.IncomingCode, BinKind.Incoming, "Gelenler'de")]
    [InlineData("GİDECEKLER", BinKind.Outgoing, "Gidecekler'de")]
    [InlineData("AYRILANLAR", BinKind.Reserved, "Ayrılanlar'da")]
    [InlineData("HASARLI", BinKind.Damaged, "Hasarlı'da")]
    [InlineData("YOLDAKİ", BinKind.InTransit, "Yoldaki'de")]
    public void A_place_is_named_in_a_sentence_an_area_by_its_name(string code, BinKind kind, string text) => Assert.Equal(text, MovementTexts.At(code, kind));

    [Fact]
    public void Raf_icerigi_groups_by_bin_in_the_order_given_and_totals_one_unit_only()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        BinContentsReportRow Row(Guid bin, string code, decimal quantity, string unit) => new(
            Guid.Empty, "DEPO1", bin, code, (int)BinKind.Shelf, code, Guid.NewGuid(), "R-1", "6204", unit, null, null, null,
            (int)DocumentKind.None, Guid.Empty, string.Empty, null, quantity);

        var groups = ReportTexts.Groups([Row(a, "AA01", 5, "Adet"), Row(a, "AA01", 7, "Adet"), Row(b, "AA02", 2, "Adet"), Row(b, "AA02", 1.5m, "Metre")]);

        Assert.Equal(["AA01", "AA02"], groups.Select(g => g.First.BinCode));
        Assert.Equal("2 kalem · toplam 12 Adet", ReportTexts.GroupSummary(groups[0].Rows));
        Assert.Equal("2 kalem", ReportTexts.GroupSummary(groups[1].Rows));
    }
}
