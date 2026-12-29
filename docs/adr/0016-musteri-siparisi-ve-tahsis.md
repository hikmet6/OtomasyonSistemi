# Müşteri siparişi tek belgedir; tahsis stok hareketi değildir, ürün × lokasyon kilit satırında tutulur ve stok motoru korur

Durum: kabul edildi (2026-12-22).

T2 issue 03: elde olmayan ürüne de sipariş alınır (S8), eksik "bekleyen" durur, siparişe ayrılan mal izinsiz başkasına gitmez (S9) ve AYR- ayırması aynı belgede siparişe döner (S7). ADR 0009'un ince belgesi bunu taşıyamaz: siparişin mal taşımadan yazılan satırları ve tahsisi vardır.

## Belge

- **Tek başlık, iki tür** (`CustomerOrderType`: `Reservation = 1` Ayırma, `Order = 2` Sipariş). Kod adı `CustomerOrder`; tablo adı `inventory.Reservations` olarak kalır, çünkü eski Reporting göçleri view'leri bu adla kurar ve boş veritabanında Inventory göçleri önce koşar.
- **Numara ve belge türü.** Yeni her belge `MS-000001` serisindendir (dizi `CustomerOrderCodes`) ve defterde `DocumentKind.CustomerOrder = 2` ile anılır. Eski belgeler `AYR-` numarasıyla ve `DocumentKind.Reservation = 1` ile kalır; defter değiştirilemez. Her okuma belgenin satırda saklanan türünü kullanır.
- **Satır tablosu** (`CustomerOrderLines`, belge ve ürün başına tek satır): Siparişte istenen miktar, tahsis ve isteğe bağlı fiyat. Ayırmada miktarlar ADR 0009'daki gibi defterden okunur; satır yalnız fiyat için açılır.
- **Geçmiş** (`CustomerOrderEvents`, yalnız eklenir: EF koruması ve tetikleyici; türler `OrderEventKind`). Tahsis değişiklikleri defterde iz bırakmaz ve sonradan üretilemez.
- **Dönüşüm** tek yönlüdür: Ayırma → Sipariş. Kod, kimlik ve belge türü aynı kalır, mal Ayrılanlar'da durur, hareket yazılmaz; istenen miktar ürün başına teslim edilen + Ayrılanlar'daki olur.
- **Kapanış.** Ayırma bugünkü gibi bakiyeden kapanır. Sipariş, iptal edilmiş ve belge alanlarında malı kalmamışsa ya da her satırı tam teslim edilmişse kapanır (`OrderClosure`); okumalar Siparişi kapatmaz.
- **İptal edilmiş siparişin yeniden açılması.** "Geri al" belgenin alanına mal getirirse (iptalin rafa dönüşü ya da eski bir teslim geri alınınca) sipariş yeniden açılır (`Reopened`). İptalde bırakılan tahsis kendiliğinden geri gelmez; bekler.

## Tahsis

- **Tahsis stok hareketi değildir** ve bakiyeye yazılmaz; raf, parti, muhafaza seçmez. Satır başına `AllocatedQuantity`, `(ProductId, BranchId)` başına toplamı `ProductAllocations`'tadır. Toplam satırı aynı zamanda kilit satırıdır; sıfırda da kalır.
- **Satılabilir = Raf + Gelenler − tahsis** (`AvailableStock.Of`, tek tanım). **Değişmez:** her commit sonunda tahsis ≤ Raf + Gelenler.
- **Bekleyen** = istenen − teslim edilen − belge alanındaki − tahsisli (yalnız Sipariş).
- **Ne zaman yazılır.** Açılışta, ürün eklemede, miktar artırmada ve "Tahsis et"te, serbest mal kadar; ilk gelen alır. **Gelen mal kendiliğinden tahsis edilmez**; sipariş "malı geldi" diye uyarır. Acil sipariş başkasının tahsisini almaz.
- **Kilit sırası** her yazmada aynıdır: tahsis satırları (ürün sırasıyla) → raflar → partiler → bakiyeler → belge. Motor tahsis satırlarını planlamadan önce alır: Raf + Gelenler'i azaltabilecek her hareket ve her sipariş belgeli hareket. Hareketsiz sipariş işlemleri aynı satırları, sonra başlığı kilitler ve okunan `RowVersion`'ı doğrular (409). Kilitlenme (1205) motorun sınırıyla yeniden denenir.

## Hangi hareket reddedilir, hangisi tahsisi budar

`MovementRules.PolicyFor`; denetim hareket eklendikten sonra, commit'ten önce koşar (`StockPosting.Allocation.cs`).

- **Reddet:** satış, iç kullanım, ayırma, raftan teslim ve adı aşağıda geçmeyen her tür (gelecek transfer dahil). Yanıt 409'dur (`PostingFailureCode.Allocated = 6`): serbest miktar ve bu lokasyonda tahsisi tutan siparişler. Hiçbir şey yazılmaz.
- **Buda:** fire, hasarlıya alma, sayım farkı, ters hareket (mal kabul iptali dahil). Olmuş bir şeyin kaydıdır, engellenmez. Sıra: önce Normal sonra Acil; sonra teslim tarihi en uzak (boş en uzak); sonra en yeni. Budanan miktar bekleyene döner (`AllocationTrimmed`).
- **Aşma izni** `Inventory.Allocation.Override` (başlangıçta Şube Sorumlusu; Yönetici her izne sahiptir): reddedilecek işlem formdaki `OverrideAllocation` ile budar. Bayrak istek özetine girmez; aynı anahtarın tekrarı izinden önce yanıtlanır.
- **Siparişin kendi malı.** Belge alanından teslim Satılabilir'i değiştirmez. Kendi belgesiyle raftan alınan mal kendi tahsisini tüketir: Satılabilir iki kez azalmaz. Rafa geri alınan mal siparişe yeniden tahsis edilir.
- **Her azalma geçmişe yazılır.** Başka bir hareketin budaması `AllocationTrimmed`; siparişin kendi azalmaları (miktar azaltma, iptal, kendi malının raftan alınması, rafa geri almanın geri alınması) `AllocationReleased`, gerektiğinde nedeni notta.

## Sipariş kodu ve görünürlük

Sipariş kodu, kullanıcının **kendi lokasyonunda** gizli değildir. Tahsis reddi siparişi adıyla söylemek zorundadır; yoksa satıcı malın kime ayrıldığını öğrenemez ve aşma izni olana ne soracağını bilemez. Bu yüzden red yanıtı (kod ve miktar) ve Raf Sorgula'da Ayrılanlar satırının belge kodu sipariş görme izni aranmadan gider; müşteri ve fiyat gitmez, sipariş bağlantısı yalnız görme izniyle çıkar. Başka lokasyonun siparişleri adlandırılmaz. (Mal kabuldeki "bekleyen sipariş" listesi yine görme izni ister.)

## Considered Options

- **Tahsisi bakiyeye (`StockQuants`) yazmak.** Reddedildi. Sipariş raf ve parti seçmez; seçim toplamada yapılır (04).
- **Ayrı `Allocation` satırları.** Reddedildi. Satırdaki miktar ve ürün × lokasyon toplamı yeter; toplam hem okumayı tek birleşime indirir hem kilit hedefidir.
- **Gelen malı kendiliğinden tahsis etmek.** Yapılmadı (S8 "uyarılır"); sonradan değişebilir.
- **Her hareketi tahsisi aşınca reddetmek.** Reddedildi. Fire, sayım eksiği ve geri alma yazılamaz olurdu.

## Consequences

- **Kalıcı biçimler:** `MS-` serisi, defterde `DocumentKind` 2, `CustomerOrderType`, `OrderPriority`, `OrderEventKind` sayıları. Yeni `MovementKind` ve canlı konu yoktur; `Reservations = 2` sipariş konusudur.
- **Geri dönüş.** Reporting göçü (`AddCustomerOrderViews`) Inventory'den önce geri alınır (ADR 0013), ama Inventory `AddCustomerOrders`, `inventory.Reservations`'ta `DocumentKind = 2` satır varsa geri dönmeyi reddeder (THROW 50002); o anda view'ler çoktan eski haline dönmüştür. **Geri dönüşe başlamadan önce** bakılır: `SELECT COUNT(*) FROM inventory.Reservations WHERE DocumentKind = 2`. Satır varsa yedekten dönülür. Yarıda kalırsa bu sürümü yeniden başlatmak view'leri ileri göçürür.
- **Açık kalanlar:** başka lokasyondan karşılama (08). Raftan teslim ve fiyatı tek başına değiştirme T2-04'te geldi.

## T2-04 ile değişenler (ADR 0017, 0018)

- Toplama (`Pick`, Raf/Gelenler → Gidecekler) ve raftan doğrudan teslim siparişin kendi tahsisini tüketir; ikisi de "reddet" politikasındadır.
- **Raftan doğrudan teslim geri alınınca tahsis geri yazılır** (mal siparişe yeniden ayrılır, istenen miktarı aşmadan).
- **Geri alma siparişin istediğini artırabilir, sınırlıdır.** Geri alınan hareketin getirdiği mal istenen miktarı aşıyorsa miktar yükseltilir, ama: (E-1) siparişin, bu hareket ya da daha önce geri alınmış bir hareket yazıldığında istediğinden fazlasına çıkmaz; (E-9) bu yüzden iki rafa dönüş hangi sırayla geri alınırsa alınsın aynı sonucu verir; (E-10) o hareketten sonra aynı üründen raftan toplanmış ya da teslim edilmiş mal duruyorsa reddedilir, yoksa aynı mal iki kez verilirdi; (P-24) sonradan alınıp yine rafa dönen mal bu sayıma girmez. Ret 409'dur ve önce o teslimin ya da toplamanın geri alınmasını söyler.

## T2-08 ile değişenler (ADR 0021)

Yukarıdaki metin T2-08 öncesini anlatır. Siparişe bağlı transferle şunlar değişti:

- **Tahsis iki yerdedir.** `ProductAllocations`, sipariş satırlarının yanında o lokasyondan çıkan bağlı transfer satırlarının tahsisini de içerir. Motor tahsis satırlarını sipariş belgeli hareketler gibi bağlı transferin her hareketinde de alır. Tahsis açılışta, ürün eklemede, miktar artırmada, "Tahsis et"te ve "Depodan getir"de (gönderende) yazılır. 409 yanıtı tahsisi tutan transferi de (`TR-`) söyleyebilir.
- **Bekleyen** = istenen − teslim edilen − belge alanındaki − tahsisli − Bağlı.
- **Kilit sırası** iki lokasyonu kapsar: tahsis satırları (lokasyon, ürün) sırasıyla → raflar → partiler → bakiyeler → transfer → siparişler (kimlik sırasıyla) → toplama listesi → hareket. Hareketsiz sipariş işlemleri de gönderenin satırlarını ve önce transfer başlığını alır.
- **Rafa geri alınan mal** yalnız siparişin hâlâ istediği ve başka yerden gelmeyen kadarı yeniden tahsis edilir.
- **Tahsis azalması** depoda `RequestReleased` olarak da yazılır (`AllocationReleased` sipariş satırınınkidir).
- **Geri alma** için yeni bir ret vardır: başka lokasyondan mal gelirken, rafa geri almanın geri alınması aynı malı iki kez verecekse 409.
- **E-9** ("iki rafa dönüş hangi sırayla geri alınırsa alınsın aynı sonucu verir") mal gelirken doğru değildir: sipariş 6, rafa dönüşler 2 ve 4, yolda 2 iken hangisi önce geri alınırsa o geçer, öbürü 409 alır.
- **Görünürlük:** depo, bağlı transferin `MS-` numarasını görür; müşteriyi görmez.
- Açık kalan "başka lokasyondan karşılama (08)" bağlı transferle yapıldı.

## T2-09 ile değişenler (ADR 0022)

- **İptal rafa dönüş yazmaz.** Belge alanlarındaki mal yerinde kalır, sipariş iptalli ve açık durur; son mal rafa dönünce kapanır. Miktar azaltma da mal taşımaz.
- **İptal edilmiş sipariş yeniden açılmaz** (`Reopened` artık yazılmaz).
- **Geri alma siparişin istediğini artırmaz;** E-1, E-9, E-10 ve P-24 geçersizdir. Fazla kalan mal rafa geri alınacaklardadır. İleri bir hareket istenen miktarı aşacaksa motor hata fırlatır. Başka lokasyondan mal gelirken rafa geri almanın geri alınmasındaki ret (ADR 0021) kalır.
- **Belge alanından teslim de istenen miktarla sınırlıdır;** iptal edilmiş siparişten teslim edilmez.
- **Kilit sırasının sonunda** dağıtım listesi satırı vardır.
