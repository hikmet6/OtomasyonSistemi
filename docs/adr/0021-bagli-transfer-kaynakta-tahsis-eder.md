# Bağlı transfer kaynakta tahsis eder; mal varışta siparişin Gidecekler'ine girer

Durum: kabul edildi (2026-12-29).

T2 issue 08: sipariş kaleminin bir kısmı ya da tamamı başka lokasyondan istenir; mal o siparişe **bağlı** bir transferle gelir, teslim lokasyonunun Gidecekler'ine siparişin belgesiyle girer ve oradan teslim edilir. Bağlı mal hiçbir adımda kendiliğinden başkasına gitmez. Her siparişin kendi `TR-` ve `SF-` numarası olur (S32: a, sahip 2026-12-28). Bu ADR ADR 0016'nın, 0017'nin ve 0020'nin bazı cümlelerini değiştirir; oralarda ek not vardır. Tezgah bölümü en alttadır.

## Bağ

- **Bağ transferin üstündedir:** `Transfers.OrderId` (FK `Reservations`, süzgeçli indeks) ve `TransferLines.AllocatedQuantity` (0 ≤ tahsis ≤ miktar). Sipariş satırında kaynak lokasyon kolonu **yoktur**: bir satır iki lokasyondan istenebilir (iki transfer), bağ ürün üstünden kurulur. ADR 0016'nın devrettiği kolonun yerini bu alır.
- Bağlı transfer tek siparişindir, hedefi siparişin lokasyonudur; bir siparişin birden çok bağlı transferi olabilir. `OrderId` yazıldıktan sonra değişmez ve silinmez, iptalde de: etkisi siparişin o anki durumundan okunur, "bağı çöz" işlemi yoktur.
- **Açış** (`POST /api/orders/{id}/fetches`, "Depodan getir"): açık Sipariş'te, en çok Bekleyen kadar. Sipariş, transfer, iki taraftaki tahsis ve geçmiş tek transaction'dadır; anahtar siparişin olayında tutulur, transfer kimliği aynı anahtardan ayrı önekle üretilir. İzin: sipariş açma izni + siparişin lokasyonunda İşlem + gönderende en az Görüntüle. `Transfers.Create` istenmez, yeni izin yoktur.

## Kaynakta tahsis

- Açışta her satırın **tamamı** gönderende tahsis edilir (`ProductAllocations(ürün, gönderen)`'e eklenir). Gönderenin Satılabilir'i yetmiyorsa açılmaz (400). Bağsız transfer istekleri bu hesaptan düşülmez: mal tutmazlar, müşteri öncelenir.
- **Değişmez:** `ProductAllocations` = o lokasyondaki sipariş satırı tahsisi + oradan çıkan Hazırlanıyor bağlı transferlerin satır tahsisi ≤ Raf + Gelenler.
- **Motor korur, servis değil** (`StockPosting.Allocation.cs`). Reddetme ve budama ADR 0016'daki gibidir, bağlı transfer satırı da bir paydır; öncelik ve teslim tarihi siparişindir. 409 yanıtı `TR-` numarasını söyler. Budama siparişin geçmişine `AllocationTrimmed` (not: `TR-`) yazar, eksik kalan siparişte yeniden Bekleyen olur. Aşmak yine yalnız `Inventory.Allocation.Override` ile olur.
- **Toplama** transferin kendi tahsisini tüketir (Satılabilir iki kez azalmaz); tahsisten fazlası 409. Rafa geri alınan ya da toplaması geri alınan mal, sipariş hâlâ bekliyorsa yeniden tahsis edilir, beklemiyorsa serbest kalır.
- "Araç çıktı" transferin kalan tahsisini bırakır: gönderilmeyen miktar siparişte Bekleyen'dir.
- Toplandıktan sonra (Gidecekler, Yoldaki, hedefin Gidecekler'i) aşma yoktur: mal yalnız kendi belgesiyle hareket eder.

## Siparişte "Bağlı"

- **Saklanmaz, türetilir** (`OrderGoods.ComingAsync`): bağlı transferlerin satır tahsisi + transfer belgesiyle duran bakiyesi (gönderenin Gidecekler'i ve Yoldaki). Sipariş sayfasında "Yolda/istenen" kolonudur.
- **Bekleyen = istenen − teslim edilen − belge alanındaki − tahsisli − Bağlı.**
- **Raftan alınabilir = istenen − teslim edilen − belge alanındaki − Bağlı:** yoldaki miktar siparişin lokasyonunun rafından ikinci kez verilmez (409). Önce istek geri çekilir.

## Teslim alma

- Yeni hareket türü **yoktur**: `TransferReceipt` (21) hedefte Gidecekler'e de yazabilir, yalnız transferin siparişinin belgesiyle. Ürün başına siparişin ihtiyacı kadarı (istenen − teslim edilen − belge alanındaki; rafta onun için tahsisli duran da ihtiyaca dahildir, o tahsis bırakılır) siparişin Gidecekler'ine, kalanı belgesiz Gelenler'e girer. Kapanmış ya da iptal edilmiş siparişin hepsi Gelenler'e girer.
- Motor siparişin kilidi altında sınırı yeniden denetler. Bölme artık uymuyorsa servis bir kez yeniden böler, yine uymazsa 409 ("Siparişin ihtiyacı bu arada değişti; tekrar deneyin."). Teslim alma sırasında siparişin artırılması da sayılır.
- Aynı anahtarın tekrarı bölmeyi yazılmış hareketten kurar. Cevapta `ForOrder` (ürün, miktar) vardır.

## Kilit sırası

`AllocationStore`'un sınıf açıklamasındadır: (1) tahsis satırları, hepsi birden, (lokasyon, ürün) sırasıyla → (2) raflar → (3) partiler → (4) bakiyeler → (5) transfer başlığı ve satırları → (6) sipariş başlığı ve satırları (birkaçsa kimlik sırasıyla) → (7) toplama listesi → (8) hareket. Bir işlem gerekmeyenleri atlar, geri dönmez. Başkalarının tahsisini budayan hareket, belge adımından önce bütün sipariş başlıklarını alır; budanan transfer satırı için başlık gerekmez, çünkü o satırın tahsisini yazan herkes (1)'i tutar.

## Vazgeçme ve değişiklik

İptal ve azaltma yalnız **toplanmamış** tahsisi bırakır; toplanmış ve yola çıkmış mal yerinde kalır, sahipsiz kalan kısım serbest stoğa düşer.

| Ne zaman | Olan |
|---|---|
| Toplanmadan önce iptal | Transfer aynı transaction'da İptal olur ("Sipariş iptal edildi"), tahsis ve toplama listesi kapanır; stok hareketi yok |
| Depoda toplandıktan sonra | Transfer Hazırlanıyor kalır, listesi kapanır; **"Araç çıktı" reddedilir** ve depo malı rafa geri alır; son geri alma transferi İptal eder |
| Yoldayken | Transfer sürer; teslim almada hepsi mağazanın Gelenler'ine |
| Mağazaya geldikten sonra | Bugünkü iptal: mal aynı işlemde rafa, seçilmezse Gelenler'e döner |
| Miktar azaltma | Önce Bekleyen, sonra mağaza tahsisi, sonra depodaki toplanmamış tahsis (yeni transferden başlayarak) bırakılır; alt sınır bugünkü gibi teslim + belgedeki |

- **İsteği geri çek** (sipariş tarafı, açık ya da teslim edilmiş siparişte; iptal edilmişte değil): transferin Gidecekler'de malı yoksa transfer İptal olur; varsa 409 ("Depo topladı; rafa geri almayı depo yapar.").
- Rafa dönen malı sipariş artık istemiyorsa transfer kendiliğinden İptal olur; gerekçesi nedeni söyler (iptal, teslim, azaltma ya da mal başka yerden karşılandı).
- **Depo iptali** (gerekçeli, var olan transfer iptali) bağlı tahsisi bırakır; sipariş yeniden Bekleyen'dir.
- **Eksik**, gönderen karar verene kadar Bağlı'dadır; "gönderende kalmış" ya da "kayıp" sonrası Bekleyen'dir, kendiliğinden yeniden tahsis yoktur. **Fazla** mal S30 akışıyla eklenir ve teslim almada aynı bölmeden geçer. Teslim alma geri alınmaz (ADR 0020).
- **Depo müşteri adı görmez;** bağlı transferde `MS-` numarasını, Acil olup olmadığını ve iptal edildiğini görür. Sevk fişine de yalnız `MS-` yazılır.

## İkmal

Bağlı mal müşterinindir, mağazanın eksiğini kapatmaz. İkmal Önerisi ile Min Altı / Maks Üstü, teslim alan lokasyona gelen bağlı transferlerden yalnız **siparişin artık istemediği** fazlayı sayar. İptal edilmiş siparişin yalnız yoldaki malı sayılır (depoda toplanmış olan gönderilmez); teslim edilmiş siparişin toplanmış ve yoldaki malı sayılır, toplanmamışı sayılmaz (depoya iptal etmesi söylenir). "Gönderende boşta" bağlı transferin miktarını ayrıca düşmez: tahsisi Satılabilir'den zaten düşülmüştür.

## Considered Options

- **Sipariş satırında kaynak lokasyon kolonu** (plan, ADR 0016 devri). Reddedildi. "İki kaynaktan bir satır"ı taşıyamaz.
- **Korumayı serviste denetlemek.** Reddedildi. Satış, sayım, fire ve toplama ayrı yollardır; kilit altında tek denetim motordadır.
- **Teslim alma için yeni hareket türü.** Reddedildi. 21'in hedefi ve belgesi yeter.
- **İki müşterinin malını tek transfer ve tek fişle göndermek** (S32 b). Reddedildi.
- **Teslim almayı ve teslimi tek harekette birleştirmek.** Reddedildi.

## Consequences

- **Kalıcı biçimler:** `Transfers.OrderId`, `TransferLines.AllocatedQuantity`; `OrderEventKind` 11 `Requested`, 12 `Arrived`, 13 `RequestReleased` (not: `TR-` ve neden); sipariş belgesiyle Gidecekler'e giren `TransferReceipt` satırları; `ProductAllocations`'ın transfer tahsisini de içermesi (Stok Durumu, arama ve Satılabilir bunu kendiliğinden gösterir).
- **Göç ve geri dönüş.** Tek Inventory göçü `AddOrderTransfers` (iki kolon, kontrol, FK, indeks; ayrıca siparişin alanına giren mal için `StockMovementLines` indeksi). Bağlı transfer varsa `Down` THROW 50007 ile reddeder; yedekten dönülür. Yeni Reporting göçü yoktur. Sıradaki boş hata numarası 50008'dir.
- Siparişin "Hareketleri gör" listesi ona mal getiren teslim almaları da gösterir. Excel: transfer ve transfer satırlarında "Sipariş no", Gidecekler'de "Depodan gelen".
- Teslim edilip kapanmış siparişin öbür transferi açık kalabilir; depo ekranları malın artık beklenmediğini söyler. Depo onu iptal edebilir, rafa geri alabilir ya da gönderir (mal mağazanın Gelenler'ine girer); mağaza toplanmamışsa isteği geri çekebilir.
- Depodan isteyecek satış personeline depoda **Görüntüle** erişimi verilmelidir.

Kabul edilen sonuçlar:

- Yola eklenen fazla mal, aynı siparişin mağazadaki kendi tahsisinin yerini alır.
- Kilitsiz bir ekran okuması bir an eski olabilir.
- Mal yoldayken iki rafa geri almayı geri almak, hangi sırayla yapıldığına göre farklı sonuç verebilir (ADR 0016'daki ek not).
- Sayımın tahsisini sıfırladığı bağlı transfer, depo iptal edene ya da istek geri çekilene kadar açık kalır.

## Tezgah (08b)

- **"Perakende" carisi:** ad vermeyen müşteri için sıradan bir müşteri kartıdır; kimliği firmadan üretilir, yoksa açılışta açılır ve sistem bir daha değiştirmez. Pasife alınır ya da "Müşteri" işareti kaldırılırsa tezgahtaki düğmesi görünmez. Cari Excel'inde onun kodunu başka bir unvanla taşıyan satır reddedilir (başka kurulumun dosyasında o kod başka bir caridir).
- **Açış** (`/depodan-getir`): `CreateOrderRequest.SourceBranchId` ile sipariş, transfer ve tahsis tek transaction'da yazılır; her satır tamamen o lokasyondan istenir, mağaza rafından tahsis edilmez. Aynı anahtar aynı belgeleri bulur. Ayırmada reddedilir. İzinler "Depodan getir"inkilerdir. Acil önceliği istemci gönderir; fiyat isteğe bağlıdır (`Price.View`).
- **Toplama listesi kendiliğinden açılır,** commit'ten sonra, ayrı transaction'da, isteğin bir sonucu olarak: satıcının adıyla, ama depoda hakkı aranmadan ve ona hak vermeden. Açılamazsa sipariş durur, günlüğe yazılır ve depo elle açar. Tekrarlanan istek eksik listeyi açar, kapatılmış olanı yeniden açmaz. Sipariş sayfasındaki "Depodan getir" liste açmaz.
- Commit'ten sonra istemcinin bağlantıyı kesmesi ne listeyi ne canlı sinyalleri durdurur.
- **"Teslim al ve teslim et":** art arda iki belge (teslim alma, sonra cevaptaki `ForOrder`'ın teslimi), yeni uç yoktur. Siparişin daha önce hazır olan malı yalnız istenirse eklenir. Teslim reddedilirse mal Gidecekler'de bekler; yanıtı kaybolursa sayfa vermeden önce teslim fişlerine bakılmasını söyler. `Transfers.Receive`, `Transfers.View` ve teslim izni gerekir.
- Kabul edilenler: penceredeki miktarlar yoldaki malla dolu gelir; açık pencere açıldığı andaki rakamları tutar, eskimişse sunucu reddeder.

## T2-09 ile değişenler (ADR 0022)

- **"Mağazaya geldikten sonra" iptal** malı rafa ya da Gelenler'e yazmaz: mal siparişin Gidecekler'inde "rafa geri alınacak" olarak bekler ve o ana kadar satılabilir değildir. Mağaza rafından toplanıp Gidecekler'de duran mal için de aynıdır.
- **"Depoda toplandıktan sonra" iptal** değişmedi; depo malı artık "Rafa Geri Al" sayfasından da rafa koyar, iptalli siparişin transferi "Araç bekleyen" sayılmaz.
- **Azaltma** mağazada toplanmış malı da yerinde bırakır; alt sınır yalnız teslim edilendir.
- **Kilit sırasının sonuna** dağıtım listesi satırı eklendi (hareketten sonra).
- 50008 `AddDistributionLists`'e verildi; sıradaki boş hata numarası 50009'dur.
