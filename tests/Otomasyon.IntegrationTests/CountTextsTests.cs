using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>The texts the count screens share (issue 12). Pure.</summary>
public sealed class CountTextsTests
{
    [Theory]
    [InlineData(-2, "Eksik 2")]
    [InlineData(1, "Fazla 1")]
    [InlineData(0, "Aynı")]
    [InlineData(-0.5, "Eksik 0,5")]
    public void A_difference_reads_as_words(decimal difference, string text)
    {
        Assert.Equal(text, CountTexts.Difference(difference));
    }

    [Theory]
    [InlineData(CountStatus.Counting, "Sayılıyor")]
    [InlineData(CountStatus.PendingApproval, "Onay bekliyor")]
    [InlineData(CountStatus.Approved, "Onaylandı")]
    [InlineData(CountStatus.Cancelled, "İptal")]
    public void Every_state_has_its_chip(CountStatus status, string text)
    {
        Assert.Equal(text, CountTexts.Status(status));
    }

    [Theory]
    [InlineData(0, "'ı")]
    [InlineData(1, "'i")]
    [InlineData(2, "'si")]
    [InlineData(3, "'ü")]
    [InlineData(4, "'ü")]
    [InlineData(5, "'i")]
    [InlineData(6, "'sı")]
    [InlineData(7, "'si")]
    [InlineData(8, "'i")]
    [InlineData(9, "'u")]
    [InlineData(10, "'u")]
    [InlineData(12, "'si")]
    [InlineData(20, "'si")]
    [InlineData(30, "'u")]
    [InlineData(40, "'ı")]
    [InlineData(50, "'si")]
    [InlineData(60, "'ı")]
    [InlineData(70, "'i")]
    [InlineData(80, "'i")]
    [InlineData(90, "'ı")]
    [InlineData(100, "'ü")]
    [InlineData(1000, "'i")]
    [InlineData(2000000, "'u")]
    public void The_possessive_follows_the_number_as_it_is_read(long number, string suffix)
    {
        Assert.Equal(suffix, CountTexts.Possessive(number));
    }

    [Theory]
    [InlineData(BinKind.Shelf, "Raftaki her ürünü sayıp ekleyin. Listede olmayan ürünler 0 sayılır.")]
    [InlineData(BinKind.Incoming, "Gelenler'deki ürünleri sayıp ekleyin. Listede olmayan ürünler 0 sayılır. Yalnız raflanmayı bekleyen malı sayın; kontrolü bitmemiş, teslim alınmamış, karar bekleyen ya da siparişe ayrılmış malı saymayın.")]
    [InlineData(BinKind.Damaged, "Hasarlı'daki her şeyi sayın. Listede olmayan ürünler 0 sayılır.")]
    public void The_counter_is_told_what_to_count_and_nothing_of_what_waits_there(BinKind place, string text)
    {
        Assert.Equal(text, CountTexts.BlindBand(place));
    }

    [Fact]
    public void The_approver_sees_what_waits_for_a_decision()
    {
        Assert.Equal("Karar bekliyor: MK-000012, 6204-2RS · RLM-000001 · Açık · 5 Adet",
            CountTexts.Held(new CountHeldGoods(Guid.NewGuid(), "MK-000012", Guid.NewGuid(), "RLM-000001", "6204-2RS", "Açık", 5, "Adet")));
    }

    [Fact]
    public void The_progress_line_counts_the_stocked_shelves()
    {
        Assert.Equal("48 stoklu raftan 12'si sayıldı", CountTexts.Progress(48, 12));
        Assert.Equal("3 stoklu raftan 0'ı sayıldı", CountTexts.Progress(3, 0));
    }

    [Fact]
    public void The_start_question_names_the_shelf_and_its_last_count_but_nothing_on_it()
    {
        Assert.Equal(
            "AA03 rafı sayıma açılacak. Sayım bitip onaylanana kadar bu rafa mal giremez, raftan mal çıkamaz. Son sayım: Hiç sayılmadı.",
            CountTexts.StartQuestion("AA03", null));
        Assert.EndsWith("Son sayım: 04.11.2026.", CountTexts.StartQuestion("AA03", new DateTimeOffset(2026, 11, 3, 22, 30, 0, TimeSpan.Zero)), StringComparison.Ordinal);
        Assert.DoesNotContain("rafa mal giremez", CountTexts.StartQuestion("AA03", null, locksEntry: false), StringComparison.Ordinal);
    }

    [Fact]
    public void Moments_are_written_in_Istanbul_time()
    {
        Assert.Equal("04.11.2026 01:30", CountTexts.Moment(new DateTimeOffset(2026, 11, 3, 22, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void The_approval_texts_leave_out_a_side_with_nothing_on_it()
    {
        // Review 12, platform N9.
        Assert.Equal("2 ürün fazla olarak yazılacak. Onaylanınca raf kilidi kalkar.", CountTexts.ApproveQuestion(0, 2));
        Assert.Equal("1 ürün eksik olarak yazılacak. Onaylanınca raf kilidi kalkar.", CountTexts.ApproveQuestion(1, 0));
        Assert.Equal("Fark kalmadı; sayım fark yazılmadan kapanır. Onaylanınca raf kilidi kalkar.", CountTexts.ApproveQuestion(0, 0));
        Assert.Equal("Sayım onaylandı: 2 ürün fazla yazıldı. Raf kilidi kalktı.", CountTexts.Approved(new ApproveCountResult(Guid.NewGuid(), false, 0, 2)));
        Assert.Equal("Sayım onaylandı; fark yazılmadı. Raf kilidi kalktı.", CountTexts.Approved(new ApproveCountResult(null, false, 0, 0)));
    }

    [Fact]
    public void Goods_that_came_in_since_the_start_are_named_with_their_quantity_and_time()
    {
        // Review 12, platform I2: the approver sees them when entries are let in.
        var entry = new CountEntrySinceStart(Guid.NewGuid(), "RLM-000001", "6204-2RS", 3, "Adet", new DateTimeOffset(2026, 11, 3, 22, 30, 0, TimeSpan.Zero));

        Assert.Equal("6204-2RS · RLM-000001 · 3 Adet · 04.11.2026 01:30", CountTexts.EntrySinceStart(entry));
        Assert.Equal("Sayım başladıktan sonra bu rafa giren mal", CountTexts.EntriesSinceStartTitle());
    }

    [Fact]
    public void The_count_lock_hint_names_entries_only_when_the_setting_locks_them()
    {
        Assert.Equal("Bu raf sayımda; mal girişi ve çıkışı kilitli.", OperationTexts.CountLockedHint(entryLocked: true));
        Assert.Equal("Bu raf sayımda; sayım bitene kadar mal çıkışı kilitli.", OperationTexts.CountLockedHint(entryLocked: false));
    }

    /// <summary>T2-10, K1, K2: an area is named by its name, and is open again as soon as it was counted.</summary>
    [Fact]
    public void An_area_is_spoken_of_by_its_name_and_never_as_a_locked_shelf()
    {
        var approved = new ApproveCountResult(Guid.NewGuid(), false, 0, 2);
        var last = new DateTimeOffset(2026, 11, 3, 22, 30, 0, TimeSpan.Zero);
        Assert.Equal(
            "Gelenler sayıma açılacak. Sayım bitene kadar Gelenler'e mal giremez ve çıkamaz (mal kabul bitirme, transfer teslim alma, raflama). Önce raflayın, kalanı sayın. Yalnız raflanmayı bekleyen malı sayın; kontrolü bitmemiş, teslim alınmamış, karar bekleyen ya da siparişe ayrılmış malı saymayın. Son sayım: 04.11.2026.",
            CountTexts.StartQuestion(BinAreas.IncomingCode, last, place: BinKind.Incoming));
        Assert.Equal(
            "Gelenler sayıma açılacak. Sayım bitene kadar Gelenler'den mal çıkamaz (raflama, toplama). Önce raflayın, kalanı sayın. Yalnız raflanmayı bekleyen malı sayın; kontrolü bitmemiş, teslim alınmamış, karar bekleyen ya da siparişe ayrılmış malı saymayın. Son sayım: Hiç sayılmadı.",
            CountTexts.StartQuestion(BinAreas.IncomingCode, null, locksEntry: false, BinKind.Incoming));
        Assert.Equal(
            "Hasarlı sayıma açılacak. Sayım bitene kadar Hasarlı'ya mal giremez ve çıkamaz (mal kabul bitirme, Hasarlıya al, uyuşmazlık kararı, fire, rafa geri alma). Son sayım: Hiç sayılmadı.",
            CountTexts.StartQuestion(BinAreas.DamagedCode, null, place: BinKind.Damaged));
        Assert.Equal(
            "Hasarlı sayıma açılacak. Sayım bitene kadar Hasarlı'dan mal çıkamaz (uyuşmazlık kararı, fire, rafa geri alma). Son sayım: Hiç sayılmadı.",
            CountTexts.StartQuestion(BinAreas.DamagedCode, null, locksEntry: false, BinKind.Damaged));
        Assert.Equal("Sayım onaylandı: 2 ürün fazla yazıldı.", CountTexts.Approved(approved, BinKind.Incoming));
        Assert.Equal("SAY-000007 · Gelenler · Sayılıyor", CountTexts.Title(new CountListItem(
            Guid.NewGuid(), "SAY-000007", Guid.NewGuid(), "MGZ", Guid.NewGuid(), BinAreas.IncomingCode, CountStatus.Counting, default, null, null, 0, false, null) { BinKind = BinKind.Incoming }));

        foreach (var place in new[] { BinKind.Incoming, BinKind.Damaged })
        {
            string[] texts =
            [
                CountTexts.Sent("X", place), CountTexts.ClosedWithoutDifference(place), CountTexts.EmptyLabel(place), CountTexts.StampChanged(place), CountTexts.SubmitQuestion(0, place),
                CountTexts.ApproveQuestion(0, 0, place), CountTexts.Approved(approved, place), CountTexts.CancelQuestion(place, CountStatus.Counting), CountTexts.CancelQuestion(place, CountStatus.PendingApproval), CountTexts.Cancelled(place), CountTexts.SentBack(place),
                CountTexts.ReturnWarning(place)!, CountTexts.Returned("tekrar", place), CountTexts.MovedSinceTitle(place),
                .. Enum.GetValues<CountStatus>().Where(s => s != CountStatus.Counting).Select(s => CountTexts.ReadOnlyNote(s, place)),
            ];
            Assert.All(texts, text => Assert.DoesNotMatch(@"(?i)\braf|kilitli kalır", text));
        }
    }

    /// <summary>Every sentence that differs for an area, word for word: what is open and what is locked is what people act on.</summary>
    [Theory]
    [InlineData(BinKind.Incoming, "Gelenler", "Gelenler'e", "Gelenler'de")]
    [InlineData(BinKind.Damaged, "Hasarlı", "Hasarlı'ya", "Hasarlı'da")]
    public void What_is_said_of_an_area_is_true_of_it(BinKind place, string name, string into, string at)
    {
        (string Expected, string? Actual)[] texts =
        [
            ($"Sayım gönderildi, onay bekliyor. {name} açıldı.", CountTexts.Sent("X", place)),
            ($"Sayım bitti, onay bekliyor. {name} açıldı.", CountTexts.ReadOnlyNote(CountStatus.PendingApproval, place)),
            ("Sayım onaylandı.", CountTexts.ReadOnlyNote(CountStatus.Approved, place)),
            ($"Sayım iptal edildi; stok değişmedi, {name} açık.", CountTexts.ReadOnlyNote(CountStatus.Cancelled, place)),
            ($"Fark yok; sayım tamamlandı, {name} açıldı.", CountTexts.ClosedWithoutDifference(place)),
            ($"{name} boş", CountTexts.EmptyLabel(place)),
            ($"Hiç satır yok. {name} boşsa işaretleyip gönderin; sistemde orada mal varsa tümü eksik sayılır.", CountTexts.SubmitQuestion(0, place)),
            ("4 satır gönderilecek. Listede olmayan ürünler 0 sayılır.", CountTexts.SubmitQuestion(4, place)),
            ("Sayım, belgedeki mal ya da hareketler siz bakarken değişti; ekran yenilendi. Yeniden kontrol edin.", CountTexts.StampChanged(place)),
            ("1 ürün eksik olarak yazılacak. Fark bugünkü stoğa yazılır; aynı mal sayımdan sonra işlendiyse iki kez düzeltilmiş olur. Emin değilseniz 'Yeniden say' deyin.", CountTexts.ApproveQuestion(1, 0, place)),
            ("Sayım onaylandı; fark yazılmadı.", CountTexts.Approved(new ApproveCountResult(null, false, 0, 0), place)),
            ($"Sayım yeniden sayılmak üzere geri gönderildi; {name} yeniden kilitlendi.", CountTexts.SentBack(place)),
            ($"{name} bu arada açıktı; sayım baştan yapılır. Geri gönderince {name} hemen yeniden kilitlenir: sayım bitene kadar mal giremez ve çıkamaz.", CountTexts.ReturnWarning(place)),
            ($"{name} bu arada açıktı; sayım baştan yapılır. Geri gönderince {name} hemen yeniden kilitlenir: sayım bitene kadar mal çıkamaz.", CountTexts.ReturnWarning(place, locksEntry: false)),
            ($"Onaylayan yeniden sayılmasını istedi: iki kez saydım · {name} bu arada açıktı; baştan sayın.", CountTexts.Returned("iki kez saydım", place)),
            ($"Sayım iptal edilsin mi? Stok değişmez, {name} yeniden açılır; girilen satırlar kayıtta kalır.", CountTexts.CancelQuestion(place, CountStatus.Counting)),
            ($"Sayım iptal edilsin mi? Stok değişmez, {name} açık kalır; girilen satırlar kayıtta kalır.", CountTexts.CancelQuestion(place, CountStatus.PendingApproval)),
            ($"Sayım iptal edildi; {name} açık.", CountTexts.Cancelled(place)),
            ($"Sayım sırasında {into} giren mal", CountTexts.EntriesSinceStartTitle(place)),
            ($"Sayım bittikten sonra {at} bu ürünlerin hareketi", CountTexts.MovedSinceTitle(place)),
            ($"{name} sayımda; mal girişi ve çıkışı kilitli.", OperationTexts.CountLockedHint(entryLocked: true, place)),
            ($"{name} sayımda; sayım bitene kadar mal çıkışı kilitli.", OperationTexts.CountLockedHint(entryLocked: false, place)),
        ];

        Assert.Equal(texts.Select(t => t.Expected), texts.Select(t => t.Actual));
    }

    /// <summary>The counter must not learn that a difference exists: nothing said after the finish names one.</summary>
    [Theory]
    [InlineData(BinKind.Shelf)]
    [InlineData(BinKind.Incoming)]
    [InlineData(BinKind.Damaged)]
    public void The_counter_is_told_of_no_difference(BinKind place) => Assert.All(
        [CountTexts.Sent("AA01", place), CountTexts.ReadOnlyNote(CountStatus.PendingApproval, place), CountTexts.Returned("tekrar", place), CountTexts.BlindBand(place)],
        text => Assert.DoesNotMatch("(?i)fark|eksik|fazla", text));

    [Fact]
    public void The_approver_reads_what_may_be_booked_twice()
    {
        var goods = new CountDocumentGoods(
            new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid()), "MK-000012", CountDocumentState.AwaitingControl, Guid.NewGuid(), "RLM-1", "6205", 10, "Adet");
        Assert.Equal("Bu üründen belgede ya da yolda olan mal", CountTexts.InDocumentsTitle);
        Assert.Equal("Sayılmış ya da yerinden alınmış olabilir; emin değilseniz 'Yeniden say' deyin.", CountTexts.MaybeCounted);
        Assert.Equal("Kontrolü bitmemiş mal kabul · 6205 · RLM-1 · 10 Adet", CountTexts.InDocument(goods));
        Assert.Equal("Kontrolü bitmemiş mal kabul · 6205 · RLM-1 · miktarı girilmemiş", CountTexts.InDocument(goods with { Quantity = 0 }));
        Assert.Equal(
            [
                "Kontrolü bitmemiş mal kabul", "Hasarlı'da, mal kabule bağlı", "Gidecekler'de", "Ayrılanlar'da", "Yolda, buraya geliyor; teslim alınmamış",
                "Buradan gönderildi, karşıda teslim alınmamış", "Fazla geldi, gönderenin kararını bekliyor", "Buradan fazla gitmiş, kararı verilmemiş",
                "Hazırlanıyor, araç çıkışı işaretlenmemiş", "Raflanacak, raflandığı işaretlenmemiş", "Gelenler'den toplanacak, toplandığı işaretlenmemiş",
            ],
            Enum.GetValues<CountDocumentState>().Select(s => CountTexts.InDocument(goods with { State = s }).Split(" · ")[0]));

        var moved = new CountMovedSince(Guid.NewGuid(), "RLM-1", "6205", MovementKind.GoodsReceipt, goods.Document, "MK-000012", true, 2.5m, "Adet", new DateTimeOffset(2026, 11, 3, 22, 30, 0, TimeSpan.Zero));
        Assert.Equal($"04.11.2026 01:30 · 6205 · RLM-1 · {MovementTexts.KindName(MovementKind.GoodsReceipt)} MK-000012 · giren 2,5 Adet", CountTexts.MovedSince(moved));
        Assert.Equal($"04.11.2026 01:30 · 6205 · RLM-1 · {MovementTexts.KindName(MovementKind.Move)} · çıkan 2,5 Adet", CountTexts.MovedSince(moved with { Kind = MovementKind.Move, DocumentCode = null, CameIn = false }));
    }

    [Theory]
    [InlineData(CountStatus.PendingApproval, "Sayım bitti, onay bekliyor. Onaylanana kadar raf kilitli kalır.")]
    [InlineData(CountStatus.Approved, "Sayım onaylandı; raf kilidi kalktı.")]
    [InlineData(CountStatus.Cancelled, "Sayım iptal edildi; stok değişmedi, raf kilidi kalktı.")]
    public void A_shelf_is_spoken_of_as_before(CountStatus status, string text)
    {
        Assert.Equal(text, CountTexts.ReadOnlyNote(status, BinKind.Shelf));
        Assert.Equal("Sayım yeniden sayılmak üzere geri gönderildi; raf kilitli kalır.", CountTexts.SentBack(BinKind.Shelf));
        Assert.Equal("Sayım iptal edildi; raf kilidi kalktı.", CountTexts.Cancelled(BinKind.Shelf));
        Assert.Equal("Sayım iptal edilsin mi? Stok değişmez, raf kilidi kalkar; girilen satırlar kayıtta kalır.", CountTexts.CancelQuestion(BinKind.Shelf, CountStatus.Counting));
        Assert.Null(CountTexts.ReturnWarning(BinKind.Shelf));
        Assert.Equal("Fark yok; sayım tamamlandı, raf kilidi kalktı.", CountTexts.ClosedWithoutDifference());
        Assert.Equal("Raf boş", CountTexts.EmptyLabel());
    }

    [Fact]
    public void The_dialogs_and_bands_say_what_happens()
    {
        Assert.Equal("2 ürün eksik, 1 ürün fazla olarak yazılacak. Onaylanınca raf kilidi kalkar.", CountTexts.ApproveQuestion(2, 1));
        Assert.Equal("4 satır gönderilecek. Listede olmayan ürünler 0 sayılır.", CountTexts.SubmitQuestion(4));
        Assert.Contains("Raf boşsa", CountTexts.SubmitQuestion(0), StringComparison.Ordinal);
        Assert.Equal("Sayım gönderildi. Onaylanana kadar AA03 rafı kilitli kalır.", CountTexts.Sent("AA03"));
        Assert.Equal("Onaylayan yeniden sayılmasını istedi: 6204'ü tekrar say", CountTexts.Returned("6204'ü tekrar say"));
        Assert.Equal("SAY-000007 · AA03 · Sayılıyor", CountTexts.Title(new CountListItem(
            Guid.NewGuid(), "SAY-000007", Guid.NewGuid(), "DEPO1", Guid.NewGuid(), "AA03", CountStatus.Counting, DateTimeOffset.UtcNow, null, null, 0, false, null)));
    }

    [Fact]
    public void The_report_totals_count_shortages_and_surpluses()
    {
        CountDifferenceRow Row(decimal difference) => new(Guid.NewGuid(), "SAY-1", DateTimeOffset.UtcNow, "DEPO1", "AA01", Guid.NewGuid(), "6204", "6204", "Kutulu", "Adet", 5, 5 + difference, difference, null, null);

        Assert.Equal("2 eksik, 1 fazla", CountTexts.Totals([Row(-1), Row(-3), Row(2)]));
    }

    [Fact]
    public void Only_the_stamp_refusal_asks_for_a_fresh_review()
    {
        Assert.True(CountTexts.IsStale(new ApiResult { Errors = ["x"], Fields = new Dictionary<string, IReadOnlyList<string>> { ["stamp"] = ["x"] } }));
        Assert.False(CountTexts.IsStale(new ApiResult { Errors = ["x"], Fields = new Dictionary<string, IReadOnlyList<string>> { ["reasonId"] = ["x"] } }));
    }

    [Fact]
    public void The_query_strings_carry_only_what_is_set()
    {
        var branch = Guid.NewGuid();

        Assert.Equal("state=pending&skip=0&take=50", new CountListQuery(CountState.Pending).ToQueryString());
        Assert.Equal($"state=open&skip=0&take=50&branchId={branch}&q=AA%2001", new CountListQuery(BranchId: branch, Code: " AA 01 ").ToQueryString());
        Assert.Equal($"state=done&skip=0&take=1&branchId={branch}&binId={branch}", new CountListQuery(CountState.Done, branch, Take: 1, BinId: branch).ToQueryString());
        Assert.Equal($"branchId={branch}&olderThanDays=30&includeEmpty=true", new UncountedQuery(branch, 30, true).ToQueryString());
        Assert.Equal("skip=0&take=100&from=2026-11-01&to=2026-11-30",
            new CountDifferenceQuery(From: new DateOnly(2026, 11, 1), To: new DateOnly(2026, 11, 30)).ToQueryString());
    }
}
