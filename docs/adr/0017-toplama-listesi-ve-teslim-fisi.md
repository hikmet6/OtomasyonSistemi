# Toplama listesi stok tutmayan bir öneridir; her toplama Gidecekler'e bir harekettir ve her teslim, defterin üstünde satırsız numaralı bir fiştir

Durum: kabul edildi (2026-12-27).

T2 issue 04: sipariş raf, parti ve muhafaza seçmez (ADR 0016); seçim toplarken yapılır, mal teslimden önce Gidecekler'de siparişe bağlı bekler ve her teslim numaralı bir fiş alır (S11). Sipariş toplanmadan tezgahta raftan da verilebilir (S13); siparişsiz tezgah satışı da fiş alır (S28). Transfer (06) ve depodan getir (08) aynı listeyi kullanacaktır.

## Toplama listesi

- **Kendi tabloları:** `PickLists`, `PickListLines`, `PickListPicks`; kod `TL-000001` (dizi `PickListCodes`), kimlik işlem anahtarından (`picklist:` öneki). Yeni `DocumentKind` yoktur. Satırlar yazıldıktan sonra değişmez; toplanan miktar `PickListPicks` satırlarından, geri alınan hareketler sayılmadan türetilir.
- **Kaynak genel bir belge başvurusudur** (`SourceDocumentKind`, `SourceDocumentId`; `PickSources`). Bugün yalnız `Sipariş` kaynaktır; **Ayırma** için liste açılmaz, malı zaten Ayrılanlar'dadır. Bir kaynağın aynı anda tek açık listesi olur (süzgeçli benzersiz indeks; ikinci istek 409 ve var olan liste).
- **Stok yazmaz, tutmaz, kilitlemez.** Liste siparişin yalnız **tahsisli** miktarını akıllı seçim sırasıyla raflara ve Gelenler'e dağıtır; sayımdaki rafları atlar, karşılanamayan kısım rafsız satır olur. Çalışan başka raftan ya da başka miktarda toplayabilir; farkı hareket ve `PickListPicks` gösterir.
- **Toplama bir harekettir** (`MovementKind.Pick = 19`): Raf ya da Gelenler → Gidecekler, sipariş belgesiyle (`POST /api/picking/{id}/pick`). Kendi malını raftan aldığı için kendi tahsisini tüketir; Satılabilir iki kez azalmaz (ADR 0016). Tahsis politikası "reddet"tir. Liste satırı planladığından, sipariş istediğinden fazlasını alamaz; iki sınır da kilit altında yeniden denetlenir.
- **Gidecekler'e giren her mal bu uçtan geçer.** Kağıttan giriş de aynı uçtur.
- **Parti yalnız gerektiğinde adlandırılır:** malın lotu varsa ya da çalışan raf satırına dokunduysa. Yoksa motor raftaki partilerden seçer; öbür türlü iki partide duran yeterli mal reddedilirdi.
- **Kapanış** (`PickCloseKind`): `Completed = 1` bütün satırlar toplandı; `Manual = 2` gerekçeyle "Listeyi kapat"; `SourceDone = 3` kaynak kapandı ya da listeden alınacak bir şey kalmadı. İptal edilen siparişin listesi aynı transaction'da kapanır. Kapalı listede toplanan mal Gidecekler'de kalır.
- **Toplama geri alınınca** sistemin kapattığı liste yeniden açılır (kaynağın başka açık listesi yoksa). **Elle kapatılan liste kapalı kalır.** Durum okurken onarılır (ADR 0009).
- **Gidecekler'den rafa dönüş** yeni bir tür değildir: sipariş belgesiyle `Unreserve`, kaynağı Gidecekler ya da Ayrılanlar.
- **"Bulunamadı"** (T2-05, ADR 0019) satırı ve listeyi değiştirmez: ayrı kayıttır ve rafa sayım görevi açar. Görevi açık raf her öneride sona düşer, işaretleyen satıra bir daha önerilmez.

## Teslim fişi

- **`DeliveryNotes`:** kod `TF-000001` (dizi `DeliveryNoteCodes`), tüm lokasyonlar için tek seri; lokasyon, müşteri, varsa belge, hareket, isteğe bağlı "teslim alan" (en çok 100 karakter; doluysa istek özetine girer). Her `Deliver` ve her `Sale` hareketinin tam bir fişi vardır (benzersiz `MovementId`); iç kullanımın fişi yoktur.
- **Satır tablosu yoktur.** Ürün, miktar ve birim defterden, fiyat geçerli satış fiyatından okunur (ADR 0018); fişe fiyat yazılmaz.
- **Fiş yalnız eklenir** (tetikleyici). **"İptal edildi" saklanmaz**, hareketinin geri alınmış olmasından türetilir; ekranda ve basılı her sayfada yazar. Basılı fiş firma adını taşır (`ICompanyDirectory`).
- **Raftan doğrudan teslim** (S13) aynı teslim ucudur (`Deliver`, satırda raf, isteğe bağlı parti ve muhafaza). Yalnız `Sipariş` içindir; sipariş istediğinden fazlasını alamaz.

## Kilit sırası ve numaralar

- ADR 0016'nın sırası değişmez: tahsis satırları → raflar → partiler → bakiyeler → belge. Toplamada belge adımı önce siparişi, sonra liste satırını kilitler; planlanan miktar o kilit altında yeniden toplanır. Fiş yalnız ekleme yapar, yeni kilit getirmez.
- **Numara en son alınır** (`PostingDocumentHeader.Adding`): reddedebilecek her denetimden sonra. Reddedilen işlem numara tüketmez (ADR 0009). Boşluk yine olabilir (numara alındıktan sonra bağlantının kopması gibi); fiş mali belge değildir.

## Considered Options

- **Raflama tablolarını toplamayla ortaklaştırmak.** Reddedildi. Raflamanın kaynağı mal kabul ve Gelenler'dir; toplamanın planı, sınırı ve kapanışı başkadır.
- **Listenin malı ayırması ya da rafı kilitlemesi.** Reddedildi. Tahsis zaten korur; raf seçimi bir öneridir.
- **Fişin kendi satır tablosu.** Reddedildi. Defter değişmezdir; ikinci kopya ondan ayrışabilirdi.
- **Fişte "iptal" bayrağı.** Reddedildi. Geri alma defterdedir.

## Consequences

- **Kalıcı biçimler:** `TL-` ve `TF-` serileri, `MovementKind` 19, `PickCloseKind` sayıları, `LiveTopic.Picking = 9`.
- **Ekranlar ve uçlar:** `/toplama`, `/gidecekler`, `/teslim-fisleri`; Bekleyen İşler "Toplanacak" (tahsisli miktarı olan açık Sipariş) ve "Teslim bekleyen" (Gidecekler'de malı olan belge).
- **İzinler:** `Inventory.PickList.View/Execute/Export`, `Inventory.DeliveryNotes.View/Export`. Teslim yine **Teslim et** iznidir; başlangıçta Depo Personeli toplar, teslim edemez.
- **Geri dönüş.** Reporting göçü (`AddSalePriceViews`) Inventory `AddPickingAndDelivery`'den önce geri alınır (ADR 0013). Toplama hareketi, teslim fişi ya da fiyat düzeltmesi varsa Inventory göçü geri dönmez (THROW 50003); **başlamadan önce** bakılır, varsa yedekten dönülür.
- **Ek (2026-12-30, ADR 0018).** Dörtten çok ondalıklı bir birim fiyat yazıldıktan sonra Inventory `WidenDerivedPrices` geri dönmez (SQL hatası 50010); yedekten dönülür.
- 27.12.2026'dan önceki satış ve teslimlerin fişi yoktur; sonradan üretilmez.

## T2-08 ile değişenler (ADR 0021)

- Toplama listesinin kaynağı Sipariş ve **Transfer**'dir (ADR 0020). Bağlı transferin listesi yalnız transferin tahsisli miktarını planlar; acil siparişin açık listeleri listede üsttedir.
- Gidecekler'e mal yalnız bu uçtan girmez: bağlı transferin "Teslim al"ı da siparişin Gidecekler'ine yazar.
- Sipariş, istediğinden başka lokasyondan gelecek olan (Bağlı) düşülmüş kadarını alabilir.
- Bağlı malın toplanmasında belge adımı transferi, sonra siparişi, sonra listeyi kilitler.
- İptal edilen siparişin, bağlı transferlerinin açık listeleri de aynı transaction'da kapanır.

## T2-09 ile değişenler (ADR 0022)

- **Gidecekler'den rafa dönüş** yine `Unreserve`'dür; artık iptal ya da azaltmanın kendisi yazmaz, çalışan rafa koyunca yazılır. Dönen malın muhafaza durumu değiştirilebilir, parti aynı kalır.
- **Teslim,** raftan olsun belge alanından olsun, siparişin istediğiyle sınırlıdır.
- **"Fiş yeni kilit getirmez"** artık dağıtım listesindeki sipariş için doğru değildir: teslim, kilit sırasının sonunda liste satırını alır ve listeyi kapatabilir. Açık listedeki siparişin fiş zamanı listenin açılışından sonraya yazılır.
