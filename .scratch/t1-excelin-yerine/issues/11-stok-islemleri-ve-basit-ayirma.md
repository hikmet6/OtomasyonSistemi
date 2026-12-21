# 11 – Stok işlemleri ve basit ayırma

Status: needs-triage
Blocked by: 04, 10

## Kapsam

- Stok Giriş (alım ya da düzeltme): tedarikçi, opsiyonel alış fiyatı, muhafaza (varsayılan Kutulu).
- Stok Çıkış: Sat / Müşteri için ayır / Fire / İç kullanım. Müşteri adı yazdıkça cari listesi açılır; birim fiyat + döviz opsiyoneldir; yetkisi olana bu müşteriye son satış fiyatı gösterilir.
- Basit ayırma: "Müşteri için ayır" bir Ayırma açar ve malı Ayrılanlar'a taşır; Ayrılanlar listesinden teslim edilir (satış) ya da iptal edilip rafa geri alınır. Sipariş türü ve toplama T2'de.
- Raf Taşı, Raf Düzelt (gerekçe: yanlış raf), Muhafaza Değiştir, Hasarlıya Al; gerekçe listesi.
- Telefonda hızlı akış: raf QR → ürün → adet.

## Kabul ölçütleri

- Ayrılan miktar satılabilir stoktan düşer ve Ayrılanlar'da müşteriye bağlı görünür.
- Satış çıkışı müşteriyle birlikte kaydedilir ve satış raporlarına girer.
- Satış fiyatı ve maliyet alanları ilgili izni olmayanlara görünmez.
- Ayırmanın süresi dolunca kendiliğinden düşmez; uyarı verilir.

## Bağlam

GLOSSARY: Ayırma, Ayrılanlar, Hasarlı, Muhafaza Durumu, Cari

## Comments

**2026-12-07 — 10'dan devralınanlar.**
- **Motor.** `IStockPosting.PostAsync(PostingRequest, PostingActor)` (Inventory içi) tek transaction'da yazar. Uç, işlev iznini (Giriş, Çıkış, Raf Taşı… izinleri bu işte tanımlanır) ve fiyat iznini kendisi denetler; `PostingActor(UserId, MayRecordPrice, MayRecordCost)` bayraklarına çevirir. İzin yoksa gelen fiyat ya da maliyet sessizce yok sayılır.
- **Lokasyon erişimi motorda.** İşlem erişimi şart; yoksa `Forbidden` → 403.
- **Hata eşlemesi.** `PostingFailure.Code`: `Invalid` → 400 (`Field` `lines[i].quantity` biçiminde), `NotFound` → 404/400, `InsufficientStock` → 409 ya da 400 (`Available` alanıyla), `Conflict` → 409.
- **Bir işlem tek lokasyon.** Raflar arası taşıma aynı lokasyonda yapılır; lokasyonlar arası Transfer'dir.
- **Hareket türleri ve yer matrisi** `MovementRules` içinde: Sale, InternalUse, Waste (gerekçe), Move, Correction (gerekçe), ConditionChange (aynı raf), MarkDamaged, RestoreFromDamaged, Reserve, Unreserve, Deliver.
- **Ayırma.** `Reserve` hedefi Ayrılanlar, belge `DocumentRef(DocumentKind.Reservation, id)` ister; id'yi bu iş üretir. Kapalı Ayrılanlar 400 döner. `Deliver` ve `Unreserve` kaynağı belgeyle verilirse akıllı seçim yalnızca o belgenin bakiyesine bakar.
- **Akıllı seçim.** Kaynakta raf boş bırakılırsa motor doldurur: önce açık, sonra eski tarih, raf Gelenler'den önce. `StockPicker.SuggestAsync` aynı sırayı ekrana salt okunur verir; diğer lokasyonlar arkaya eklenir.
- **Muhafaza durumu.** Liste `GET /api/stock/conditions`. Girişte boş bırakılırsa varsayılan (Kutulu) olur; takip edilmeyen kategoride her zaman Belirtilmemiş.
- **Lot.** Lot alanı yalnızca `ProductInfo.AllowsLotNumber` olan kartta gösterilir; zorunlu değildir. Tedarikçi her girişte istenmeli: parti izi ondan gelir.
- **Diğer kurallar.** Gelecek tarihli giriş 400. Kesirli miktar `ProductInfo.BaseUnitAllowsFraction` ile; ek birim girişi temel birime çevrilir, 3 ondalığı aşan çevrim 400. Pasif karta giriş 400, çıkışı serbest.
- **Tekrarlanan gönderim.** Form başına bir `IdempotencyKey` (en çok 64 karakter) verin. Aynı anahtar aynı gövdeyle ilk sonucu döner (`AlreadyPosted`); farklı gövdeyle 409 döner.
- **Ters hareket.** `ReverseAsync(movementId, reason, actor)` hazır; ucu ve izni 15'te (ya da burada, gerekirse).
- **Tarayıcı denetimi.** 09'un "stoklu raf pasife alınamaz, tarayıcıda doğrula" maddesi bu işin denetim listesine taşındı.

**2026-12-07 — 10 inceleme düzeltmelerinden.** (1) Alış girişi (`Receipt`) tedarikçisiz 400 döner (`lines[i].supplierId`); tedarikçisi bilinmeyen bir "düzeltme girişi" Giriş değil, sayım fazlası (`CountAdjustment`, yalnız hedef, gerekçeli) olarak yazılır; `Correction` yalnız raflar arası düzeltmedir, stok yaratmaz. (2) Birimin "Ondalıklı miktar" kutusu, kartlarında stok ya da hareket varken kaldırılamaz (400 `allowsFraction`); 10'un migration'ı bütün birimleri tam sayı yaptı. (3) Aynı `IdempotencyKey` ile çift tık artık her zaman ilk sonucu döner, mal o tıkla bitse bile; tekrar cevabı yalnız İşlem yetkisi olana verilir. (4) Akıllı seçimli çıkış yoğunlukta mal kaldıkça yeniden seçer; `Conflict` "Stok şu an değişiyor" yalnız tekrarlanan kilitlenmede ya da 32 başarısız denemeden sonra gelir.

**2026-12-07 — 10 yeniden incelemesinden.** (1) Birimin "Ondalıklı miktar" işareti artık yalnız bu temel birimdeki kartlarda kesirli bakiye ya da defter satırı varsa kaldırılamaz; yalnız tam sayılar varken kaldırılabilir. (2) Bilinen boşluk (inceleme N-1): işaret kaldırma denetimi kilitsiz okur; bir kartın ilk kesirli girişi tam o anda işaret kaldırmayla yarışırsa 2,5 adet deftere girebilir. Yalnız o birimdeki ilk kesirli hareketle aynı anda olursa önemli; gerekirse birim satırına paylaşımlı kilit ya da kayıttan sonra yeniden denetim eklenir.

**2026-12-08 — uygulandı (`fc3683b..`, Adım 0 + 16 adım; rapor `.superpowers/sdd/execution-plan/task-11-report.md`).** Sahibe soru sorulmadı; varsayılanlar brifteki gibi, değiştirilebilir.
- **Uçlar** (hepsi `/api` altında, her biri kendi izniyle ve kanala duyarlı): `POST /stock/entries` (Alış girişi), `/stock/entries/adjustments` (Düzeltme girişi, `CountAdjustment`), `/stock/sales`, `/stock/waste`, `/stock/internal-use`, `/stock/moves`, `/stock/corrections`, `/stock/condition-changes`, `/stock/damaged`, `/stock/damaged/restore`; `POST /reservations`, `/reservations/{id}/lines`, `/deliver`, `/cancel`, `/extend`; okumalar `GET /stock/products/{id}/form`, `/stock/suggest`, `/stock/last-sale-price` (Price.View), `/stock/reasons`, `/reservations`, `/reservations/summary`, `/reservations/{id}`. Her uç `OperationRules` tablosundaki satırıyla tek bir işleyiciden geçer; zorunlu ve yasak alanlar orada.
- **Ayırma** ince bir belgedir (ADR 0009): satırlar defterden okunur, kalan miktar Ayrılanlar bakiyesidir, belge kimliği işlem anahtarından türetilir. Kod `AYR-000001` biçiminde ve bir SQL dizisinden gelir (brifteki `DocumentCounter` yerine; boşluk bırakabilir). Teslim (`Deliver`) müşteriye satıştır ve fiyat alır; iptal (`Unreserve`) malı önerilen rafa (son kaynak raf, pasifse Gelenler) ya da seçilen rafa geri koyar. Mal kalmayınca belge kapanır. Süre dolunca hiçbir şey kendiliğinden olmaz: liste, ayrıntı ve özet uyarır.
- **Fiyat ve maliyet.** İzni olmayanın gönderdiği fiyat ya da maliyet sessizce yok sayılır. Hiçbir işlem cevabı fiyat, maliyet ya da para birimi taşımaz; bunu bir yansıma testi bütün cevap sözleşmelerini tarayarak sınar. Ekranda izni olmayana fiyat kutusu çizilmez.
- **Gerekçeler.** Dört kapsamın tohumu açılışta firma başına bir kez yazılır (Fire, Raf Düzelt, Hasarlıya al, Düzeltme girişi; her birinde "Diğer" açıklama ister). Harekete "Ad: not" yazılır. Kullanıcının formdaki notu hareketin `Note` alanında ayrıca durur.
- **Sapmalar.**
  - `IProductCatalog`'a `GetUnitsAsync` ve `GetUnitNamesAsync` (`ProductUnitInfo`) eklendi.
  - Yeni sözleşme `ReservationOperationResult`: ayırma yazmaları belgenin son halini de döner; açılış 201, tekrar 200.
  - Alış girişinde tedarikçi partiye yazılır; hareketin `PartyId`'si yalnız müşteridir.
  - İptal müşteri taşımaz, bu yüzden pasif müşterinin ayırması da iptal edilir.
  - Teslim aktif müşteri ister.
  - Kalandan fazla teslim ya da iptal 400 `available`; yarışı kaybeden 409 alır.
  - Uzatmada yazılan not ayırmanın notunun yerine geçer.
  - Liste aramasının `q`'su yalnız kodda arar; müşteri `partyId` ile süzülür.
- **Ekranlar** (Web.Ui): Depo işlemleri › Stok Giriş, Stok Çıkış (Sat / Müşteri için ayır / Fire / İç kullanım), Raf Taşı / Düzelt, Muhafaza Değiştir, Hasarlı / Bozuk; Müşteri › Ayrılanlar (liste ve ayrıntı; Teslim et, İptal et ve rafa geri al, Süre uzat, Ürün ekle); Stok › Hızlı İşlem (telefon); Tanımlar › Gerekçeler.
  - Ortak bileşenler: `ProductPicker`, `BinPicker`, `PartyPicker`, `QuantityField`, `OperationResultPanel`, `OperationErrorBand`, `IdempotencyKeyHolder` (birim testli).
  - Hasarlı'daki "Fire yaz", Hasarlı alanını kaynak raf olarak adlandıran bir Fire'dır; bunun ayrıca uç testi var.
- **Testler.**
  - 1649'dan 1899 teste çıktı (4 benchmark atlanıyor).
  - Eşzamanlılık: 16 eşzamanlı açılışta kod çakışmaz; aynı anahtarlı 16 gönderim tek belge ve tek hareket bırakır (bu her yazma ucunda sınandı); iki teslim ve teslim–iptal yarışı 20'şer tur, her turda defter = bakiye.
  - İzin: her yazma ucu izinsiz, yalnız Görüntüle erişimli lokasyonda ve yalnız telefona verilmiş izinle bilgisayardan 403 döner (`StockOperationPermissionTests`).
- **Tarayıcı kabulü** (B-1…B-24) denetleyicide; hazırlık ve adımlar raporda. Ekranların otomatik testi yoktur (16a kararı).
- **T2'ye devir.** `CustomerOrder` (Sipariş türü) ve tahsis `Reservation`'ın yanına gelir. "Ayırma tek tıkla siparişe dönüşür" bu belgeye başvurur ya da onu devralır; `DocumentKind` sayıları saklıdır. Transfer, Yoldaki, Gidecekler ve "başka lokasyondan karşılama" T2'dedir. Ekran şimdilik yalnız "X lokasyonunda var (Transfer ile; sonraki sürümde)" bilgisini verir.

**2026-12-08 — 11 inceleme düzeltmeleri (Fix round 1, `fb78315..`; rapor `task-11-report.md` › Fix round 1).** Sahibe soru sorulmadı; aşağıdaki sınırlar varsayılandır ve sonradan değiştirilebilir.
- **Ayırma başlığı hareketle aynı transaction'da yazılır.** Lokasyon yetkisi ve form denetimi koddan önce yapılır. Reddedilen, iptal edilen ya da yarışı kaybeden açılış başlıksız iz bırakmaz (ADR 0009).
- **Aynı anahtarla tekrar, yazdığıyla yanıtlanır.** Tekrarda gerekçenin, müşterinin ya da belgenin bugünkü durumu sorulmaz. "Kalanın tamamı" tekrarı, o anahtarın yazdığı hareketten kurulur. Son gün isteğin özetine girer; başka bir son günle aynı anahtar 409 döner.
- **Son gün sınırı.** Açılışta en çok 7 gün sonrası seçilebilir. Daha ileri bir gün için Süre uzat yetkisi gerekir. Hiçbir son gün bir yıldan ileri olamaz. Tarih seçicileri aynı sınırla açılır.
- **Son satış ipucu.** Yalnız kullanıcının görebildiği lokasyonlardaki satış ve teslimlerden gelir.
- **Gerekçenin kapsamı sonradan değişmez.** Kapsamı değişecekse yeni bir gerekçe eklenir.
- **Ayrılanlar listesi.** Liste yalnız gösterdiği sayfayı onarır. Ayırmanın bakiyeleri kendi indeksinden okunur (`AddDocumentStockIndex` migration'ı).
- **15'e devir.** Ayırma hareketini ters çeviren yol, ayırmasını kendisi onarmalıdır (`RepairAsync`).
- **Ekranlar.**
  - Raf Taşı'nın özeti, akıllı seçimin aldığı rafı da yazar.
  - Hızlı İşlem'de ve Raf Taşı'nda sonraki dokunuş, yolda olan kart okumasını geçersiz kılar. Stok Çıkış'ta da sonraki müşteri ya da ürün seçimi, yolda olan fiyat ve stok okumasını geçersiz kılar.
  - Kutusu olmayan bir alanın hatası artık banda düşer ("Satır 2: …"). Stok yetersizliği bandı motorun kendi cümlesini kullanır.
  - "Tamamını teslim et" yalnız pencerenin gösterdiği kalanı teslim eder. Başarısız ya da kapatılan bir pencereden sonra ayrıntı yeniden okunur.
  - Ayrıntı sayfası, kullanıcının yalnız görüntüleyebildiği lokasyonda işlem düğmelerini göstermez.
  - İstemci zaman aşımı "Sunucuya ulaşılamadı" der ve formun anahtarı korunur.
  - Menü, bir stok sayfasını ancak o sayfanın okuduğu raf ve stok görüntüleme yetkisiyle birlikte gösterir.

**2026-12-08 — 11 inceleme düzeltmeleri, ikinci tur (Fix round 2, `fd03f6a..`; rapor `task-11-report.md` › Fix round 2).**
- **Gerekçeli bir işlemin tekrarı.** Tekrar, anahtarın kaydettiği gerekçe metniyle kurulur; adı sonradan değişen gerekçe tekrarı 409'a çevirmez. Gerekçe özete kimliğiyle girer, bu yüzden aynı anahtarla başka bir gerekçe 409 alır.
- **Ürün ekleme tekrarı.** `/lines` yalnız bu ayırmaya ürün eklemiş bir anahtarı tekrar sayar; başka bir anahtar 409 alır.
- **Ayırma özeti** (`/summary`, 16'nın Bekleyen İşler'i), saymadan önce bakiyesi bitmiş açık ayırmaları kapatır.
- **Tarih seçicileri.** "Bugün" İstanbul'a göre sayılır (sunucu gibi). Süre uzat yalnız gönderilebilecek bir gün önerir; son gün zaten bir yıl ilerideyse düğme görünmez.
- **Miktar kutuları.** Teslim et ve İptal et pencereleri "3,000" yerine "3" gösterir.
- **Lokasyon.** Stok formları, aramada "Tüm lokasyonlar" seçilmiş olsa bile hatırlanan ya da cihazın lokasyonuyla açılır. "Lokasyonu seçin." ilk açılışta değil, kutuya dokunulduktan sonra görünür.

**2026-12-09 — 12'de kapandı.** Devredilen işler bitti:
- `CountDifference` gerekçeleri tohumlandı. `StockReasonSeeder` artık kapsam bazında tohumlar: firmada bir kapsamın gerekçesi yoksa yalnız o kapsamınkiler eklenir.
- Sayım farkı `CountAdjustment` hareketiyle, `DocumentKind.CountSession` belgesi altında yazılır.
- 11'in ekranları kilit iletisini olduğu gibi gösterir.
- Ayırma iptalinde önerilen dönüş rafı kilitli rafı atlar; mal Gelenler'e döner.
- 11'in belgesiz Düzeltme girişi pasif kartta reddedilmeye devam eder; istisna yalnız sayım belgesine tanınır.

**2026-12-16 — 15'te kapandı.** Ters hareket ayırma belgesine yazıldığında uç sonda ayırmayı onarır (`ReservationService.RepairDocumentAsync`; kapalı ayırma, mal geri döndüyse yeniden açılır); "Geri al" düğmesi Hareket Geçmişi'nde. Gerekçe tohumu `Reversal` kapsamıyla tamamlandı. Müşteri × Ürün satış raporu T2'de kaldı; Hareket Geçmişi'nin Cari süzgeci hareket düzeyinde yeter.


**2026-12-21 — 17'de bağlandı:** Ayrılanlar, ayırma ayrıntısı ve Hızlı İşlem raf listesi canlı yenilenir (`Reservations` konusu: oluşturma, satır ekleme, teslim, iptal, uzatma uç noktası süzgeciyle; teslim ve iptal `Stock` da yollar). Hızlı İşlem'de yalnız satır listesi yenilenir, girilen miktar ve seçim korunur.
