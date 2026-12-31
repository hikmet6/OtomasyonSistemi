# Satış fiyatı siparişte ya da satışta yazılır; yazılmış satışın fiyatı yalnız eklenen düzeltme kaydıyla değişir

Durum: kabul edildi (2026-12-27).

Satışa yazılan fiyat defterde değiştirilemez (ADR 0007) ve fiyat görme yetkisi olmayan çalışanın teslimi fiyatsız kalıyordu. Sahip kararı S29: teslim ederken fiyat girilmez; fiyat siparişte ya da satışta girilir, yetkisi olan sonradan değiştirir.

- **Teslimde fiyat alanı yoktur.** Sunucu belgenin satır fiyatını temel birim başına (4 ondalık; 2026-12-30'dan beri 8, aşağıdaki ek) çevirip `Deliver` hareketine yazar; teslim eden fiyatı göremese de yazılır. Teslim isteğinden fiyat alanları kaldırıldı; eski istemcinin gönderdiği fiyat yok sayılır. Fiyatı olmayan satır fiyatsız teslim edilir. Aynı anahtarla tekrar, ilk yazılan fiyatı kullanır.
- **Tezgah satışında** fiyat formda yazılır ve harekete geçer (`Inventory.Price.View`).
- **Açık belgede fiyat** tek başına değiştirilebilir (`PUT /api/orders/{id}/prices`); teslim edilmişi değiştirmez. Belge geçmişine "Fiyat: eski → yeni" yazılır ve yalnız fiyat gören okur.
- **Yazılmış satışın düzeltmesi yalnız eklenir:** `SalePriceCorrections` (hareket, ürün, sıra; yeni ve önceki fiyat, para birimi, kur, not, kim, ne zaman), benzersiz `(MovementId, ProductId, Sequence)`, EF koruması ve `INSTEAD OF UPDATE, DELETE` tetikleyicisi. Fiyat **temel birim başınadır**. Yalnız `Sale` ve `Deliver`; geri alınmış satışın fiyatı değişmez, fiyat boşa çevrilemez. İstek gördüğü sırayı gönderir; eşzamanlı yazmada biri 409. Değişmeyen fiyat satır yazmaz.
- **Geçerli satış fiyatı** en büyük sıralı düzeltmedir, yoksa hareket satırlarının temel birime çevrilmiş fiyatı (satırlar aynı fiyatı taşımıyorsa boş; farklı birimlerde "aynı fiyat" için aşağıdaki eke bakın).
- **Yetki.** Fiyat yazmak her zaman `Inventory.Price.View` ister. Boş fiyatı doldurmak: açık belgede **Aç / düzenle** ile, yazılmış satışta lokasyonda **İşlem** erişimiyle; ek izin aranmaz. Yazılmış fiyatı değiştirmek ayrıca `Inventory.Price.Change` ister (başlangıçta Şube Sorumlusu; Yönetici her izne sahiptir). Ürün eklerken belgedeki fiyatın üstüne farklı bir fiyat yazmak da değiştirmektir.
- **Okuyanlar geçerli fiyatı görür:** `reporting.MovementLines` (ve ondan okuyan raporlar ve Excel), teslim fişi ve fiş listesi dışa aktarımı, "son satış fiyatı" ipucu. Görünümde düzeltilmiş fiyat satırın girilen birimine çevrilir; motorun partilere böldüğü, birimin boyu bilinmeyen satırlarda temel birim başına gösterilir.

## Considered Options

- **Teslimde elle fiyat.** Reddedildi (S29). Fiyat konuşulduğu yerde girilir; yetkisiz teslim fiyatı siliyordu.
- **Hareket satırını güncellemek.** Reddedildi. Defter değişmezdir; iz kalmazdı.
- **Satışı geri alıp yeniden yazmak.** Reddedildi. Stok ve teslim fişi boş yere değişirdi.

## Consequences

- **Kalıcı biçim:** düzeltme kaydındaki fiyat temel birim başınadır.
- Fatura aşaması fişin geçerli fiyatını okur; faturalanan fiyatın dondurulması o aşamada eklenir.
- Satış raporları (11) tutarı `reporting.MovementLines`'tan alır. Ters hareket satırı fiyat taşımaz; asıl satırın geçerli fiyatıyla düşülür. **Ek not (T2-11, ADR 0024):** böyle yapılmadı. Raporlar `reporting.SaleLines`'ı okur, düzeltilen satır düzeltme fiyatı × temel miktardır, geri alınan satış hiçbir toplamda yoktur; temel birim fiyatının yuvarlama kaybı orada yazılıdır (kayıp 2026-12-30 ekiyle giderildi).
- Geri dönüş sırası ADR 0017'dedir; düzeltme kaydı varsa Inventory göçü geri dönmez.

## Ek: temel birim fiyatı 8 ondalıktır (2026-12-30)

4 ondalık kutu satışında para kaybettiriyordu: 12'lik kutunun 100 TRY'si 8,3333 tutuluyor, 1.000 kutu 99.999,60 ediyordu. Yukarıdaki "4 ondalık" cümleleri temel birim fiyatı için artık geçerli değildir.

- **Saklama.** Temel birim fiyatı sütunları `decimal(22,8)`'dir (hareket satırı, fiyat düzeltmesi, parti maliyeti ve maliyet düzeltmesi). Başka birimden hesaplanan fiyat 8 ondalığa yuvarlanır; elle yazılan fiyat yine en çok 4 ondalıklıdır. Pencere geçerli fiyatı okuduğu gibi geri gönderirse aynı fiyat sayılır.
- **Farklı birimdeki satırların tek fiyatı.** Bir satışta aynı kartın farklı birimdeki satırları ancak iki koşulla tek fiyatlıdır: fiyatlar 4 ondalığa kadar aynıdır ve geçerli fiyat (en büyük birimin fiyatı) satırın parasını 0,005'ten az oynatır. Para birimi ve kur da aynı olmalıdır. Yoksa fişte "Farklı fiyatlar" yazar ve geçerli fiyat boştur.
- **Gösterim.** Ekranlar en çok 4 ondalık gösterir. İki düzeltme penceresi (satış fiyatı, alış fiyatı) ve Excel tam değeri verir.
- **Eski kayıt.** 8,3333 olarak kalmış bir satış, düzeltme penceresinde kutu başına 100 kaydedilerek onarılır. Kendiliğinden değişmez.
- **Sınırlar.** 0,005 sınırı defter satırı başınadır; birçok satırın küçük farkları toplanabilir. Hareket Geçmişi'nde girilen birime çevrilmiş fiyat 10^20 ya da daha büyükse boş görünür. Temel birime çevrilince sütuna sığmayacak kadar büyük fiyat reddedilir.
- **Göçler ve geri dönüş** ADR 0013'tedir.

## Ek: kur teslimden sonra fişten toplu yazılır (2027-01-01)

Fatura başka programda kesilir; fatura günündeki kur teslimden sonra belli olur. Teslim fişinde **Kur gir** her para birimi için tek kur ister (`POST /api/delivery-notes/{id}/rates`).

- **Yazılan şey** her satır için sıradan bir `SalePriceCorrections` kaydıdır: geçerli fiyat ve para birimi aynen, yalnız kur yeni. Hepsi tek yazmada eklenir ya da hiçbiri. Satır başına görülen sıra gönderilir; biri değiştiyse 409.
- **Yetki değişmedi.** Kursuz dövizli fiyat yazılmış fiyattır: `Inventory.Price.View`, `Inventory.Price.Change` ve lokasyonda **İşlem** erişimi gerekir.
- **Aynı istek yeniden gelirse** kendi yazdığı kayıtları bulur ve yeni kayıt eklemez; ayrı bir anahtar saklanmaz.
- **Tutar korunur.** Düzeltilen satırın tutarı temel birim fiyatı × temel miktardır (ADR 0024); çok büyük miktarda bu, kutu fiyatı × kutu sayısından kuruş farklı çıkabilir. Böyle bir ürüne kur tek başına yazılmaz; aynı kart fişte farklı fiyatlarla satıldıysa da yazılmaz. İkisi de "Fiyatı düzelt" ile yazılır. Denetim ürün başınadır; çok satırlı bir raporun genel toplamında satır altı farklar birikebilir.
- **"Kur yok"** işareti, "Kuru girilmemiş" süzgeci ve Excel sütunu ("Kur durumu") tek kuraldan (`SalePriceReader.LackingRate`) okunur, yalnız fiyat görene gösterilir. Geri alınmış satış sayılmaz.
