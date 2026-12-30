# Satış fiyatı siparişte ya da satışta yazılır; yazılmış satışın fiyatı yalnız eklenen düzeltme kaydıyla değişir

Durum: kabul edildi (2026-12-27).

Satışa yazılan fiyat defterde değiştirilemez (ADR 0007) ve fiyat görme yetkisi olmayan çalışanın teslimi fiyatsız kalıyordu. Sahip kararı S29: teslim ederken fiyat girilmez; fiyat siparişte ya da satışta girilir, yetkisi olan sonradan değiştirir.

- **Teslimde fiyat alanı yoktur.** Sunucu belgenin satır fiyatını temel birim başına (4 ondalık) çevirip `Deliver` hareketine yazar; teslim eden fiyatı göremese de yazılır. Teslim isteğinden fiyat alanları kaldırıldı; eski istemcinin gönderdiği fiyat yok sayılır. Fiyatı olmayan satır fiyatsız teslim edilir. Aynı anahtarla tekrar, ilk yazılan fiyatı kullanır.
- **Tezgah satışında** fiyat formda yazılır ve harekete geçer (`Inventory.Price.View`).
- **Açık belgede fiyat** tek başına değiştirilebilir (`PUT /api/orders/{id}/prices`); teslim edilmişi değiştirmez. Belge geçmişine "Fiyat: eski → yeni" yazılır ve yalnız fiyat gören okur.
- **Yazılmış satışın düzeltmesi yalnız eklenir:** `SalePriceCorrections` (hareket, ürün, sıra; yeni ve önceki fiyat, para birimi, kur, not, kim, ne zaman), benzersiz `(MovementId, ProductId, Sequence)`, EF koruması ve `INSTEAD OF UPDATE, DELETE` tetikleyicisi. Fiyat **temel birim başınadır**. Yalnız `Sale` ve `Deliver`; geri alınmış satışın fiyatı değişmez, fiyat boşa çevrilemez. İstek gördüğü sırayı gönderir; eşzamanlı yazmada biri 409. Değişmeyen fiyat satır yazmaz.
- **Geçerli satış fiyatı** en büyük sıralı düzeltmedir, yoksa hareket satırlarının temel birime çevrilmiş fiyatı (satırlar aynı fiyatı taşımıyorsa boş).
- **Yetki.** Fiyat yazmak her zaman `Inventory.Price.View` ister. Boş fiyatı doldurmak: açık belgede **Aç / düzenle** ile, yazılmış satışta lokasyonda **İşlem** erişimiyle; ek izin aranmaz. Yazılmış fiyatı değiştirmek ayrıca `Inventory.Price.Change` ister (başlangıçta Şube Sorumlusu; Yönetici her izne sahiptir). Ürün eklerken belgedeki fiyatın üstüne farklı bir fiyat yazmak da değiştirmektir.
- **Okuyanlar geçerli fiyatı görür:** `reporting.MovementLines` (ve ondan okuyan raporlar ve Excel), teslim fişi ve fiş listesi dışa aktarımı, "son satış fiyatı" ipucu. Görünümde düzeltilmiş fiyat satırın girilen birimine çevrilir; motorun partilere böldüğü, birimin boyu bilinmeyen satırlarda temel birim başına gösterilir.

## Considered Options

- **Teslimde elle fiyat.** Reddedildi (S29). Fiyat konuşulduğu yerde girilir; yetkisiz teslim fiyatı siliyordu.
- **Hareket satırını güncellemek.** Reddedildi. Defter değişmezdir; iz kalmazdı.
- **Satışı geri alıp yeniden yazmak.** Reddedildi. Stok ve teslim fişi boş yere değişirdi.

## Consequences

- **Kalıcı biçim:** düzeltme kaydındaki fiyat temel birim başınadır.
- Fatura aşaması fişin geçerli fiyatını okur; faturalanan fiyatın dondurulması o aşamada eklenir.
- Satış raporları (11) tutarı `reporting.MovementLines`'tan alır. Ters hareket satırı fiyat taşımaz; asıl satırın geçerli fiyatıyla düşülür. **Ek not (T2-11, ADR 0024):** böyle yapılmadı. Raporlar `reporting.SaleLines`'ı okur, düzeltilen satır düzeltme fiyatı × temel miktardır, geri alınan satış hiçbir toplamda yoktur; temel birim fiyatının yuvarlama kaybı orada yazılıdır.
- Geri dönüş sırası ADR 0017'dedir; düzeltme kaydı varsa Inventory göçü geri dönmez.
