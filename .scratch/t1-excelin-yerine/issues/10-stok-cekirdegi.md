# 10 – Stok çekirdeği

Status: needs-triage
Blocked by: 05, 09

## Kapsam

- Muhafaza Durumları listesi ve tüketim öncelikleri: Açık(1), Açık Poşetli(2), Kendi Poşet (Açık)(3), Poşetli(4), Kendi Poşet(5), Kutulu(6), Belirtilmemiş(6); takip kategori bazında açılır.
- Parti: giriş tarihi + opsiyonel lot, tedarikçi, kaynak belge, alış fiyatı (döviz + kur). Üretim tarihi tutulmaz.
- Bakiye anahtarı (Stok Kartı, Raf/Alan, Parti, Muhafaza Durumu, bağlı belge) ve değiştirilemez hareket defteri.
- `StockPosting.Post`: tek transaction; raf ve alanlarda negatif stok yasak, sayım kilidi, tahsis ve yetki kontrolleri; bakiye kilitlenerek güncellenir.
- Akıllı seçim önerisi: işlem lokasyonu → muhafaza önceliği → giriş tarihi → raf kodu. Partisi ayırt edilemeyen çıkışta en eski parti düşülür.
- Satılabilir stok hesabı.

## Kabul ölçütleri (TDD + LocalDB entegrasyon testleri)

- Rafta olmayan miktar çıkarılamaz.
- Aynı bakiyeden eşzamanlı iki çıkış stoğu negatife düşüremez.
- Sayım kilitli raftan çıkış reddedilir.
- Açık bir ürün, daha eski tarihli kutulu üründen önce önerilir.
- Hareket satırları güncellenemez ve silinemez; düzeltme ters hareketle yapılır.
- Bir lokasyonda yalnızca Görüntüle erişimi olan kullanıcı orada stok hareketi yapamaz (02 ve 04'ten devralındı; erişim Identity.Contracts üzerinden sorulur).

## Bağlam

ADR 0003 · GLOSSARY: Muhafaza Durumu, Parti, Giriş Tarihi, Satılabilir Stok, Tahsis, Hareket

## Comments

**2026-12-02 — son incelemeden devralınanlar (05 sonrası).** (1) Stok oluşunca kartın temel birimi, ek birim katsayıları ve takip tipi (yok/lot/seri) serbestçe değişmemeli: aksi halde bakiyelerin anlamı sessizce değişir. Inventory.Contracts'a bir sorgu (ör. `IStockUsage.HasStockOrMovementsAsync`) eklenir, Catalog güncellemesi bu değişikliklerden önce sorar ve 400 döner. Hareket miktarları temel birimde saklanır. (2) `ProductInfo` sözleşmesine `CategoryId` ve kategorinin muhafaza takibi bilgisi eklenmeli (muhafaza takibi kategori bazında). (3) `IBranchAccess` tek lokasyon soruyor; stok listeleri için "kullanıcının görebildiği/işlem yapabildiği tüm lokasyonlar" tek çağrıda dönmeli. (4) Varsayılan bir sınama: hareket sırasında pasif kart reddi `IProductCatalog.IsActiveAsync` ile yapılır.

**2026-12-06 — 09'dan devralınanlar.** (1) Stok dikişi: Inventory içinde iç `IBinUsage` (`HasStockAsync`, `HasMovementsAsync`); 09 `NoBinUsage`'ı `TryAddScoped` ile kaydeder, 10 gerçek uygulamayı kaydedince (`AddScoped`/`Replace`) "stoğu olan raf pasife alınamaz" ve "geçmişi olan raf silinemez" kuralları kendiliğinden devreye girer. 09'un testleri sahte uygulamayla (`BinUsageApiFactory`) çalışıyor; gerçek bakiyeyle bir entegrasyon testi ekleyin. (2) Hareket kuralları 10'un: pasif rafa giriş yapılamaz, kapalı Ayrılanlar'a (`BinInfo.Enabled == false`) hareket reddedilir, Yoldaki etiketi yoktur. Raf bilgisi `IBinDirectory` ile okunur. (3) `IBranchAccess.ListAsync(userId)` yapıldı (yönetici her lokasyonda İşlem; pasif kullanıcı boş liste). (4) "Eşitlikte raf kodu" sıralaması için `Bin.SortKey` var (BIN2 harmanlama); bellekte `NaturalCode.Compare`.

**2026-12-07 — 09 inceleme düzeltmeleri.** `IBinDirectory` alan sorulduğunda (`FindByCodeAsync` alan koduyla, `ListAsync` alan türleriyle ya da türsüz) lokasyonun eksik alanlarını önce tamamlar. Kanca başarısız olmuş bir lokasyonda da Gelenler'e giriş alanı bulur; ayrıca `EnsureAsync` çağırmak gerekmez.

**2026-12-07 — uygulandı (93d6b78..eb6c746, 10 adım + belgeler).** Sahip kararları S1–S6 uygulandı. Motor Inventory modülünde: `IStockPosting` (iç; `PostAsync`, `ReverseAsync`), `StockPicker` (akıllı seçim ve `SuggestAsync`), `IStockAvailability`, `IStockUsage`, gerçek `IBinUsage`, `GET /stock/bins/{id}/contents`, `GET /stock/products/{id}`, Tanımlar › Muhafaza Durumları. Yazma mekaniği ADR 0007'de.
- **Defter + bakiye.** Çıkış tek ifadelik koşullu UPDATE (`Quantity >= @q`); giriş UPDATE, yoksa INSERT (benzersiz ihlalde UPDATE). Değişiklikler anahtar sırasıyla uygulanır; kilitlenme (1205) ve "mal bu arada gitti" durumu toplam 4 denemeye kadar yeniden denenir, sonra 409 "meşgul". Sıfır bakiye satırı kalır. Defter EF korumasıyla ve `INSTEAD OF UPDATE, DELETE` tetikleyicisiyle değiştirilemez; düzeltme ters hareketle (bir kez; tersin tersi yok; mal gittiyse "Geri alınamıyor: … rafında yeterli mal yok").
- **Bir işlem bir lokasyon.** Satırların rafları farklı lokasyondaysa 400 "Lokasyonlar arası taşıma Transfer ile yapılır.". Lokasyon erişimi motorun içinde (`IBranchAccess.ListAsync`, İşlem şart); işlev izni ve fiyat/maliyet görünürlüğü çağıran ucun işi (`PostingActor.MayRecordPrice/MayRecordCost`; izin yoksa fiyat yok sayılır).
- **S3 (lot ve tedarikçi).** Kategoriye `AllowsLotNumber` ("Lot numarası yazılabilir") eklendi; migration mevcut kategorilerde muhafaza takibinin değerini kopyaladı (rulman ağacı açık, kayış/gres kapalı), Kategoriler ekranından değiştirilir. Lot hiçbir zaman zorunlu değil; `TrackingType.Lot` kartı da lot alabilir ama istemez (briefteki "lotsuz 400" testi S3 ile kalktı). Seri kartlı ürüne hareket 400; kart formunda Seri ve Lot seçenekleri gösterilmez (kayıtlı değer görünür kalır). Parti parmak izi tedarikçiyi içerir; tüketim satırı `BatchId` taşır; `A_sale_can_be_traced_to_the_supplier_of_the_goods_it_took` testi satıştan tedarikçiye gider.
- **S4.** `Unit.AllowsFraction`; mevcut birimler `true` (davranış değişmedi), yeni birim `false`. Sahip Birimler ekranında Adet, Çift, Takım gibi birimlerin kutusunu kaldırmalı.
- **S5.** Yalnız stoğu yoktan var eden satır (Giriş, Açılış, sayım fazlası) pasif kartı reddeder.
- **S6.** `Inventory.Cost.View` hiçbir başlangıç rolünde yok.
- **Sayım kilidi.** `Bin.CountLockId` (FK yok) 10'da açıldı; `CountLockPolicy` varsayılanı: kilitli raftan çıkış yok (adı verilen rafta 400 `from`, otomatik seçim kilitli rafı atlar), kilitli rafa giriş serbest.
- **Pasif raf.** Pasife alma önce satırı yazar, sonra aynı transaction'da stoğa yeniden bakar; giriş rafı paylaşımlı kilitle okur. Pasif rafa giriş 400, pasif raftan kalan mal çıkabilir. Silme bir harekete yenilirse FK hatası "stok geçmişi var" 400'üne çevrilir.
- **Belge.** Gidecekler, Ayrılanlar ve Yoldaki bakiyesi bir belgeye bağlıdır (`DocumentRef`, sentinel: tür 0 + boş Guid); raf, Gelenler ve Hasarlı'ya belge bağlanmaz. Açılış stoğu `DocumentKind.OpeningImport` belgesi ister. Fiyat yalnız Giriş, Açılış (maliyet) ile Satış, İç kullanım, Teslim (satış fiyatı) satırlarında kabul edilir.
- **Kuraldan bilinçli sapma.** Yazma ucu olmadığı için motor testleri `IStockPosting`'i DI'dan çağırır (`StockWorld`, `tests/Otomasyon.IntegrationTests/StockTestData.cs`); okuma uçları ve izinler gerçek HTTP ile.
- **İstisna.** Hareket başlığı denetlenir (CreatedAt/CreatedBy = işlemi yapan); satır, bakiye ve parti çocuk tablolardır, `IAuditable` değildir.
- **Ölçüm** (`StockBenchmark`, 50.001 kart, 150.000 bakiye, 400.000 defter satırı): 100 kart için durum 5 ms, 1000 kart için 28 ms; 300 satırlık raf içeriği 14 ms; ürün ayrıntısı 6 ms; tek çıkış p95 9 ms; 16 eşzamanlı çıkış 48 ms; 60.000 satırlık açılış 24 s. Toplu yazma yolu gerekmedi.

**2026-12-07 — inceleme düzeltmeleri (b0112f9..926a2e4).** İki inceleme (motor, platform) "düzeltmelerle hazır" dedi; düzeltilenler:
- **S4 düzeltmesi.** Yeni Catalog migration'ı (`UnitsWholeByDefault`) bütün birimleri `AllowsFraction = 0` yaptı ve sütunun `DEFAULT 1` kısıtını kaldırdı: Adet artık 2,5 almaz. Sahip Metre, Kg, Litre gibi birimlerin kutusunu Birimler ekranında işaretler. Temel birimi bu olan bir kartın stoğu ya da hareketi varsa kutu kaldırılamaz (400 `allowsFraction`); işaretlemek her zaman serbest. Yukarıdaki S4 satırındaki "mevcut birimler `true`" kararı bununla değişti.
- **Aynı anahtarla eşzamanlı gönderim.** Malı bitiren iki aynı istekten ikincisi artık "yetersiz stok" değil, ilk hareketi (`AlreadyPosted`) alır. Tekrar cevabı yalnız o lokasyonda İşlem yetkisi olana verilir; satırlar istek satırlarına ilk cevaptaki gibi eşlenir (-1 değil).
- **S3 tedarikçi.** `Receipt` satırı tedarikçisiz 400 (`lines[i].supplierId`, "Tedarikçiyi seçin."). Açılış stoğu ve sayım fazlası tedarikçisiz kalabilir. İz testi artık farklı günlerde iki tedarikçiden alıp FIFO ile yalnız ilkinden düştüğünü ve defter satırı → parti → tedarikçi yolunu kanıtlıyor. Partiler de değiştirilemez (EF koruması + `TR_Batches_Immutable`).
- **Yarışlar.** Mal bu arada gittiğinde 32 denemeye kadar yeniden seçilir (kilitlenme yine 4); aynı ilk bakiyeye yönelen çıkışlar mal kaldıkça "meşgul" demez. Her eşzamanlılık senaryosu turu defter = bakiye denetimiyle biter; (g) çok bakiyeli seçim, (h) çıkışla yarışan ters hareket, (i) karışık iş yükü eklendi.
- **Küçükler.** Yarışı kaybeden ters hareket "Bu hareket zaten geri alındı." der; ters hareketin eksik mesajı artık NullReferenceException atmaz; kayıttan sonra iptal edilen kanca kaydı başarısız göstermez; belgesiz Unreserve belge ister; eski varsayılan muhafaza durumunun değişikliği denetim alanlarına yazılır.
- **Devredilenler.** Adı başka satırda geçen rafın seçimde kilitlenmesi ve sayım sırasında giren mal → 12; bağlam ayrıntısı task-10-report.md "Fix round".

**2026-12-07 — yeniden inceleme düzeltmesi.** "Ondalıklı miktar" kutusu artık yalnız bu temel birimdeki kartların bir bakiyesinde ya da defter satırında kesirli miktar varsa kaldırılamaz (400 `allowsFraction`, "Bu birimdeki kartların stoğunda ya da hareketlerinde kesirli miktar var; ondalık izni kaldırılamaz."). Çift ya da Takım'a yanlışlıkla konan işaret, kartlarında yalnız tam sayılar varken geri alınabilir. Bilinen boşluk: bir kartın ilk kesirli hareketi tam o anda işareti kaldırma isteğiyle yarışırsa kilitlenmez (inceleme N-1).

**2026-12-09 — 12'de kapandı.** 12'ye devredilen işler bitti (ADR 0010):
- Sayım kilidini sayım koyar ve kaldırır.
- `CountLockPolicy.BlocksEntry` artık bir ayardır: `Inventory:CountLock:BlocksEntry`, varsayılanı `true` (S1 = a).
- "Kendi sayımının farkı geçer" istisnası `CountLockPolicy.Check`'tedir.
- Belgeyle gelen sayım fazlası pasif kartta da yazılır.
- Fazla, tedarikçisiz yeni bir parti açar (mevcut partiye yazılmaz).
- M-5 (seçilen kaynak raf aynı işlemde adla geçiyor) Adım 0'da kapandı; dikiş `IPostingProbe` (üretimde boş).
- Motorun işlem içi başlık adımı genelleşti: `PostingDocumentHeader(WriteAsync, UniqueIndex)` artık reddedebilir.

**2026-12-15 — 14'te kapandı.** Açılış aktarımı motorun `OpeningBalance` yolunu kullandı (ADR 0012): her parça (bir lokasyonun en çok 500 satırı) tek hareket olarak, `DocumentRef(DocumentKind.OpeningImport, ImportId)` altında ve `import-{ImportId:N}-{n}` işlem anahtarıyla yazılır; partilerin kaynak belgesi aynı belgedir. Açılış tedarikçisiz, maliyetsiz ve lotsuzdur; her dosya satırı kendi defter satırını bırakır. 60.000 satır 120 parçada 48,2 s'de yazıldı (parça başına 0,40 s).

**2026-12-16 — 15'te kapandı.** Ters hareketin ucu, izni ve ekranı yazıldı: `POST /api/stock/movements/{id}/reverse` (`Inventory.Movements.Reverse`, işlem anahtarı yok; `ReversesMovementId` benzersiz indeksi tekil yapar), Hareket Geçmişi'nde "Geri al" düğmesi ve `Reversal` gerekçeleri ("Yanlış girildi", "Mükerrer kayıt", "Diğer"). Defterin okuma görünümleri `reporting.Movements` ve `reporting.MovementLines` ile geldi; maliyet ve satış fiyatı `Cost.View` / `Price.View` olmadan yanıtta ve Excel'de yoktur (ADR 0013).


**2026-12-21 — 17'de bağlandı:** `IStockPostedHandler`/`StockPostedEvent` Contracts'a **taşınmadı**, Inventory içinde `internal` kaldı; Inventory'deki `StockLiveHandler` olayı SharedKernel'in `ILiveSignals`'ine yazar (olaya `MovementKind Kind` eklendi). `Publish` hiç fırlatmaz, `AlreadyPosted` kancayı yine çağırmaz (ADR 0014).
