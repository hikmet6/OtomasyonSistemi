# 07 – Siparişe çevirme

Status: ready-for-agent
Blocked by: 02, 05

## Kapsam

- Inventory.Contracts'ta `ICustomerOrders`: sipariş açma ve siparişlerin durumunu okuma.
- "Siparişe çevir" penceresi: kalem başına ana satır ya da bir alternatif, miktar (varsayılan açık miktar), lokasyon, teslim tarihi, öncelik, not; serbest satırı karta bağlama.
- Saklanan çevirme kaydı (bekliyor / tamam), "Yarım kalan sipariş" ve "Tamamla".
- Aday ilk siparişle müşteri olur.

## Kabul ölçütleri

- [ ] `Crm.Quotes.Manage`, `Inventory.Reservations.Create` ve `Inventory.Price.View` birlikte yoksa çevirme reddedilir; fiyat sessizce düşürülmez.
- [ ] Siparişe kalemin birimiyle ve döviziyle net fiyat gider, kur boştur, not "Teklif TK-000001 / R2" ile başlar.
- [ ] Açık miktardan fazlası çevrilemez; kalan açık durur.
- [ ] Karta bağlanmamış serbest satır ya da kartta olmayan birim reddedilir.
- [ ] Aynı kart aynı birim, döviz ve fiyatla birleşir; farklıysa "Aynı kart iki satırda farklı fiyatla seçildi; ayrı siparişlere çevirin."
- [ ] Geçerliliği bitmiş teklifte uyarı çıkar, engel yoktur; açık revizyon taslağı varken "Açık bir revizyon taslağı var; önce gönderin ya da silin."
- [ ] Inventory reddederse bekleyen kayıt silinir ve mesajı ilgili satırda görünür.
- [ ] Her adımdan sonra kesilen akış "Tamamla" ile tek siparişle biter; aynı anda iki çevirme açık miktarı aşmaz.
- [ ] Çevirme beklerken revize edilemez.
- [ ] Siparişler teklifte durumlarıyla görünür; iptal edilen sipariş miktarı yeniden açmaz.
