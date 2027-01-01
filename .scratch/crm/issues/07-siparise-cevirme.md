# 07 – Siparişe çevirme

Status: ready-for-agent
Blocked by: 02, 05

## Kapsam

- Inventory.Contracts'ta `ICustomerOrders`: sipariş açma ve siparişlerin durumunu okuma.
- "Siparişe çevir" penceresi: kalem başına ana satır ya da bir alternatif, miktar (varsayılan açık miktar), lokasyon, teslim tarihi, öncelik, not; serbest satırı karta bağlama.
- Saklanan çevirme kaydı (bekliyor / tamam), "Yarım kalan sipariş" ve "Tamamla".
- Aday ilk siparişle müşteri olur.

## Kabul ölçütleri

- [x] `Crm.Quotes.Manage`, `Inventory.Reservations.Create` ve `Inventory.Price.View` birlikte yoksa çevirme reddedilir; fiyat sessizce düşürülmez.
- [x] Siparişe kalemin birimiyle ve döviziyle net fiyat gider, kur boştur, not "Teklif TK-000001 / R2" ile başlar.
- [x] Açık miktardan fazlası çevrilemez; kalan açık durur.
- [x] Karta bağlanmamış serbest satır ya da kartta olmayan birim reddedilir.
- [x] Aynı kart aynı birim, döviz ve fiyatla birleşir; farklıysa "Aynı kart iki satırda farklı fiyatla seçildi; ayrı siparişlere çevirin."
- [x] Geçerliliği bitmiş teklifte uyarı çıkar, engel yoktur; açık revizyon taslağı varken "Açık bir revizyon taslağı var; önce gönderin ya da silin."
- [x] Inventory reddederse bekleyen kayıt silinir ve mesajı ilgili satırda görünür.
- [x] Her adımdan sonra kesilen akış "Tamamla" ile tek siparişle biter; aynı anda iki çevirme açık miktarı aşmaz.
- [x] Çevirme beklerken revize edilemez.
- [x] Siparişler teklifte durumlarıyla görünür; iptal edilen sipariş miktarı yeniden açmaz.
