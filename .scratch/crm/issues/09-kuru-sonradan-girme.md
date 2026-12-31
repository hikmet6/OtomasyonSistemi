# 09 – Kuru sonradan girme

Status: ready-for-agent
Blocked by: yok

## Kapsam

- Inventory'de. Teslim fişi ayrıntısında "Kur gir": fişin geçerli dövizli satış satırları, döviz başına tek kur; boş kurları doldurur, istenirse yazılmışları da değiştirir.
- "Kur yok" çipi: fiş ayrıntısı, fiş listesi ("Kuru girilmemiş" süzgeci), sipariş satırları; fişin Excel'inde de gösterilir. Siparişin mevcut fiyat penceresi kuru zaten alır.

## Kabul ölçütleri

- [ ] Kur, fiyatı değiştirmeyen olağan satış fiyatı düzeltmeleri olarak tek transaction'da yazılır; biri reddedilirse hiçbiri yazılmaz.
- [ ] Fiyat ve tutarlar bir kuruş bile değişmez.
- [ ] Arada değişen satır varsa 409 alınır.
- [ ] `Inventory.Price.View`, `Inventory.Price.Change` ve lokasyon erişimi olmadan yapılamaz.
- [ ] Geri alınmış satış ve TL satır pencerede yoktur.
- [ ] Kur 0'dan büyük, en çok 999999 ve 6 ondalıklıdır.
- [ ] Çip ve süzgeç yalnız `Inventory.Price.View` olana görünür.
- [ ] Fişsiz tezgah satışı kalıp kalmadığı denetlenir; varsa nasıl karşılandığı buraya yazılır.
