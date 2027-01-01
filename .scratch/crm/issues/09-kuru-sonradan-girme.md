# 09 – Kuru sonradan girme

Status: resolved
Blocked by: yok

## Kapsam

- Inventory'de. Teslim fişi ayrıntısında "Kur gir": fişin geçerli dövizli satış satırları, döviz başına tek kur; boş kurları doldurur, istenirse yazılmışları da değiştirir.
- "Kur yok" çipi: fiş ayrıntısı, fiş listesi ("Kuru girilmemiş" süzgeci), sipariş satırları; fişin Excel'inde de gösterilir. Siparişin mevcut fiyat penceresi kuru zaten alır.

## Kabul ölçütleri

- [x] Kur, fiyat taşımayan "yalnız kur" düzeltme satırları olarak tek transaction'da yazılır; biri reddedilirse hiçbiri yazılmaz.
- [x] Fiyat ve tutarlar bir kuruş bile değişmez.
- [x] Arada değişen satır varsa 409 alınır.
- [x] `Inventory.Price.View`, `Inventory.Price.Change` ve lokasyon erişimi olmadan yapılamaz.
- [x] Geri alınmış satış ve TL satır pencerede yoktur.
- [x] Kur 0'dan büyük, en çok 999999 ve 6 ondalıklıdır.
- [x] Çip ve süzgeç yalnız `Inventory.Price.View` olana görünür.
- [x] Fişsiz tezgah satışı kalıp kalmadığı denetlenir; varsa nasıl karşılandığı buraya yazılır. Sonuç: her satış ve teslim kendi fişiyle yazılır; yalnız T2-04'ten önceki bir satışın fişi olmayabilir, onun kuru Hareket Geçmişi'nden "Fiyatı düzelt" ile yazılır (ADR 0018).
