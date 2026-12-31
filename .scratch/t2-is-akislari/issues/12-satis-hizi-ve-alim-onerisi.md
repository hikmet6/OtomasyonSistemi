# 12 – Satış hızı ve alım önerisi

Status: ready-for-human
Blocked by: 06, 11

## Kapsam

- 30/90/365 günlük satış hızı. Geçmiş satış aktarımı yok.
- Alım Önerisi = aylık ortalama satış × hedef ay − eldeki stok (Çelişki 6); hedef ay kategori bazında; talep eşdeğer ürünlerde toplanır (Çelişki 7).
- Öneri son 90 güne bakar; toplam ihtiyaç bir kez gösterilir, markalar altında satışlarıyla listelenir.
- Excel'e aktarım.

## Kabul ölçütleri

- [x] Örnek veriyle öneri elle hesapla aynı çıkar. (`PurchaseSuggestionTests.The_suggestion_matches_the_hand_calculation`, `PurchaseSuggestionTests.A_full_history_divides_by_ninety`)
- [x] Yoldaki mal yeniden alınacak gibi önerilmez. (`PurchaseStockTests.Unbound_transfer_goods_count_once_unpicked_picked_sent_and_received`, `PurchaseStockTests.Bound_transfer_goods_the_order_needs_do_not_count`, `PurchaseStockTests.A_surplus_added_to_a_bound_transfer_counts_and_the_order_part_does_not`, `PurchaseSuggestionTests.The_suggestion_matches_the_hand_calculation`)
- [x] Ekran satış hızı ve önerinin kaç günlük veriye dayandığını yazar; geçmiş seçilen dönemden kısaysa bunu belirtir. (`PurchaseScreenTests.The_page_says_how_many_days_the_suggestion_rests_on`, `PurchaseScreenTests.The_row_shows_the_parts_of_on_hand_and_the_cards_under_it`, `PurchaseRulesTests.Data_days_count_both_ends_and_stop_at_the_period`)

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S24 (sahip): eski satış aktarılmaz; düzenli satış kaydı yok, geçmiş sıfırdan birikir.
- S25: son 90 gün; toplam ihtiyaç bir kez gösterilir, markalar altında satışlarıyla listelenir.
- Çelişki 6: eldeki = bütün lokasyonların satılabiliri + Yoldaki; Hasarlı, Ayrılanlar, Gidecekler sayılmaz.
- Çelişki 7: talep, aynı eşdeğerlik anahtarı ya da aynı elle grupta toplanır; koşullu eşdeğerler katılmaz.
- Sonuç (S24): canlıya geçişten sonraki ilk aylarda satış hızı ve alım önerisi zayıf olur; ekran kaç günlük veriye dayandığını yazar.

## Comments

**2026-12-22 — 03'ten devir.** Satılabilir artık tahsis düşülmüş gelir. Siparişlerde bekleyen miktarın talebe katılıp katılmayacağı bu işte kararlaştırılır.

**2026-12-28 — 06'dan devir (ADR 0020).** Eldeki = Raf + Gelenler − tahsis + Yoldaki + transfer belgesiyle Gidecekler'de duran mal. Çelişki 6'nın metni sonuncuyu saymaz; o mal da şirketindir ve yeniden alınacak gibi önerilmemelidir.

**2026-12-28 — 07'den devir.** Kartların lokasyon min/maks'ı `IProductCatalog.ListLocationLevelsAsync` ile okunur. İkmalin "Eldeki"si (`LocationHolding.OnHand`, `Inventory/Replenishment/`) tek lokasyon içindir: Satılabilir + o lokasyona gelen Yolda + İstenen; bu işin eldeki tanımından (Çelişki 6: bütün lokasyonlar, ayrıca yukarıdaki Gidecekler notu) **farklıdır**, karıştırılmaz. Gönderende boşta malı olmadığı için önerilmeyenler (`ReplenishmentList.WithoutStock`) burada satın almaya döner; eşdeğer grup toplaması da bu iştedir.

**2026-12-29 — 08'den devir (ADR 0021).** Talep hesabında siparişin tahsisli ve Bağlı miktarı ayrı şeylerdir: bağlı mal gönderende `ProductAllocations` içindedir. Bağlı transferle yolda ya da toplanmış olan mal müşterinindir ve "eldeki"ye **katılmaz**. Yukarıdaki 06 notu (Yoldaki ve transfer belgeli Gidecekler sayılır) yalnız bağsız transfer ve siparişin istemediği fazla için geçerlidir; bu işte denetlenir.

**2026-12-30 — 11'den devir (ADR 0024).**
- Talep hazırdır: `SaleQueries.DemandAsync(start, end, branchIds)` (bitiş dahil değil; kart ve temel birim başına miktar) ve ilk geçerli satışın anı `FirstSaleAtAsync(branchIds)`. Lokasyonları **çağıran** seçer. İkisi de Reporting modülünün içindedir (`Sales/SaleQueries.cs`, `SalesReportTests.The_demand_of_a_period_is_read_for_the_locations_the_caller_names`). İç kullanım ve geri alınan satış yoktur.
- Çelişki 6 eldekini ve talebi **bütün lokasyonlardan** ister. Satış raporları ise kullanıcının gördüğü lokasyonlarla sınırlıdır; öneri o sınırı kullanmaz. Bunu kimin görebileceği bu işte kararlaşır.
- Küme kuralı `Catalog.Contracts.EquivalenceBucket.Of`'tur; grup adları `IProductCatalog.GetEquivalenceGroupNamesAsync`.
- Bir kümede farklı temel birimler olabilir; miktarlar birimler arasında toplanmaz.
- Kümenin stoğu olup satışı olmayan kartları `SaleLines`'ta yoktur; stoktan bulunur. Küme için gereken alanlar (grup, ayrıştırma durumu, anahtar, kök) `reporting.StockBalances`'ta yoktur.
- Geçmiş canlıya geçişten başlar (S24).

**2026-12-30 — yapıldı (ADR 0025; commit c4c6853..0770436).**

Ekran `/alim-onerisi` (Stok raporları), API `GET /api/reports/purchase-suggestion`, Excel `alim-onerisi`, izinler `Inventory.PurchaseSuggestion.View` / `.Export`. Göçler: Catalog `MakeCategoryTargetMonthsOptional`, Reporting `AddPurchaseSuggestionViews`; Inventory göçü yok.

**Sahibine sorulmadan verilen kararlar** (saklanan tek değer hedef aydır; kategori ekranından değiştirilir).
- Hedef ay boş bırakılabilir; boşsa üst kategoriden, hiçbirinde yoksa 3. Daha önce 3 yazan kategoriler "boş" yapıldı (sonuç aynı).
- Hedef ay tam sayı, 0-120. 0 yazılırsa o kategoride stok önerilmez, yalnız bekleyen siparişler.
- Aynı eşdeğer gruptaki aktif kartlar farklı kategorilerdeyse en büyük hedef ay alınır (birim başına).
- İptal edilen ya da azaltılan siparişten "rafa geri alınacak" mal elde sayılır.
- Kontrol bekleyen mal kabul (sayılan hasarlılar dahil) elde sayılır.
- Alım Önerisi'ni Yönetici ve Şube Sorumlusu görür; bütün lokasyonların toplamıdır. Roller ekranından değiştirilebilir.
- Tedarikçiye sipariş verilip henüz gelmemiş mal sistemde yoktur; öneri onu bilmez.
- Pasif kartların satışı ve stoku gruba katılır; grupta aktif kart yoksa öneri çıkmaz.
- Öneri yukarı yuvarlanır (adet: tam sayı; metre ve kg: üç hane).

**İncelemede kararlaşanlar.**
- Sipariş mala başka yoldan kavuştuysa transferin onun için hâlâ tuttuğu miktar boştadır: ekranın "Tahsisli"si o kadar azalır ve Stok Durumu'ndakinden düşük olabilir.
- Satırda rakamı olan kartların hiçbiri aktif değilse aktif kartlar da 0 ile listelenir ve aranabilir.
- Dosyanın kart satırları da "Ana kategori" yazar.
- Arama metni en az 2 karakterdir.

**Bilinen sınırlar.**
- "Yoldaki mal" ölçütü transferler ve gelip kontrol bekleyen mal için sağlanır; tedarikçiden henüz gelmemiş mal için sağlanamaz.
- Kontrolde sayılan hasarlıyı ve fazlayı içerir; kontrol bitene kadar öneri düşük kalabilir. Hasarlı'da karar bekleyen mal sayılmaz.
- Açık kalan bir mal kabulün malı ayrıca "Alış girişi" ile de girildiyse iki kez sayılır (Stok Durumu'nda olduğu gibi).
- Lokasyon min/maks formülde yoktur; mevsim ve eğilim yoktur; koşullu eşdeğerler toplanmaz.
- 50.001 tek kartlı grubun Excel dosyası reddedilir ("Çok fazla satır; filtreyi daraltın.").
- Liste 50.001 kartta yaklaşık 1,6 s (bütçe 2 s); sipariş ve transfersiz ölçüldü. Ayrı ölçümde 2.600 sipariş yaklaşık 0,37 s ekledi.
- Canlıya geçişten sonraki ilk aylarda satış hızı ve öneri zayıftır (S24).

**Denendi (2026-12-30).** Tarayıcıda test verisiyle cbff9cf üzerinde 375, 1024 ve 1366 px'te: süzgeçler, adres, geri tuşu, menü, Excel, kategori formu, pasif kart. Düzeltilecek bir şey çıkmadı. 90 günün tamamen dolu olduğu durum tarayıcıda denenmedi, yalnız testlerle.

Tam test turu (0770436, 2026-12-31): 5564 test, 5552 geçti, 0 kaldı, 12 atlandı.
