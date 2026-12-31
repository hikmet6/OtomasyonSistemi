# 13 – Bildirimler ve Bekleyen İşler

Status: ready-for-human
Blocked by: 02, 03, 04, 05, 06, 09, T1-16, T1-17

## Kapsam

- Sunucuda bildirim saklama ve okundu; zilde bildirim listesi (sayaçlar kalır).
- Bildirim üreten olaylar: acil sipariş, gelen transfer, mal kabul uyuşmazlığı, onay bekleyen sayım, bekleyen sipariş ürününün gelmesi (03).
- Bekleyen İşler kaynaklarının tamamlanması ve denetimi: raflanacak, toplanacak, gelecek transfer, rafa geri alınacak, süresi dolan ayırma, sayım görevi, tanımsız ek, onay bekleyen cihaz ve belge.

## Kabul ölçütleri

- [x] Bildirim yalnız izni ve lokasyonu olan kullanıcıya gider. (`NotificationReadTests.Only_a_holder_of_permission_and_location_gets_each_kind`, `NotificationReadTests.The_right_counts_on_the_channel_of_the_device`, `NotificationReadTests.A_lost_right_hides_the_row_and_reading_it_answers_404_and_a_regained_one_shows_it_as_it_was_read`)
- [x] Okundu bilgisi kişiye bağlıdır: bir cihazda okunan öteki cihazda da okunmuş görünür. (`NotificationReadTests.What_a_person_reads_is_read_on_all_their_devices_and_stays_unread_for_another`, `NotificationLiveTests.Reading_reaches_the_persons_other_device_and_only_when_something_was_read`, `LiveBroadcasterTests.A_personal_signal_reaches_only_that_users_connections`)
- [x] Her iş rozette bir kez sayılır; ikinci cihazda sayfa yenilenmeden güncellenir. (`PendingRepeatedTests.A_late_order_to_be_picked_counts_once_in_the_badge`, `PendingRepeatedTests.A_half_picked_transfer_counts_once`, `PendingWorkTests.What_repeats_among_the_rows_of_a_summary_is_taken_off_the_badge_once`, `NotificationScreenTests.The_badge_is_the_pending_total_and_unread_only_adds_a_dot`, `NotificationScreenTests.A_signal_reads_the_first_page_again_in_place`, `PendingLiveTests.A_notification_signal_reads_the_notifications_once_and_no_work`, `ShellLocationTests.Live_signals_read_bekleyen_isler_again_while_the_user_is_signed_in_and_not_after`, `NotificationLiveTests.Goods_that_arrive_for_an_order_reach_who_sees_orders_and_no_stock`, `NotificationLiveTests.Goods_into_and_out_of_Gelenler_reach_who_shelves_and_sees_no_stock`; iki gerçek cihazla uçtan uca test yoktur)

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S26 (sahip): "okundu" kişiye bağlı.
- S27: yalnız eylem isteyen olaylar: acil sipariş, gelen transfer, mal kabul uyuşmazlığı, onay bekleyen sayım.
- S8 (sahip): "bekleyen ürün geldi" uyarısı da eylem isteyen olaydır (03).
- Çelişki 10: T2'de yalnız kalan kaynaklar ve bildirim saklama.

## Comments

**2026-12-22 — 01'den devir.**
- "Mal kabul uyuşmazlığı" bildirimi (S27) mal kabulün `Receiving` olayından (kontrol tamamlanınca açılan uyuşmazlık) üretilir; canlı konu `LiveTopic.Receiving = 7`.
- "Kontrol bekleyen mal kabul" ve "Açık uyuşmazlık" Bekleyen İşler kaynakları 01'de eklendi (`GET /api/receipts/summary`); burada yalnız denetlenir.

**2026-12-22 — 02'den devir.** "Raflanacak" bildirim değildir (S27), yalnız sayaçtır; Bekleyen İşler kaynağı 02'de eklendi (`GET /api/putaway/summary`), burada yalnız denetlenir. Canlı konu `LiveTopic.Putaway = 8`.

**2026-12-22 — 03'ten devir.** 03 bildirim saklamaz, yalnız türetilen uyarı ve sayaç bırakır ("Bekleyen ürünü gelen sipariş", "Teslim tarihi geçen sipariş"). "Bekleyen ürün geldi" bildirimi stok hareketi sonrası işleyiciden (`StockPostedEvent`), "acil sipariş" bildirimi `OrderPriority.Urgent`'ten üretilir.

**2026-12-27 — 04'ten devir (ADR 0017, 0018).** "Toplanacak" ve "Teslim bekleyen" Bekleyen İşler kaynakları eklendi (`/api/orders/summary`), burada yalnız denetlenir; "Toplanacak"ta acil siparişin ayrılması `Priority` ile yapılır. Canlı konu `LiveTopic.Picking = 9`.

**2026-12-28 — 05'ten devir (ADR 0019).** "Sayım görevi" Bekleyen İşler kaynağı hazırdır (`GET /api/counts/summary`), burada yalnız denetlenir; S27'ye göre bildirim üretmez.

**2026-12-28 — 06'dan devir (ADR 0020).** "Gelen transfer" bildiriminin kaynağı Yolda olan ve aracından henüz teslim alınmamış transferdir. Dört Bekleyen İşler kaynağı hazırdır ("Toplanacak", "Araç bekleyen", "Gelecek transfer", "Transfer farkı"; `GET /api/transfers/summary`), burada yalnız denetlenir. Canlı konu `LiveTopic.Transfers = 10`.

**2026-12-28 — 07'den devir.** İkmal için bildirim ve Bekleyen İşler sayacı yoktur. İstenirse sayı `ReplenishmentList.Total`'dır (`GET /api/replenishment`; bir gönderen ve bir teslim alan lokasyon ister).

**2026-12-29 — 08'den devir (ADR 0021).** "Depodan istek geldi" ve "müşterinin malı geldi" bildirimlerinin kaynakları: bağlı transferin açılışı (`OrderEventKind.Requested`) ve siparişin Gidecekler'ine giren teslim alma (`Arrived`). Yeni Bekleyen İşler sayacı eklenmedi; bağlı transfer var olan "Toplanacak" transfer sayacına girer, acil olanlar listede üsttedir.

**2026-12-29 — 09'dan devir (ADR 0022).** "Rafa geri alınacak" Bekleyen İşler kaynağı hazırdır (`GET /api/put-back/summary`, belge sayar), burada yalnız denetlenir; S27'ye göre bildirim üretmez. "Teslim bekleyen" ve gecikme sayaçları yalnız hâlâ istenen malı olan siparişleri, "Araç bekleyen" iptalli siparişin transferi dışındakileri sayar. Dağıtım listeleri için sayaç yoktur; liste açılışı ve kapanışı `Reservations` sinyali yollar.

**2026-12-30 — 10'dan devir (ADR 0023).** "Onay bekleyen sayım" bildirimi (S27) Gelenler ve Hasarlı sayımlarını da kapsar; bu sayımlarda yer onay beklerken kilitli değildir. Tam sayım için yeni Bekleyen İşler kaynağı eklenmedi.

**2026-12-30 — 11'den devir (ADR 0024).** "Süresi Dolan Ayırmalar" raporu (`/suresi-dolan-ayirmalar`) eklendi; var olan "Süresi dolan ayırma" Bekleyen İşler kaynağı değişmedi, yeni kaynak ya da bildirim yok. Rapor, üstünde mal duran ayırmaları kart başına satırla listeler; sayısı rozetle aynı olmak zorunda değildir.

**2026-12-30 — 12'den devir (ADR 0025).** Alım Önerisi okuma anında hesaplanır; bildirim ve Bekleyen İşler sayacı yoktur. İstenirse sayı `PurchaseSuggestionList.Total`'dır (`GET /api/reports/purchase-suggestion`); her çağrı bütün hesabı yapar (50.001 kartta yaklaşık 1,6 s), rozet için sık çağrılmamalı.

**2026-12-31 — yapıldı (ADR 0026; commit 3440aa4..61df113).**

Zil panelinde "Bildirimler", sayfa `/bildirimler`, API `/api/notifications` (`/summary`, `/{id}/read`, `/read-all`), canlı konu `LiveTopic.Notifications = 11`, Inventory göçü `AddNotifications`. Yeni izin ve ayar yoktur.

**Bekleyen İşler denetimi (kısa).** "Onay bekleyen belge" bugün yalnız sayım onayıdır.

| Kaynaklar | Canlı konu | Bulunan | Yapılan |
|---|---|---|---|
| sipariş: süresi dolan, gecikti, mal geldi, toplanacak, teslim bekleyen | Reservations, Stock | gecikti, toplanacak, teslim bekleyen, mal geldi aynı siparişi birden çok sayıyordu | rozette tekrar düşülür (`OrderSummary.Repeated`); mal geldi + toplanacak iki iş kaldı |
| transfer: toplanacak, araç bekleyen, gelecek, fark | Transfers | yarım toplanan transfer iki kez | bir kez (`TransferSummary.Repeated`) |
| sayım: onay, görev, açık, 24 saati geçen | Counts | Raf Sayımı'nı açamayana da satır | yalnız açabilene (`Counts.View`, `Bins.View`, `Stock.View`) |
| kontrol bekleyen, açık uyuşmazlık | Receiving | yeni boşluk yok | - |
| raflanacak | Putaway, Stock | stok ve hareket izni olmayanın ikinci cihazı güncellenmiyordu | Gelenler'i değiştiren hareket `Putaway` de yollar |
| rafa geri alınacak, onay bekleyen cihaz, tanımsız ek | ilgili konular | boşluk yok | - |

Sipariş, sayım, mal kabul ve raflama satırları yalnız görüntülenen lokasyonları da sayar; bildirildi, değiştirilmedi.

**Sahibine sorulmadan verilen kararlar** (hepsi sonradan veriye dokunmadan değiştirilebilir; açık soru yok).
- Bildirim 30 gün görünür; henüz hiçbir şey silinmez.
- Kendi yaptığınız işin bildirimi size gelmez; iş sayacı yine sayar. **Gelen mal** bildirimi malı girene de gelir.
- "Acil" yalnız **Sipariş**'tir, ayırma değil. Kapanana, iptal edilene ya da Normal'e dönene kadar bekler; yeniden Acil yapılırsa yeniden haber verilir.
- Tezgâhtan depodan istemede mağazaya "acil sipariş", depoya "acil depo isteği" gider.
- Rozette toplama, teslim ve gecikme tek iştir; tahsis, rafa geri alma, teslim alma ve fark kararı ayrı sayılır.
- Bildirimler üstte seçilen lokasyonu değil, bütün lokasyonlarınızı kapsar.
- Depodan gelen mal teslim edebilene, serbest kalan mal ayırma/sipariş yazabilene (`Reservations.Create`) bildirilir.
- Geri gönderilen sayım "Yeniden sayılıyor", açık siparişin artık beklemediği mal "Artık beklemiyor" diye görünür.

**Bilinen sınırlar.** ADR 0026'da; en önemlisi: mal, başka bir açık işlem siparişi bekler hale getirirken girerse "mal geldi" yazılmaz (sayaç yine gösterir).

**Tam test (31.12.2026, 61df113).** 5754 test: 5742 geçti, 12 bilerek atlandı, başarısız yok; ama `dotnet test` aracı sonuçları toplarken bellek hatası verdi. Bu yüzden entegrasyon testleri üç parça hâlinde yeniden çalıştırıldı: 4073 testte 4061 geçti, 11 bilerek atlandı, 1 başarısız (`OrderFetchUnhappyTests`, kendi kategorisini açarken 400; büyük olasılıkla `CatalogTestData.NewPrefix` rastgele önekinin çakışması, kanıtlanmadı). O sınıf tek başına üç kez hatasız geçti.

**Tarayıcı denetimi (31.12.2026, test verisiyle; 375, 1024, 1366 px).** Doğru: acil sipariş ve beklenen mal sayfa yenilenmeden göründü (acil sipariş iki cihazda); gelen transfer, lokasyon verilip sayfa yenilenince göründü; bir cihazda okunan ve "Tümünü okundu say" öteki cihazda da okundu; olayı yapan görmedi, malı giren gördü; lokasyonu olmayan görmedi, lokasyon verilince gördü; iptal edilen siparişte "İptal edildi"; oklar, Enter ve Geri; bağlantı kesikken hata düğmenin altında; çıkıştan sonra başka kullanıcıda önceki kişiden iz yok. Mal kabul uyuşmazlığı ve onay bekleyen sayım tarayıcıda denenmedi, yalnız testlerle doğrulandı.
