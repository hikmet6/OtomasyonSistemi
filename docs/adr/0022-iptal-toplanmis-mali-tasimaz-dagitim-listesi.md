# İptal ve azaltma toplanmış malı taşımaz; rafa geri alınacaklar türetilir; dağıtım listesi numaralı ve silinebilir belgedir

Durum: kabul edildi (2026-12-29).

T2 issue 09: Gidecekler'deki mal araca numaralı bir listeyle yüklenir, artık istenmeyen mal ise bir çalışan onu rafa koyana kadar kaybolmadan bekler. Sahip kararları: iptal ya da azaltma malı rafa dönmüş saymaz (S33: a); dağıtım listesi numaralı belgedir ve eskisi ileride silinebilmelidir (S34: b). Bu ADR ADR 0016'nın, 0017'nin ve 0021'in bazı cümlelerini değiştirir; oralarda ek not vardır.

## İptal ve azaltma mal taşımaz

- **İptal** tahsisi bırakır ve açık toplama listesini kapatır; stok hareketi yazmaz. Ayrılanlar ve Gidecekler'deki mal yerinde durur, sipariş iptalli ve **açık** kalır, son mal rafa dönünce motor kapatır. İptal edilmiş siparişi hiçbir şey yeniden açmaz (`OrderEventKind.Reopened` artık yazılmaz).
- **Azaltma** teslim edilenin altına inemez; belgedeki mal alt sınır değildir. Miktar yeniden artırılırsa belgedeki mal kendiliğinden siparişindir, raftan yeniden tahsis edilmez.
- **İstenmeyen mal teslim edilemez.** Siparişin her teslimi (belge alanından da) kilit altında istenen miktarla sınırlıdır; iptal edilmiş siparişten teslim 409'dur. Satırsız teslim yalnız teslim edilebilir malı yazar.
- **İstenen hiçbir şeyi kalmayan** açık sipariş (iptalli, ya da hepsi teslim edilmiş ama belgesinde mal duran) gecikmiş sayılmaz, teslim bekleyen sayılmaz; iptalli siparişin bağlı transferi araç beklemez. Ayırma bu kuralların dışındadır.

## Rafa geri alınacaklar

- **Saklanmaz, türetilir** (`PutBackService`; tablo ve göç yok). Sipariş türünde, ürün başına: iptalliyse belgedeki malın tümü, değilse `max(0, belgedeki − max(0, istenen − teslim edilen))` (`OrderRules.PutBack`, tek yer). Ayrıca Hazırlanıyor durumunda, siparişi iptal edilmiş **bağlı transferin** gönderen Gidecekler'indeki mal. Siparişi süren, teslim edilemeyen mal listeye girmez.
- **Rafa koyma var olan iki uçtan yazılır** (`/api/orders/{id}/return`, `/api/transfers/{id}/return`; hareket `Unreserve`). Satır parti ve muhafaza durumunu taşır; hedef durum değiştirilebilir ve ayrı izin istemez (S21). Listeden gelen istek (`OnlyUnwanted`) kilit altında "hâlâ istenmiyor mu" diye denetlenir; sipariş değiştiyse 409.
- **Önerilen raf** defterden okunur (`HeldShelves`): malın toplandığı raflar, hareketler zaman sırasıyla yürütülerek; raf sayımdaysa ya da pasifse Gelenler ve nedeni. Bu lokasyonda toplanmamış mal (depodan gelen) için ürünün şu an durduğu raf, o da yoksa Gelenler.
- Kullanıcı yalnız yapabileceği satırları görür: sipariş satırı için sipariş iptali izni, transfer satırı için transfer açma izni, ikisinde de lokasyonda İşlem.

## Motor

- Sipariş istediği miktarı yalnız kendi formuyla değiştirir. Geri almanın miktarı yükseltmesi ve iptali kaldırması **silindi** (ADR 0016'daki E-1, E-9, E-10, P-24). "Geri al" malı belgeye döndürür; istenmiyorsa listede görünür. Teslim edilip kapanmış sipariş, eski bir rafa dönüş geri alınınca mal listede görünsün diye yeniden açılabilir.
- **Kalan ret:** mal başka lokasyondan gelirken rafa geri almanın geri alınması aynı malı iki kez verecekse 409 (ADR 0021).
- **İleri bir hareket** siparişe istediğinden fazlasını verecekse motor hata fırlatır (`InvalidOperationException`): `OrderTake` onu önceden reddetmiş olmalıydı.

## Dağıtım listesi

- **Saklanan, numaralı belgedir** (`DL-000001`, dizi `DistributionListCodes`, önbelleksiz; numara her denetimden sonra çekilir, yeniden verilmez). Tek lokasyon, 1–50 sipariş. Saklanan: siparişler (sıra) ve **yazıldığı andaki** kalemler (ürün, Gidecekler'deki teslim edilebilir miktar). Ad, adres, telefon saklanmaz; basarken cari karttan okunur.
- **Stok ve satış yazmaz, mal tutmaz.** Listedeki sipariş yine tezgahtan, sipariş sayfasından teslim edilir, azaltılır, iptal edilir. Yalnız tür Sipariş, iptalsiz, carisi aktif ve teslim edilecek malı olan sipariş girer.
- **Bir sipariş aynı anda tek açık listededir:** süzgeçli benzersiz indeks (`DistributionListOrders.IsOpen`).
- **Teslim bağı saklanmaz, türetilir** (`DistributionProgress`): siparişin, liste açıldıktan sonra ve kapanmadan önce (kapanış anı dahil) yazılmış teslim fişleri; yalnız **siparişin kendi alanlarından** çıkan mal (tezgahta raftan verilen araçta değildi). Kapanmadan önce geri alınmış teslim sayılmaz; kapanıştan sonraki geri alma ve iptal kapalı listenin görünüşünü değiştirmez.
- **Kendiliğinden kapanır**, her siparişi bitince: iptal edilmiş, ya da listedeki her ürün ya listeden teslim edilmiş ya da siparişin toplam teslimi artık istediğine yetişmiş (azaltma). Teslim, iptal ve miktar değişikliğiyle aynı transaction'da (`DistributionListCloser`). Elle "Listeyi kapat"; kapalı liste yeniden açılmaz.
- **Kilit sırasının son adımı liste satırıdır** (ADR 0016 ve 0021'deki sıraya 9. adım, `AllocationStore`). Liste yapmak sipariş başlıklarını kimlik sırasıyla kilitler.
- **Listeden teslim** (`DeliverOrderRequest.DistributionListId`) sipariş başına var olan teslim ucudur; her birinin kendi anahtarı ve `TF-` fişi vardır. Kimlik istek özetine girer, saklanmaz. Liste açık, siparişin ve ürün başına miktar en çok *listedeki − bu listeden teslim edilen* olmalıdır; raftan satır kabul edilmez. Yoksa iki cihaz, sonradan toplanmış fazladan malı aynı kağıttan iki kez verirdi.
- **Silinebilir:** listeye hiçbir tablo, görünüm ya da hareket bağlanmaz; satırları basamaklı gider. Silme ucu yoktur (issue 14).
- **İzinler** yeni değildir: görme ve yazdırma sipariş görme; yapma, kapatma ve teslim **Teslim et**. Adres ve telefon cari detayı görene basılır.

## Considered Options

- **İptalde ve azaltmada malı hemen rafa yazmak** (S33 b). Reddedildi. Defter mal Gidecekler'deyken "rafta" derdi.
- **Rafa geri alınacaklar için tablo.** Reddedildi. Bakiye ve sipariş satırı yeter; ikinci kopya ayrışabilirdi.
- **Yalnız yazdırılan, saklanmayan liste** (S34 a). Sahip reddetti.
- **Liste numarasını teslim fişine ya da harekete yazmak.** Reddedildi. Fiş ve defter değiştirilemez; liste silinemez olurdu.

## Consequences

- **Kalıcı biçimler:** `DL-` serisi; `DistributionLists`, `DistributionListOrders`, `DistributionListItems`; istek özetinde `only:unwanted` ve `from:list:`. Yeni `MovementKind`, `OrderEventKind`, `LiveTopic` (liste `Reservations` yayar) ve izin yoktur.
- **Göç ve geri dönüş.** Tek Inventory göçü `AddDistributionLists`. Liste varsa `Down` THROW 50008 ile reddeder; yedekten dönülür. Sıradaki boş hata numarası 50009'dur. İptal ve azaltma kısmında göç yoktur; eski sürüme dönülecekse önce rafa geri alınacaklar boşaltılır. Bu değişiklikten önce iptal edilmiş siparişler kapalıdır ve öyle kalır.

Kabul edilen sınırlar:

- Liste yapıldıktan sonra toplanan mal aynı alanlardadır; tezgahta Gidecekler'den verilirse listenin sayılır.
- Son sipariş bitip liste kapanırken başka bir siparişin teslimi geri alınıyorsa liste onu teslim edilmiş sayar; kapalı liste sonra "Teslim edilmedi" gösterir. Hiçbir miktar yanlış olmaz, mal Gidecekler'de yeni listeye serbesttir.
- "Listeyi kapat" listeden teslimin denetimi ile fişin arasına girebilir: mal bir kez verilir, fiş kapanıştan sonraya düşer.
