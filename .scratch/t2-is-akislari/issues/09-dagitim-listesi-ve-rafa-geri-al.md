# 09 – Dağıtım listesi ve rafa geri al

Status: ready-for-human
Blocked by: 04, 08

## Kapsam

- Gidecekler'den dağıtım listesi (müşteri/adres/kalem) yazdırılır; araç ve şoför kaydı yok.
- Araç dönünce teslim edilenler "teslim edildi" işaretlenir; satış o anda yazılır (teslim fişi: 04).
- Sipariş iptali ya da değişikliğinde çıkan ürünler Rafa Geri Al listesine düşer; sistem önceki rafı ve eski muhafaza durumunu önerir (değiştirilebilir).
- Rafa Geri Al ekranı (telefon).

## Kabul ölçütleri

- [x] Liste yazdırmak ya da araç çıkışı satış yazmaz; "teslim edildi" işaretlenene kadar mal Gidecekler'de durur. (`DistributionListTests.A_list_of_three_orders_has_a_number_and_what_lay_ready_and_moves_nothing`, `DistributionListCloseTests.Each_delivery_has_its_slip_and_the_last_one_closes_the_list`)
- [x] Teslim edilemeyen mal Gidecekler'de kalır ya da rafa döner; kayıtsız durum yoktur. (`PutBackOrderTests.A_cancellation_moves_nothing_and_the_order_goes_on_until_its_goods_are_back`, `PutBackListTests.Of_a_lowered_order_only_what_is_over_goes_back`)
- [x] Rafa dönüş parti ve muhafaza bilgisini korur. (`PutBackMoveTests.The_goods_named_go_back_with_their_batch_and_in_the_condition_they_came_back_in`; muhafaza değiştirilebilir, S21)
- [x] Bekleyen İşler'de "rafa geri alınacak" görünür. (`PendingWorkTests.What_goes_back_to_a_shelf_is_counted_for_who_may_put_it_back`)

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S20 (sahip): satış, araç dönüp "teslim edildi" işaretlenince yazılır.
- S21: rafa geri alınırken eski muhafaza durumu hazır gelir, değiştirilebilir.
- S33 (sahip, 2026-12-29): a — iptal ve azaltma malı taşımaz; çalışan rafa koyup onaylayınca raf kaydı yazılır.
- S34 (sahip, 2026-12-29): b — dağıtım listesi numaralı belgedir; eskileri ileride zamanlanmış işle silinebilmelidir (14).

## Comments

**2026-12-27 — 04'ten devir (ADR 0017, 0018).**
- Dağıtımdaki satış yine teslimdir (`Deliver` + teslim fişi) ve araç dönünce yazılır (S20).
- "Rafa geri alınacaklar", Gidecekler'den `Unreserve` üstüne kurulur.

**2026-12-28 — 05'ten devir (ADR 0019).** Yeni bir öneri yeri açılırsa sıra `PickOrder.Sort`'tan geçmelidir.

**2026-12-28 — 06'dan devir (ADR 0020).** Transferde Gidecekler'den rafa dönüş transfer ayrıntısındadır (`Unreserve`, yalnız Hazırlanıyor). Orada önceki raf ya da muhafaza önerisi yoktur, rafı kullanıcı seçer; öneri (S21) bu işte yapılır.

**2026-12-29 — 08'den devir (ADR 0021).** İptal edilmiş siparişin depoda toplanmış malı (bağlı transferin Gidecekler'i) da "rafa geri alınacak"tır; bugün transfer sayfasındaki uyarı ve "Rafa geri al" vardır, "Araç çıktı" reddedilir. Rafa geri alınacaklar listesi ve raf önerisi bu iştedir.

**2026-12-29 — yapıldı (ADR 0022; commit b830c71..5f88829).**
- **İptal ve azaltma** toplanmış malı yerinde bırakır; iptalli sipariş malı rafa dönene kadar açık kalır. İstenmeyen mal teslim edilemez.
- **Rafa Geri Al** (`/rafa-geri-al`, `GET /api/put-back`): önerilen raf, muhafaza seçimi, Excel, Bekleyen İşler sayacı; sipariş, transfer ve Gidecekler'de bağlantılar.
- **Dağıtım Listeleri** (`/dagitim`): Gidecekler'den `DL-` listesi, yazdırma, "Seçilenleri teslim et", "Listeyi kapat", kendiliğinden kapanış.
- Göç `AddDistributionLists` (liste varsa geri dönüş 50008 ile reddedilir; sıradaki boş numara 50009). Yeni hareket türü, canlı konu ve izin yok.

**İncelemede kararlaşanlar.**
- Sipariş gecikmiş yalnız hâlâ istediği mal varsa sayılır.
- Listeden teslim `DistributionListId` taşır ve listede kalanı aşamaz (yoksa iki cihaz aynı kağıttan iki kez verirdi).
- Liste, azaltılıp teslim edilene yetişen siparişi de bitmiş sayar ve kapanır.
- Tezgahta raftan verilen mal listenin teslimi sayılmaz.
- Carisi pasif sipariş listeye girmez.
- "Miktarı değiştir" kendisi göndermez; miktarları karta verir, kart gönderir.
- "Yeni sürüm hazır" şeridi açık pencerelerin altında kalır.
- İptalli siparişin eski rafa dönüşü geri alınınca mal yine listeye düşer; teslim edilip kapanmış sipariş de bu yolla yeniden açılabilir.

**Sahibine sorulmadan verilen kararlar (hepsi sonradan değiştirilebilir).**
1. Rafa geri alınacaklar saklanmaz, hesaplanır.
2. Azaltılan siparişin depoda toplanmış malı yine gönderilir (ADR 0021).
3. Teslim edilemeyen ama istenen mal listeye girmez; sipariş sayfasındaki "Rafa geri al" yeter.
4. İptalde "şimdi rafa koydum" kestirmesi yok; tek yol liste.
5. Rafa koyarken muhafaza değiştirmek ayrı izin istemez.
6. Yeni izin yok: listeyi **Teslim et** izni olan yapar ve kapatır; Depo Personeli görür ve yazdırır.
7. Adres cari karttaki güncel adrestir; sipariş başına adres yoktur.
8. Kısmen teslim edilmiş siparişi yeni listeye almak için eski liste elle kapatılır.
9. Toplu teslim sipariş başına ayrı `Deliver` ve `TF-` yazar.
10. Sayaç belge sayar, satır değil.

**Kabul edilenler.** Listeden sonra toplanıp tezgahta Gidecekler'den verilen mal listenin sayılır; son sipariş biterken yazılmakta olan bir teslim geri alması ve listeden teslimle yarışan "Listeyi kapat" (ADR 0022 "Kabul edilen sınırlar").

**Denendi.** Tam `dotnet test` (5f88829): 4861 test, 4849 geçti, 0 kaldı, 12 atlandı. Tarayıcıda rafa geri alma (56a901c): iptal, azaltma, ikinci cihazda canlı yenileme, yavaş raf arama, kayıp yanıt ve iki cihaz (birer hareket), miktar sınırı yazısı, izinler, transfer satırı, Excel, muhafaza değiştirme, 375 ve 1024 px. Dağıtım listesi (b6a7d3e): süzgeç değişirken kalan seçim, kayıp yanıtta tek liste, iki cihazdan teslim, miktar değiştirme ve kayıp yanıt, listede kalanı aşan teslimin reddi, yarısı teslim edilmiş listenin baskısı, adres izni olmayan depocu, iptal ve azaltmayla kendiliğinden kapanma, raftan tezgah teslimi, elle kapatma, 375 ve 1024 px. Düzeltmelerin ikinci incelemesinde ağır ya da önemli bulgu çıkmadı; beş küçük bulgu ayrıca düzeltildi (fd3929f, 5f88829); raf aranırken basılan kaydet tarayıcıda da denendi (tek hareket).

**Denenmedi:** gerçek yazıcı, gerçek telefon, gerçek ekran okuyucu.
