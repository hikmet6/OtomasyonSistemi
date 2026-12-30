# 11 – Satış miktar raporları ve diğer raporlar

Status: ready-for-human
Blocked by: 01, 04, 05, T1-15

## Kapsam

- Müşteri × Ürün, Ürün × Müşteri, Eşdeğer Grup Satışı (dönem süzgeçli); `reporting.MovementLines` üzerinde `Sale` + `Deliver`, ters hareket eksi.
- Fiyat girilmişse tutar kolonları (para birimi başına) ve fiyatsız satır sayısı (`Inventory.Price.View`).
- Planın kalan raporları: Hareketsiz Stok, Açık/Eski Muhafazalı Ürünler, Süresi Dolan Ayırmalar (Çelişki 9).

## Kabul ölçütleri

- [x] Geri alınan satış toplamlardan düşer. (`SalesReportTests.A_reversed_sale_and_delivery_are_in_no_total`, `SalesReportTests.A_sale_undone_next_month_leaves_its_own_month_and_periods_still_add_up`)
- [x] Transfer, fire, iç kullanım ve sayım farkı satış sayılmaz. (`SalesReportTests.Only_sales_and_deliveries_count`, `ReportingViewsTests.The_sale_lines_view_reads_exactly_the_kinds_that_are_sales`)
- [x] Lokasyon erişimi ve fiyat izni ekranda ve Excel'de uygulanır. (`SalesReportTests.Totals_keep_to_the_users_locations_and_another_location_is_403`, `SalesReportTests.A_user_without_access_gets_an_empty_report`, `SalesReportTests.Without_price_view_amounts_and_unpriced_counts_are_not_on_the_wire`, `SalesReportScreenTests.Amount_columns_show_only_with_price_view`, `SalesReportExportTests.Amount_columns_are_in_the_files_only_with_price_view`, `SalesReportExportTests.The_files_keep_to_the_users_locations_and_refuse_a_bad_filter`, `SalesReportExportTests.Export_needs_view_and_export_permission`, `OtherReportsTests.The_three_keep_to_locations_and_permissions`)

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S23: yalnız satış ve teslim; iç kullanım, fire ve transfer girmez.
- Çelişki 9: Hareketsiz Stok, Açık/Eski Muhafazalı, Süresi Dolan Ayırmalar bu iştedir.

## Comments

**2026-12-22 — 01'den devir.**
- Tutar ve maliyet raporları geçerli maliyeti `reporting` view'lerinden okur (`MovementLines`, `StockBalances`); `Batches.UnitCost` doğrudan okunmaz. Maliyet temel birim başınadır (ADR 0015).
- `SupplierReturn` (tedarikçiye iade) satış sayılmaz; `GoodsReceipt` ve `ReceiptRelease` de satış değildir.
- Uyuşmazlıklar raporu 01'de yapıldı.

**2026-12-22 — 03'ten devir.** Satış yine `Deliver` + `Sale`'dir; teslimler iki belge türüyle gelir (`DocumentKind.Reservation` ve `CustomerOrder`), ikisi de sayılır.

**2026-12-27 — 04'ten devir (ADR 0017, 0018).**
- Satış = `Sale` + `Deliver`, ters hareket eksi. Tutar geçerli satış fiyatındandır (`reporting.MovementLines` verir).
- Ters hareket satırı fiyat taşımaz; asıl hareketin geçerli fiyatıyla düşülür.
- Fiş kodu `DeliveryNotes.MovementId` ile bağlanır. 27.12.2026 öncesi satış ve teslimin fişi yoktur.
- Fatura aşaması `DeliveryNotes.Id`'ye bağlanır ve geçerli fiyatı okur; faturalanan fiyatın dondurulması orada eklenir.

**2026-12-28 — 05'ten devir (ADR 0019).** Bulunamayanlar raporu hazırdır (`/sayim/bulunamayanlar`); yeniden yazılmaz.

**2026-12-28 — 06'dan devir (ADR 0020).** Transfer hareketleri (20-23) satış değildir; "Transfer kaybı" (23) fire de değildir, ayrı sayılır. Teslim alma iki lokasyonludur (`ToBranchId`).

**2026-12-29 — 08'den devir (ADR 0021).** Depodan getirilen malın satışı yine `Deliver`'dır ve siparişin lokasyonunda bir kez yazılır; bağlı transferin teslim alınması satış değildir. "Perakende" carisi 08b'de açıldı (ADR 0021 "Tezgah").

**2026-12-29 — 09'dan devir (ADR 0022).** Dağıtım listesinden teslim de `Deliver` ve teslim fişidir; liste satış değildir ve silinebilir, raporlar ona bağlanmaz. İptal ve azaltma artık stok hareketi yazmaz; rafa dönüş, çalışan malı rafa koyunca `Unreserve` ile yazılır.

**2026-12-30 — 10'dan devir (ADR 0023).** Sayım farkları tam sayıma göre süzülmek istenirse sayım kimlikleri `CountRoundShelves.CountId`'dedir (yalnız bitmiş tam sayım; yer başına bir sayım). Sayım farkı satış sayılmaz.

**2026-12-30 — yapıldı (ADR 0024; commit 2968ac1..a97f94d).**

Altı rapor, her biri Excel'iyle; hepsi salt okunur, tek Reporting göçü `AddSalesReportViews`, Inventory göçü yok.

| Ekran | API (`/api/reports/...`) | Excel anahtarı | Görme / Excel izni (`Inventory.`) |
|---|---|---|---|
| `/musteri-urun-satislari` | `sales/by-customer` | `musteri-urun-satislari` | `Movements.View` / `Movements.Export` |
| `/urun-musteri-satislari` | `sales/by-product` | `urun-musteri-satislari` | aynı |
| `/esdeger-satislari` | `sales/groups` | `esdeger-satislari` | aynı |
| `/hareketsiz-stok` | `idle-stock` | `hareketsiz-stok` | `Stock.View` / `Stock.Export` |
| `/acik-muhafaza` | `open-packaging` | `acik-muhafaza` | aynı |
| `/suresi-dolan-ayirmalar` | `expired-reservations` | `suresi-dolan-ayirmalar` | `Reservations.View` / `Bins.Export` |

Tutar ve fiyatsız satır yalnız `Price.View` ile. Yeni izin yoktur.

**Sahibine sorulmadan verilen kararlar** (hepsi okuma anında hesaplanır, değiştirilebilir).
- D1: geri alınan satış kendi döneminden çıkar; geri alma ayında eksi yazılmaz (Kapsam'daki "ters hareket eksi" yerine).
- D2: satış raporları hareket izinlerini kullanır.
- D3: para çevrilmez; tutar para birimi başına, fiyatsız satır hareket + ürün başına.
- D4: satış ekranları son 90 günle açılır.
- D5: elle grup anahtardan önce gelir; geçişlilik ve kart istisnası yok; birim başına satır.
- D6: Hareketsiz Stok kart başınadır, 180 gün; iç kullanım kullanımdır, transfer değildir; yaş en eski girişten.
- D7: Açık / Eski varsayılan ve "Belirtilmemiş" dışındaki durumdur; yaş süzgeci isteğe bağlı.
- D8: süresi dolan ayırmalar raporu mal listesidir; sipariş listesindeki süzgeç ve Bekleyen İşler satırı aynen durur.
- D9: menü yerleri, başlıklar, sütun ve sıralama düzeni.
- D10: yeni sayfalarda canlı yenileme yok.

**İncelemede kararlaşanlar.**
- Düzeltilen satırın tutarı düzeltme fiyatı × temel miktardır (küçük birimde yanlış tutar veriyordu).
- Aynı adlı iki grup "Ana kategori" ile ayrılır (ekran ve Excel).
- Süre bütçesi: Müşteri × Ürün 90 günde 500 ms, bir yılda 1.500 ms; ölçüm 417 ve 1.144 ms. İndeks eklenmedi.

**Bilinen sınırlar.**
- Temel birim başına fiyat kutu satışında küçük fark bırakır; fatura aşamasından önce karar ister (ADR 0024).
- Satış geçmişi canlıya geçişten başlar (S24).
- Hareketsiz Stok'ta satışlar yalnız kullanıcının gördüğü lokasyonlardan sayılır; ekran bunu yazar.
- Açık / Eski'de gün giriş tarihinden sayılır, paketin açıldığı günden değil.
- Excel en çok 100.000 satırdır.

**Denendi.** Tarayıcıda test verisiyle, 1024 ve 375 px'te (6c88304). Rakamlar SQL ile aynı: 37 adet, 1.904,75 TRY, 7 fiyatsız satır. Bir satışta aynı kart TRY, USD ve fiyatsız: 1 satış, 500 TRY + 10 USD, 1 fiyatsız. Geri alınan satış toplamlardan düştü. Tarihler (okunamayan, ters, boş), yenileme, geri tuşu, satır ve belge bağlantıları doğru; altı dosyadan beşi açılıp okundu (Ürün × Müşteri dosyası yalnız testte). Tek lokasyonlu kullanıcı yalnız kendi lokasyonunu, fiyat izni olmayan hiçbir tutarı görmedi (ekran ve API).
Denemede çıkan üç küçük kusur sonra düzeltildi (a6ffb10, ce423c9, a97f94d: üye miktarı, telefonda tarih kutuları, tam sayı uyarısı); bunlar testle denendi, tarayıcıda yeniden bakılmadı. Hareket Geçmişi'nin tarih kutuları 375 px'te aynı şekilde kesiliyor; bu işin dışında bırakıldı.

Tam test turu (a97f94d): 5301 test, 5289 geçti, 0 kaldı, 12 atlandı.

**2026-12-30 — sonradan kapanan sınırlar.**
- Kutu fiyatı: temel birim fiyatı artık 8 ondalıklıdır (ADR 0018 ve 0024 ekleri); fatura aşaması için bu karar artık beklemiyor. Yeni sınır satır başına yaklaşık 1.000.000 temel birimdir. Eski 4 ondalıklı kayıtlar düzeltme penceresinden onarılır.
- Tarih kutuları: listelerin süzgeçlerinde, Hareket Geçmişi dahil, gün telefonda bütün görünür.
- Ürün kutusu: ürün ve raf süzgeçleri 1024 px'te metnini bütün gösterir; Hareket Geçmişi ürün kutusunu yalnız ürün ve stok görme izni olana açar.
