# 15 – Hareket geçmişi ve stok durumu

Status: needs-triage
Blocked by: 10

## Kapsam

- Hareket Geçmişi: ürün, raf, lokasyon, belge, kullanıcı ve tarih filtreleri; Liste ve Ayrıntılı Liste görünümleri.
- Stok Durumu: lokasyon / raf / parti / muhafaza kırılımı, özel alan kolonlarıyla.
- Raf İçeriği raporu.
- Raporlar `reporting` şemasındaki salt okunur view'lerden beslenir.

## Kabul ölçütleri

- Her hareket "kim, ne zaman, hangi belgeyle, nereden nereye" sorularını yanıtlar.
- Raporlar yetkiyle Excel'e aktarılabilir.

## Bağlam

GLOSSARY: Hareket, Muhafaza Durumu, Alan

## Comments

**2026-12-07 — 10'dan devralınanlar.**
- **Defter.** `inventory.StockMovements` başlıktır: tür, gerekçe, not, cari, belge, `IdempotencyKey`, `ReversesMovementId`, CreatedAt/CreatedBy. `inventory.StockMovementLines` satırdır: temel birimde miktar; girilen birim ve miktar; kaynak ve hedef raf, durum ve belge; `BatchId`; satır fiyatı. Satır fiyatı girişte alış, satışta satış fiyatıdır; bakın `MovementRules.PriceIsCost`.
- **İndeksler.** `(ProductId, Id)`, `FromBinId` ve `ToBinId` filtreli, başlıkta `CreatedAt` ve `(DocumentKind, DocumentId)`.
- **Bakiye.** `inventory.StockQuants`. Sıfır satırlar kalır, okumalar `Quantity > 0` süzgeçli indeksleri kullanır. Sıfır satır temizliği gerekirse bu işte ölçülerek yapılır.
- **Ters hareket.** `IStockPosting.ReverseAsync(movementId, reason, actor)` hazır; ucu, izni ve ekrandaki "Geri al" düğmesi bu işin. Bir hareket bir kez ters çevrilir, ters hareketin tersi alınmaz. Mal başka yere gittiyse "Geri alınamıyor: … rafında yeterli mal yok" döner.
- **Görünürlük.** Maliyet (`Batch.UnitCost`, giriş satırı fiyatı) yalnız `Inventory.Cost.View` ile, satış fiyatı `Inventory.Price.View` ile gösterilir. 10'un okuma uçları ikisini de döndürmez. `Cost.View` hiçbir başlangıç rolünde yok (S6).
- **Hazır uçlar.** Stok durumu için `IStockAvailability` ve `GET /api/stock/products/{id}`.

**2026-12-08 — 11'den devralınanlar.**
- **Geri al.** Ters hareketin ucu, izni (anahtar adı 15'in) ve "Geri al" düğmesi 15'te.
- **Ayırma ile ters hareket.** Ayırma belgesine yazılan ters hareket, okumada asıl hareketin işaretli karşıtı olarak sayılır; Ayrılan, Teslim edilen ve Rafa dönen toplamları bozulmaz (testi var). Belge bakiyesi yeniden oluşursa belge kendiliğinden yeniden açılır (`ReservationService.RepairAsync`).
- **Satış raporu.** Müşteri × ürün satış raporu `StockMovements.PartyId` ile `Sale` ve `Deliver` hareketlerinden okunur. İndeks hazır: `(PartyId, CreatedAt) WHERE PartyId IS NOT NULL`. Alış girişinin tedarikçisi harekette değil partidedir.
- **Süresi Dolan Ayırmalar raporu.** `inventory.Reservations.ExpiresAt` üzerinden okunur. `GET /api/reservations?state=expired` hazır.
- **Gerekçe kapsamı.** `StockReasonScope.Reversal` (5) tanımlı ama tohumu yok.
- **Rapor denetimi.** 08 tohumunun belgesiz Ayrılanlar bakiyesi hiçbir ayırmada görünmez. İstenirse "belgesiz Ayrılanlar bakiyesi" bir denetim satırı olarak eklenebilir.

**2026-12-09 — 12'den.**
- **Sayım Farkları raporu** 12'de ucuyla ve ekranıyla var (`/sayim/farklar`, `GET /api/counts/differences`, `Inventory.Counts.Differences`). Raporlar merkezi buna bağlanır; Excel aktarımını 13 ekler.
- **Hareket Geçmişi.** Sayımın hareketi `StockMovements (DocumentKind = CountSession, DocumentId = sayım)` ile bulunur; ayrıntı `/sayim/{id}`'dir.
- **Ters hareket.** Sayım hareketinin ters çevrilmesi `CountResults`'ı değiştirmez: sonuç, onay anının kaydıdır. Ters çevirme kilitli bir rafa yazamaz.
- **Stok Durumu kör değildir.** Sayım sürerken `Stock.View` olan kullanıcı rafın miktarını görür (seçilen varsayılan 8). İstenirse kilitli rafın miktarı `Counts.Approve` olmayanlardan gizlenir; tek okuma noktası rafın içeriği ucudur.

**2026-12-09 — 13'ten.**
- **Dışa aktarım kalıbı.** Bir rapor Excel'e şöyle aktarılır: modülde bir `IExportSource` (ya da `ListExportSource`) yazılır ve `AddSingleton`/`AddScoped<IExportSource, …>` ile kaydedilir. Kaynak; anahtar, başlık, `ExportPermission`, `ViewPermission`, sütunlar (izin isteyen sütun izni olmayana hiç yazılmaz) ve sayfa okumasıyla tanımlanır. Ekran `ExcelExportButton`'u (`Key`, `Permission`, `Query`) ekler.
- **Aynı sorgu.** Kaynak ekranın kendi sorgusunu okur (çıkarılmış `QueryAsync`/`*RowsAsync` ya da servis sayfalaması). Hareket Geçmişi (`CountSession` bağı dahil) ve Stok Durumu böylece tek tanımla aktarılır.
- **Sınırlar.** `ExcelBuilder` en çok 100.000 satır yazar; aşan liste 400 ("Çok fazla satır; filtreyi daraltın."). Metin her zaman metin hücresidir (formül enjeksiyonu yok). Dosya adı `<Liste> yyyy-MM-dd.xlsx`.
- **İzin.** 15'in raporları için yeni `*.Export` anahtarı gerekiyorsa 13'ün kalıbıyla (Şube Sorumlusu başlangıç rolü) eklenir; bugün stok listeleri `Inventory.Bins.Export` kullanıyor.
- **Süzgeçler (13'ün düzeltme turunda kapandı, 2026-12-15).** Her liste düğmesi ekranın o anki süzgeçlerini `Query="ExportQuery"` ile gönderir; sorgu `ExcelQuery.Of(("ad", değer), …)` ile kurulur. Ekranın reddettiği süzgeç `ExportContext` okuyucularında 400 olur (`ExportContext.Refused`). Her dışa aktarım bir denetim günlük satırı bırakır; 15'in raporları bu uçtan geçtiği için ayrıca bir şey gerekmez. Tarihler İstanbul saatiyle yazılır (`IstanbulTime`).

**2026-12-15 — 14'ten.** Açılış hareketleri `MovementKind.OpeningBalance` ve `DocumentRef(DocumentKind.OpeningImport, ImportId)` taşır; her parça (bir lokasyonun en çok 500 satırı) bir hareket olup işlem anahtarı `import-{ImportId:N}-{n}`'dir. İnsan okunur belge kodu yoktur, yalnız kimlik vardır; gerekirse 15 bir kod türetir. Hareket Geçmişi'nde belge türü "Açılış aktarımı" diye gösterilebilir. Açılış partileri Stok Durumu'nda giriş tarihine göre görünür ve `SourceDocument = OpeningImport(ImportId)` taşır.

**2026-12-16 — uygulandı (taban `cba49dd`; commit'ler `49dec1d..ed83ef1` ve belge commit'i; rapor `.superpowers/sdd/execution-plan/task-15-report.md`; karar kaydı ADR 0013).**
- **Kurallar (uygulandığı gibi).**
  - K1: her rapor ve Excel yalnız `IBranchAccess` ile görülen lokasyonları okur; erişilemeyen `branchId` 403 ("Bu lokasyonun stoğuna erişiminiz yok."), süzgeç yoksa o lokasyonların satırı sessizce dışarıda kalır; erişimi olmayan boş sonuç alır. Hareketin lokasyonu hedef rafın, yoksa kaynak rafın lokasyonudur.
  - K2: alış fiyatı (satır fiyatı `PriceIsCost` türlerinde, ayrıca parti maliyeti) yalnız `Inventory.Cost.View`, satış fiyatı yalnız `Inventory.Price.View` ile doldurulur; izinsizde JSON'da alan adı hiç geçmez, Excel'de sütun yoktur. Liste görünümünde fiyat yoktur; ters hareket satırı fiyat taşımaz.
  - K3: her kalem Kaynak → Hedef (raf · lokasyon · muhafaza; girişte kaynak, çıkışta hedef "—"; belge alanında alan adı ve belge kodu); girilen birim farklıysa "2 Koli (= 24 Adet)". Satır tek lokasyon kodu taşır, iki yanda da aynıdır.
  - K4: belge "Ayırma · AYR-000001" (`/ayrilanlar/{id}`), "Sayım · SAY-000012" (`/sayim/{id}`), "Açılış aktarımı · XXXXXXXX" (aktarım kimliğinin ilk 8 onaltılık hanesi, saklanmaz, bağlantısız), diğer türler tür adı + 8 hane, belgesiz boş. Süzgeç `documentKind`+`documentId` ya da `document` metni.
  - K5: "Geri alındı" çipi ve bağlantısı (`ReversedByMovementId`), ters harekette "… hareketinin tersi"; ters hareket listede görünür ve `kind=Reversal` ile süzülür; geri alınmış ve ters harekette Geri al düğmesi yok.
  - K6: Stok Durumu kolonları `IStockAvailability` ile aynı sınıflamadır (Satılabilir = Raflar + Gelenler); yalnız `Quantity > 0`; çapraz test 30 ürünle kayma bekçisidir. Sayımdaki raf miktarı gizlenmez (12'nin varsayılan 8'i).
  - K7: süzgeç adları ekrandan Excel'e aynı; okunamayan süzgeç 400 Türkçe; gün İstanbul günü, iki uç dahil; `from > to` 400.
  - K8: `take` 1–200 (Excel 500), kararlı sıralama; hareket toplamı 10.000'e kadar tam, sonra `TotalIsCapped` ("10.000+"); okuma iki aşamalı (ince anahtar sayfası, sonra adlar).
  - K9: `reporting` view'leri (`Movements`, `MovementLines`, `Documents`, `StockBalances`, `CategoryTree`) salt okunur; ADR 0001'in tek dar istisnası (ADR 0013). `ReportingBoundaryTests` ve view kayma bekçisi `ReportingViewsTests` (hepsi göçlerden sonra `SELECT TOP 0 *`).
  - K10: `POST /api/stock/movements/{id}/reverse` (`{ reasonId, note }`, `IStockPosting.ReverseAsync`, işlem anahtarı yok: `ReversesMovementId` benzersiz indeksi tekil yapar); `Reversal` gerekçeleri tohumlandı ("Yanlış girildi", "Mükerrer kayıt", "Diğer"; sonuncusunda açıklama şart; yeni kapsam eski firmaya da yazıldı); ayırma belgesinde uç `ReservationService.RepairDocumentAsync` ile ayırmayı onarır (kapalı ayırma mal dönerse yeniden açılır); sayım farkı geri alınır, `CountResults` değişmez; 500 satırlık açılış parçası geri alınır.
  - K11: beş dışa aktarım kaynağı: `hareketler`, `hareket-satirlari`, `stok-durumu`, `stok-bakiyeleri`, `raf-icerigi`; ekranın kendi sorgusunu okurlar, 100.000 satır sınırı, ilk sayfadan önce sayım yapıp sınırı aşanı hemen reddeder.
- **Uçlar.** `GET /api/reports/branches`, `/movements`, `/movements/users`, `/movement-lines`, `/movements/{id}`, `/stock-status`, `/stock-balances`, `/bin-contents` (`branchId` zorunlu); `POST /api/stock/movements/{id}/reverse`. Ekranlar `/hareketler`, `/stok-durumu`, `/raf-icerigi` ("Stok" menü grubunda).
- **İzinler** (Inventory modülü, modül "Stok"; başlangıçta tüm kanallar, Roller'den değişir):

  | Anahtar | Ad | Başlangıç rolleri |
  |---|---|---|
  | `Inventory.Movements.View` | Stok › Hareket Geçmişi › Görüntüle | Şube Sorumlusu, Satış Personeli, Depo Personeli |
  | `Inventory.Movements.Export` | Excel'e aktar | Şube Sorumlusu |
  | `Inventory.Movements.Reverse` | Hareketi geri al | Şube Sorumlusu |
  | `Inventory.Stock.Export` | Stok Durumu ve Raf İçeriği'ni Excel'e aktar | Şube Sorumlusu |

  Stok Durumu ve Raf İçeriği mevcut `Inventory.Stock.View` ister. Yönetici hepsine sahiptir. `Inventory.Cost.View` hâlâ hiçbir başlangıç rolünde yoktur.
- **Ölçüm** (`ReportsBenchmark`, açık olgu; LocalDB, HTTP, ısınmadan sonra 10 tekrarın medyanı; 50.001 kart, 152.303 pozitif + 60.000 sıfır bakiye, 282.200 hareket, 663.999 defter satırı, RCSI açık; hepsi eşiğin altında). Parantez içi eşik:
  - Hareket Liste ilk sayfa 10,1 ms (≤ 300); Ayrıntılı 10,6 (≤ 300); ürün 7,0 (≤ 150); raf 10,8 (≤ 200); belge koduyla 42,5, türü ve kimliğiyle 8,7 (≤ 100); cari 7,9 (≤ 200); lokasyon + bir gün 13,0 (≤ 300); bir ay 9,3 (≤ 500); kullanıcı 10,3 (≤ 300); ürün + tarih 6,7 (≤ 150); hiçbir satıra uymayan 42,6 (≤ 1000); derin sayfa `skip` 100.000 17,3 (≤ 1000); 500 kalemlik hareket ayrıntısı 12,9 (≤ 150).
  - Stok Durumu Liste ilk sayfa 224,6 (≤ 500); marka 23,8 / kategori 61,9 (≤ 500); ürün 4,7 (≤ 100); lokasyon 104,8 (≤ 500); Ayrıntılı ilk sayfa 228,4 (≤ 300).
  - Raf İçeriği tek raf (300 satır) 9,3 (≤ 100); raf harfi (50 raf) 35,5 (≤ 300).
  - 16 eşzamanlı yazma sürerken Liste 15,2 ms (≤ 2 × 10,1).
  - Geri al: tek hareket 38,5 ms (≤ 300); 500 satırlık açılış parçası 182,9 ms (≤ 2 s).
  - Excel: Hareket Ayrıntılı 96.341 satır 14,4 s, çalışma kümesi +248 MB (≤ 60 s, ≤ 500 MB); Stok Durumu Liste 50.002 satır 10,7 s (≤ 30 s); Stok Ayrıntılı bir lokasyon 76.321 satır 22,3 s (≤ 60 s); iki lokasyon birlikte 400 "Çok fazla satır; filtreyi daraltın." 0,2 s (≤ 5 s; 983d40e'den önce 46,6 s).
  - `reporting.StockBalances` toplamı = `StockQuants` pozitif toplamı (754.455). Koşullu indeks gerekmedi; sıfır satır temizliği yapılmadı. Yalnız `AddMovementUserIndex` (`IX_StockMovements_CreatedBy_CreatedAt`) eklendi.
- **Test.** Taban 2416 toplam / 2405 geçer / 11 skipped; şimdi 2486 / 2474 / 12 skipped (yeni açık `ReportsBenchmark`), 0 başarısız, sıfır uyarı.
- **Çelişkilerin çözümü.**
  - 1: `reporting` view'leri ↔ ADR 0001: Reporting gerçek modül oldu, view'ler yalnız okur, tek dar istisna ADR 0013'te; kullanıcı, cari, lokasyon adları Contracts'tan.
  - 2: devir notları Geri al'ı 15'e bırakmıştı: uç, izin ve düğme bu işte; açılış parçası parça parça geri alınır, toplu geri alma 18'in kararıdır.
  - 3: Müşteri × Ürün satış raporu T2'dedir (issue ve spec); Hareket Geçmişi'nin Cari süzgeci hareket düzeyinde "kime ne verdik" sorusunu karşılar.
  - 4: açılış hiç maliyet yazmaz ve izin yoksa fiyat yazılmamıştır: kodun davranışı esastır; izinsizde sütun yok, izinli ve boşta "—".
  - 5: raporlar kendi `*.Export` anahtarını aldı (`Movements.Export`, `Stock.Export`); eski listelerin anahtarı değişmedi.
  - 6: üç okuma noktasında da kilitli rafın miktarı görünür (varsayılan 8); gizleme istenirse `ReportAccess` ve `StockAvailability` katmanında tek kural olarak yapılır.
  - 7: ayrı "belgesiz Ayrılanlar" satırı yok; Ayrıntılı Stok Durumu'nda `documentless=true` ile bulunur.
  - 8: `OpeningImport` için saklı kod yok; gösterim kodu kimliğin ilk 8 hanesi.
  - 9: Geri al ucu işlem anahtarı istemez; diğer on rotanın sözleşmesi değişmedi, karar 18'de.
- **Sapmalar (kodun davranışı).**
  - `MovementTexts` (tür adları, belge etiketi, "nereden nereye", miktar metni) Web.Ui'de değil `Inventory.Contracts`'tadır: metni sunucu yazar (ekranlar ve Excel), DTO'lar tamsayı ve Türkçe metin taşır. Web.Ui'de yalnız ekrana özel yardımcılar (toplamlar, fiyatlar, adresler, gruplama) için `ReportTexts` var.
  - Tür adları motorun var olan adlarıdır ("Stok girişi", "Açılış stoğu", "Ters hareket"); motorun `MovementRules.KindName`'i artık `MovementTexts`'e yönlenir.
  - K3: satır iki yanda da tek lokasyon kodu gösterir (T2 transferi için taraf başına lokasyon gerekir).
  - `raf-icerigi` dışa aktarımı `branchId` olmadan görünen bütün lokasyonları Lokasyon sütunuyla yazar; ekran ucu lokasyonu hâlâ zorunlu kılar.
  - Dışa aktarım sayfaları OFFSET ile okur; her kaynak ilk sayfadan önce sayar ve sınırı aşan listeyi hemen reddeder (983d40e).
  - Eklenenler: ekranın lokasyon kutusu için `GET /api/reports/branches` (işlem yapabilir mi bilgisiyle); `MovementDetail.CanReverse`; `MovementLineRow.UnitCost` (parti maliyeti, Cost.View) ve `Condition`; `BinContentsReportRow.BranchId/BranchCode`.
  - Hareket ayrıntısı çekmece değil iletişim kutusudur; Cari süzgeci (`PartyPicker`) pasif olanlar dahil her cariyi kabul eder.
  - `Reversal` gerekçeleri tohumda son kapsam olarak eklendi.
  - Liste/Ayrıntılı seçimi adrese yazılmaz (ed83ef1); süzgeçler adrestedir.
- **Devirler.** 16, 17, 18 ve T2'nin 2026-12-16 notlarında (T2 için ayrı issue dosyası yok, burada ve `execution-plan.md` Task 15 bölümünde):
  - **T2.** Transfer iki lokasyona dokunduğunda K1 ve K3 genişler (bugün bir satır iki yanda aynı lokasyon kodunu gösterir; hareketin lokasyonu iki taraflı görünürlük olmalı). Satış raporları `reporting.MovementLines` üzerine kurulur (`Sale` + `Deliver`, ters hareket işaretli karşıt, `PartyId` ile). Stok Durumu'na Kontrolde ve Tedarikte kolonları eklenir.
  - **T2, kopya kurallar (inceleme 15 N-4 ve F-3).** Fiyatın alış maliyeti mi satış fiyatı mı olduğu iki yerde yazılıdır: `MovementRules.PriceIsCost` (motor) ve `MovementTexts.PriceIsPurchase` (rapor, K2). Fiyatı maliyet olan yeni bir tür (ör. mal kabulü) eklenirse ikisi birlikte güncellenir; yoksa rapor o türün fiyat sütununu gizler (güvenli yöne kayar, maliyet sızmaz). Aynı şekilde `ReportRules.NormalizeCode` Catalog'un iç `CodeNormalizer`'ının kopyasıdır; normalleştirme değişirse ikisi birlikte değişir. Kalıcı çözüm: tek kural Contracts'ta (`Inventory.Contracts` tür için, `Catalog.Contracts` kod için), motor ona devreder.

**2026-12-16 — düzeltme turu (iki inceleme, "READY AFTER FIXES"; commit'ler `702946a..` belge commit'ine kadar; rapor `task-15-report.md` "Düzeltme turu").** Yukarıdaki notun şu maddeleri değişti:
- **Dışa aktarım** OFFSET sayfalarını artık tek bir `SNAPSHOT` işleminde okur (`ExportSnapshot`; Reporting göçü `AllowSnapshotExports` `ALLOW_SNAPSHOT_ISOLATION ON` yapar). Dışa aktarım sürerken yazılan hareket ya da sıfırlanan bakiye satır tekrarlatmaz, satır düşürmez. Bunu sayfalar arasında satış ve giriş yapan bir test gösterir. Sınır denetimi yalnız sayar (`StockStatusQueries.ExceedsAsync`).
- **Koşullu düzeltme 2 uygulandı.** Tek lokasyonlu okuyucuyla yapılan yeni ölçümde küçük lokasyonun ilk sayfası 300,4 ms, hareketsiz lokasyon 525,5 ms, kullanıcı listeleri 272–284 ms çıktı. Bu yüzden:
  - `StockMovements.BranchId` eklendi; motor her harekete yazar. Inventory göçü `AddMovementBranch` var olanları ilk kalemden doldurur; tetikleyici yalnız o `UPDATE` için, aynı işlemde kapanır.
  - İndeks: `IX_StockMovements_BranchId_CreatedAt (BranchId, CreatedAt DESC) INCLUDE (CreatedBy)`.
  - Reporting göçü `ReadMovementBranch` view'leri bu sütuna bağlar.
  - Yeniden ölçüm: 12,4 / 2,8 / 4,0–23,1 ms. Tablo ADR 0013'te; "lokasyon + bir ay" artık gerçekten `branchId` taşır, 10,8 ms.
- **Geri al:** sayımdaki ya da pasif rafa takılan geri alma 409 (motorun metni). İletişim kutusu açıklamayı gerekçe adından kalan yere sınırlar (`MovementLimits.NoteRoom`, sunucuyla aynı 200). Uç testleri eklendi: sayım farkı geri alınır ve `CountResults` aynı kalır; kilit; pasif gerekçe; yalnız telefon; ayırmanın geri alınması ayırmayı kapatır; 500 kalemlik parça.
- **Kullanıcı süzgeci** `Movements.View` ile kalır, görülen lokasyonlarla sınırlıdır; oturum adı yalnız `Identity.Users.View` ile gelir.
- **Ekran ve dosya:**
  - Dosyalarda "Tanım" yerine "Tam kod" yazar; üç ayrıntılı dosyaya ve ekranlara Marka eklendi.
  - Stok Durumu/Raf İçeriği satırı Hareket Geçmişi'ni ve belge bağlantıları ayırma/sayım ekranını yalnız o izin varsa açar.
  - Boşluklu süzgeç sayfayı bir kez yükler.
  - Tarih 2000–2100 dışındaysa 400 döner.
  - Raf harfi A-Z değilse kendi iletisi çıkar.
  - Belge kodu süzgeci türü de kullanır (6,2 ms).
- **Test:** 2504 toplam / 2492 geçer / 12 skipped / 0 başarısız.

**2026-12-16 — son düzeltmeler (yeniden inceleme "READY", tarayıcı kabulü geçti; commit'ler `b2223fe..e223b20`).**
- **Muhafaza sütunu (F-1).** Stok Durumu Ayrıntılı, Raf İçeriği ve üç dosyanın (`hareket-satirlari`, `stok-bakiyeleri`, `raf-icerigi`) Muhafaza sütunu, muhafaza takipsiz kartta "—" yerine "Belirtilmemiş" yazar. Liste çipleri, Raf Sorgula ve süzgeç kutusu da böyle yazar. K3'ün kuralı yalnız Kaynak/Hedef metni içindir: orada "Belirtilmemiş" yazılmaz.
- **Geri al iletişim kutusu.** Kısa bir gerekçede yazılan açıklama, adı daha uzun bir gerekçeye geçince sığmıyorsa "Geri al" kapalı kalır (`MovementLimits.NoteFits`, sunucunun kuralı).
- **`AddMovementBranch`.** Doldurma betiği `SET XACT_ABORT ON` ile kendi işleminde çalışır; bir hata tetikleyicinin kapatılmasını da geri alır.
- **Sınır testi.** Bir modülün DbContext'i listede olmayan bir şema bildirirse kırılır.
- **Devirler.**
  - 18'e veritabanı ayarları eklendi: `db_owner`, açık işlemler, `READ_COMMITTED_SNAPSHOT`, geri dönüş sırası.
  - T2'ye kopya kurallar eklendi (yukarıda).

**2026-12-17 — 16b'den.** Liste/Ayrıntılı ortak bileşene (`ListModeSwitch`) çıktı (16b); seçim adreste yine yok.


**2026-12-21 — 17'de bağlandı:** Hareket Geçmişi, Stok Durumu ve Raf İçeriği `Stock` konusuna abone olur: ilk sayfadaysa sessiz yenilenir (süzgeç, adres, kaydırma korunur), "Daha fazla" sonrası "Liste değişti · Yenile" şeridi çıkar. Geri al aynı sinyali üretir (ayırma altındaki Geri al `Reservations` da yollar).
