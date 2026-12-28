# Mal kabulde karar bekleyen mal Hasarlı'da belgeye bağlı tutulur; alış fiyatı temel birim başınadır ve yalnız eklenen düzeltme kaydıyla değişir

Durum: kabul edildi (2026-12-22).

T2 issue 01: mal kontrol bitince stoğa girer, eksik, fazla ve hasarlı mal karar bekler, alış fiyatı çoğu zaman maldan sonra gelir. ADR 0007 partiyi ve defteri değiştirilemez kılar; sahip kararı S2 ise boş fiyatın sonradan doldurulmasını ve Yöneticinin fiyatı her zaman değiştirebilmesini ister. Bu iş ikisini birlikte karşılar ve karar bekleyen malın satılmasını yeni bir alan açmadan engeller.

- **Mal kabul satırlı bir belgedir.** `GoodsReceipts`, `GoodsReceiptLines`, `GoodsReceiptDiscrepancies`; kod `MK-000001`, kimlik işlem anahtarından. Ayırma gibi ince belge (ADR 0009) olamaz: kontrol bitmeden hareket yoktur. Kontrol tek hareket (`MovementKind.GoodsReceipt = 16`) ve tek transaction'dır; belge aynı transaction'da `Status = 1 AND RowVersion = okunan` koşuluyla "Kontrol tamamlandı" olur (hiç mal gelmemişse hareket yazılmaz, yalnız belge ve eksik kayıtları). Başlık ve her satır yazması belgenin sürümünü ilerletir, eski okumadan tamamlama 409 alır. Başlık düzeltmesi de okunan sürümü taşır; eski formdan kayıt 409 alır.
- **Tutulan mal Hasarlı'da belge referanslıdır.** Hasarlı mal, sağlam fazla ve iade edilecek mal `DocumentRef(GoodsReceipt, id)` ile Hasarlı'da durur. Sözlük Hasarlı'yı zaten karar verilene kadar bekleme yeri olarak tanımlar; satış Hasarlı'dan almaz; akıllı seçim belgeyi tam eşlediği için belgesiz fire, rafa dönüş, muhafaza değişikliği, Raf Taşı ve ayırma bu malı göremez; sayım yalnız rafı sayar. `MovementRules.CheckDocument` Hasarlı'da mal kabul referansını yalnız 16, `ReceiptRelease = 17`, `SupplierReturn = 18` türlerinde ve ters harekette kabul eder. Fazla mal "sayılan esastır" kuralıyla stoğa girer ama onaylanana kadar satılamaz.
- **Uyuşmazlık kararı ve hareketi aynı transaction'dadır.** Eksik onayı ve "İade edilecek" hareket yazmaz; onay tutulan malı 17 ile serbest bırakır; "Tedarikçiye verildi" 18 ile o gün stoktan düşer. Geri alma ve iptal belge ekranındandır: genel "Geri al" mal kabul hareketlerini reddeder, `IStockPosting.ReverseAsync` bunun için belge adımı alır.
- **Her karar adımında önce belge satırı kilitlenir.** Aynı belgenin iki uyuşmazlığına aynı anda karar verilince her işlem kendi satırını tutup öbürününkini bekleyebiliyor, SQL Server birini öldürebiliyordu; son iki karar birbirini açık görürse belge kapanmadan da kalabilirdi (RCSI açıkken). Karar, iade, vazgeçme, geri alma ve iptal ilk belge yazması olarak `GoodsReceipts` satırını günceller, sonra uyuşmazlığa dokunur. Hareketli adımlarda sıra bakiye, belge, uyuşmazlık; hareketsizlerde belge, uyuşmazlıktır; hiçbir yol ters sırada kilitlemez.
- **Alış maliyeti temel birim başınadır.** Parti birim saklamaz, miktarlar temel birimdedir; motor parti maliyetini `fiyat / katsayı` (4 ondalık) olarak yazar. Hareket satırının `UnitPrice`'ı girilen birim başına kalır. Önceden koliyle girilen alışta koli fiyatı parti maliyeti oluyordu; canlı veri olmadığı için göç dönüştürme yapmaz.
- **Fiyat düzeltmesi yalnız eklenen kayıttır.** `Batches` ve defter güncellenmez. `BatchCostCorrections` (parti, sıra, yeni ve önceki fiyat, kim, ne zaman) benzersiz `(BatchId, Sequence)`, EF koruması ve `INSTEAD OF UPDATE, DELETE` tetikleyicisiyle korunur. **Geçerli maliyet** en büyük sıralı düzeltmedir, yoksa `Batch.UnitCost`. Boş fiyatı `Inventory.Cost.View` bir kez doldurur; yazılmış fiyatı `Inventory.Cost.Change` değiştirir (başlangıç rolü yok, yalnız Yönetici). İstek gördüğü sırayı gönderir; eşzamanlı yazmada biri 409. Fiyat boşa çevrilemez. Kural partinin kaynağına bakmaz (mal kabul, hızlı Alış girişi, açılış, sayım fazlası).
- **Okuyanlar geçerli maliyeti görür.** `reporting.MovementLines` ve `reporting.StockBalances` geçerli maliyeti verir; alış türlerinde (1, 2, 16) düzeltme varsa satır fiyatı da girilen birime çevrilmiş geçerli maliyettir; satış fiyatları bu düzeltmeden etkilenmez (satış fiyatının kendi düzeltmesi T2-04'te geldi, ADR 0018). Mal kabul ayrıntısı kontrolden sonra aynı fiyatı gösterir.
- **Düzeltilmiş parti yeni mal almaz.** Aynı parmak izli giriş, düzeltmesi olan partiyi yeniden kullanmaz; parmak izine sıra eklenip yeni parti açılır, yoksa yeni girilen fiyat eski düzeltmenin altında kaybolurdu.

## Considered Options

- **Karar bekleyen malı Gelenler'de tutmak.** Reddedildi. Gelenler satılabilir stoktur.
- **Yeni "İade bekleyen" alanı (`BinKind`).** Reddedildi. Aynı koruma için etiket, kolon, sözlük ve her lokasyonda yeni alan gerekirdi.
- **Yalnız belgede bayrak.** Reddedildi. Stok ekranları ve motor malı korumazdı.
- **Fiyatı `Batches` ya da hareket satırında güncellemek.** Reddedildi. ADR 0007'nin değişmezliğini ve izi bozardı.
- **Kilitlenmeyi yalnız yeniden denemeyle çözmek.** Reddedildi. Hareketsiz adımların yeniden deneme yolu yoktu.
- **Düzeltme ile aynı partiye giren mal arasındaki yarışı kilitle kapatmak.** Yapılmadı, aşağıda.

## Consequences

- **Kalıcı biçimler:** `MovementKind` 16–18, `DocumentKind.GoodsReceipt = 4`, `LiveTopic.Receiving = 7`, `MK-` serisi, durum ve uyuşmazlık enum sayıları, maliyetin temel birim başına olması.
- **Kabul edilen küçük yarış.** `EnsureBatchesAsync` partinin düzeltmesi olup olmadığını kilitsiz okur. Bir mal girişi partiyi yeniden kullanırken aynı anda düzeltme yazılırsa, düzeltme eski fiyatla giren o mala da uygulanır. Pencere çok dardır ve sonuç düzeltmenin bir an sonra yazılmasıyla aynıdır.
- **Alış türleri view'de sayıyla yazılıdır** (`1, 2, 16`). `ReportingViewsTests` bunu `MovementTexts.PriceIsPurchase` ile karşılaştırır; yeni alış türü view göçü ister.
- **Aynı mal kabulde ürün × lot tek fiyat taşır** (bir parti). Kontrolden önce iki satırı olan bir lotta yanlış fiyatı düzeltmek için satırlardan birini silmek gerekir.
- **Maliyet erişimi** partinin stoğa girdiği lokasyonlardan biriyle sağlanır (parti lokasyona ait değildir). "Stoğa giriş" kaynağı olmayan satırlardır; bir çıkışın ters hareketi de sayılır. Transfer (06) geldiğinde yeniden bakılır. **Ek not (T2-06, ADR 0020):** partiyi transferle teslim alan lokasyonlar da sayılır; bunlardan biri yeter.
- **T2 devri:** tutar ve maliyet raporları (11) geçerli maliyeti view'lerden okur; tedarikçiye iade faturası ve alacak takibi Satın Alma/Fatura fazında `SupplierReturn` hareketinden kurulur.
- Geri dönüşte Reporting göçleri (`AddReceivingViews`, `AddCostCorrectionViews`) Inventory'ninkilerden önce geri alınır (ADR 0013).
