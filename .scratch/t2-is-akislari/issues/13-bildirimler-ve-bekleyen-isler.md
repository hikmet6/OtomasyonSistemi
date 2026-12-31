# 13 – Bildirimler ve Bekleyen İşler

Status: needs-triage
Blocked by: 02, 03, 04, 05, 06, 09, T1-16, T1-17

## Kapsam

- Sunucuda bildirim saklama ve okundu; zilde bildirim listesi (sayaçlar kalır).
- Bildirim üreten olaylar: acil sipariş, gelen transfer, mal kabul uyuşmazlığı, onay bekleyen sayım, bekleyen sipariş ürününün gelmesi (03).
- Bekleyen İşler kaynaklarının tamamlanması ve denetimi: raflanacak, toplanacak, gelecek transfer, rafa geri alınacak, süresi dolan ayırma, sayım görevi, tanımsız ek, onay bekleyen cihaz ve belge.

## Kabul ölçütleri

- Bildirim yalnız izni ve lokasyonu olan kullanıcıya gider.
- Okundu bilgisi kişiye bağlıdır: bir cihazda okunan öteki cihazda da okunmuş görünür.
- Her iş rozette bir kez sayılır; ikinci cihazda sayfa yenilenmeden güncellenir.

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
