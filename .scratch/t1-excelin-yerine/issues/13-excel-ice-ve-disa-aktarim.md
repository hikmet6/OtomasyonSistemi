# 13 – Excel içe ve dışa aktarım

Status: needs-triage
Blocked by: 04, 05, 07, 09

## Kapsam

- Tüm listelerde Excel'e aktar (ClosedXML; özellik bazında `*.Export` izni).
- Ortak içe aktarım akışı: şablon indir → doldur → yükle → deneme modunda satır bazında hata raporu → onayla yaz (`*.Import` izni).
- Şablonlar: ürün kartları; ana kodlar ve ölçüler; ek kod sözlüğü; sınıf ilişkileri; ana kod eşleri; kart istisnaları ve eşdeğer grupları; kayış profilleri; raflar; cariler; min/maks.

## Kabul ölçütleri

- Deneme modu veritabanına hiçbir şey yazmaz.
- Hatalı satırlar satır numarası ve nedeniyle raporlanır; hatası olan bir dosyadan hiçbir satır yazılmaz.
- 50.000 satırlık ürün dosyasının içe aktarım süresi ölçülür ve kabul edilebilir bulunur.

## Bağlam

PDF/Excel kütüphaneleri: ClosedXML (MIT). QuestPDF lisans riski nedeniyle kullanılmaz.

## Comments

**2026-12-02 — son incelemeden devralınanlar (05 sonrası).** Ürün içe aktarımı kartları endpoint'ten geçirmeden yazmamalı; 07'de çıkarılacak `ProductWriter`/`CategoryWriter` servisini (doğrulama, iç kod sayacı, normalize, eşdeğerlik anahtarı) kullanmalı. Yaklaşık 50 bin kart için sayaç tek tek `UPDATE ... OUTPUT` yerine kategori başına blok ayırma ile çalıştırılabilir; ölçülerek karar verilir.

**2026-12-03 — 06'dan devralınanlar.** Kayış profili Excel şablonu ile içe/dışa aktarımı bu işe kaldı; şablon Li/Lw/La fark sütunlarını da taşır, bunları sahip dolduracak. Doğal anahtar `Code`.

**2026-12-04 — 07'den devralınanlar.** Kart içe aktarımı `ProductWriter` üzerinden yapılır. Yazıcı her kartta ana kodu tam koddan türetir ve gerekirse açar; anahtarı, ek satırlarını ve durumu yazar. Sözlük bellekte önbellekli olduğu için kart başına ek maliyet yalnızca ayrıştırmadır. Toplu yazımda kartlar `KeyVersion = 0` ile yazılırsa arka plan yeniden hesaplaması onları anahtarlar: 50 bin kart LocalDB'de yaklaşık 12 saniye sürdü. `ProductWriter.CreateManyAsync` ve kategori başına blok sayaç bu işe kaldı. Ek Kod Sözlüğü Excel şablonu için doğal anahtar `(Kategori, Konum, Jeton, Marka)`. Sütunlar `Equivalence/Defaults/affixes.csv` ile aynı olabilir: Grup, Jeton, Konum, Marka, Sınıflar, Etki, Açıklama, Kaynak, Not.

**2026-12-06 — 09'dan devralınanlar.** Raf içe aktarma için toplu açma hazır: `BinWriter.CreateManyAsync(branchId, codes, note, dryRun)` (Inventory içi; tek `SaveChanges`, satır bazında Yeni / Zaten var / Geçersiz raporu (`BinBatchOutcome.Create` / `Exists` / `Invalid`), en çok 1000 kod, tekrarlar bir kez sayılır). Raf şablonunun doğal anahtarı `(Lokasyon kodu, Raf kodu)`. Kod kuralı `BinCodeRules` (`Inventory.Contracts`; `TryNormalize`, `Check`, rezerve alan kodları). Özel alan kodları raf olarak açılamaz (hata satırı).

**2026-12-07 — 10'dan devralınanlar.** Stok satırları içeri `IStockPosting.PostAsync` ile alınır, tabloya doğrudan yazılmaz. Bir çağrı en çok 2000 satır alır ve bir lokasyonda kalır. Her parçaya ayrı bir `IdempotencyKey` verin, ör. `import-{dosyaKimliği}-{parça}`: yarıda kalan aktarım yeniden çalıştırılınca aynı parça ikinci kez yazılmaz. Birim çevrimi motorda yapılır (`PostingLine.UnitId`); 3 ondalığı aşan çevrim satır hatası olur. Muhafaza adı `GET /api/stock/conditions` listesindeki ada eşlenir; boş bırakılırsa takipli kategoride varsayılan, takipsiz kategoride Belirtilmemiş olur. Kartlar Inventory'den açılamaz: kart açma `ProductWriter` üzerinden Catalog'dadır.

**2026-12-08 — 08 düzeltme incelemesinden (R1, R3; 11'in Adım 0'ında devredildi).** İkisi de bugünkü ölçekte sorun değil; içe aktarım gerçek veriyi getirince ölçülmeli. (R1) Bir arama katmanında 2000'den çok aday varsa `IStockAvailability.GetStockedAsync` ürün süzgeci olmadan lokasyonların bütün stoklu (ürün, lokasyon) çiftlerini okur, her tuş vuruşunda; maliyet sorguyla değil toplam stok satırıyla büyür (kıyas verisinde 91 ms). Seçenekler: aday kimlikleri birkaç bine kadar parça parça göndermek (`LevelsAsync` gibi), `StockedProducts`'ı istek ve lokasyon başına birkaç saniye önbelleğe almak, `(BranchId, BinKind) INCLUDE (ProductId) WHERE Quantity > 0` dar indeksi; en azından 13'te gerçek stokla `SearchBenchmark` yeniden çalıştırılmalı. (R3) Sürüklenme denetimi beş dakikada bir bütün tanımları ve her ana kodu okuyup okuma kilidi altında karşılaştırır (`CatalogSearchIndex.cs`, `SameDefinitions`); on binlerce ana kodla pahalılaşır. Seçenek: `BaseRow` ve üyeleri dizine yazılırken özetlenip kilit dışında karşılaştırılır ya da kategori başına karşılaştırılır.

**2026-12-08 — 11'den.** Alış girişi ve Düzeltme girişi `ProductWriter`'a dokunmaz. Excel içe aktarımı 11'in `OperationRules`/`StockOperations` yolunu kullanmak zorunda değil, kendi akışı olabilir. Kullanacaksa tek lokasyon kuralına ve işlem anahtarına (en çok 64 karakter, aynı gövde = aynı sonuç) uymalıdır.

**2026-12-09 — 12'den.** Sayım Farkları raporunun satır tipi hazır: `CountDifferenceRow`, `GET /api/counts/differences`, izin `Inventory.Counts.Differences`; fiyat ve maliyet taşımaz. Excel'e aktarım bu ucu sayfa sayfa (`take` ≤ 200) okuyabilir. Sayım satırının içe aktarımı (sayım listesini Excel'den yüklemek) kapsamda değil. Gerekirse `POST /api/counts/{id}/lines` kullanılır; satır kimliği istemcinindir ve tekrarı tek satır yapar.

**2026-12-09 — uygulandı (commit `c9efe9a..`, "Issue 13 step 0–15"; karar kaydı ADR 0011).**
- **S1 = b ve S2 = b (denetleyici kararı, sahibe sorulmadı).** Kip yükleme başına seçilir. Varsayılan "Yalnız yeni kayıt ekle"dir. "Var olanı da güncelle" yalnız dolu hücreleri yazar, hiçbir şeyi silmez; kilitli alanı değiştiren satır hatalıdır. Bilinmeyen marka yalnız "Onayla ve yaz" ile açılır ve deneme "n yeni marka açılacak: …" notunu verir. Kategori, birim, lokasyon ve tedarikçi hiçbir zaman açılmaz.
- **Akış.** Menüde "Excel" grubu ve `/excel` sayfası (Excel İçe Aktar) var. Kullanıcı şablonu indirir, dosyayı yükler, kipi seçer ve **Dene**'ye basar. Rapor özet çiplerini, uyarıları, notları, ilk 200 hatayı ve "Hata raporunu indir" düğmesini gösterir. **Onayla ve yaz** yalnız hatasız denemeden sonra ve aynı dosya özetiyle çalışır. Uçlar:
  - `GET /api/excel/templates`, `GET /api/excel/templates/{şablon}/file`,
  - `POST /api/excel/imports/{şablon}` (`commit`, `expectedHash`, `mode`), `POST /api/excel/imports/{şablon}/error-report`,
  - `GET /api/excel/exports`, `GET /api/excel/exports/{anahtar}`.
- **On bir şablon.** `urun-kartlari`, `min-maks`, `ana-kodlar` (`?categoryId=`, sütunlar kategorinin özellikleri), `kayis-profilleri`, `ek-kod-sozlugu`, `sinif-iliskileri`, `ana-kod-esleri`, `kart-istisnalari`, `esdeger-gruplari`, `cariler`, `raflar`. Kartlar `ProductWriter.CreateManyAsync` ile 500'lük parçalarla yazılır; iç kod kategori başına blok olarak ayrılır (50.000 numara 27 ms, satır başına yol 10,3 s).
- **Dışa aktarım.** 21 liste ve 20 liste sayfasında "Excel'e aktar" düğmesi var. Kaynak ekranın kendi sorgusunu okur; düğme ekranın o anki süzgeçlerini gönderir, dosyada ekranda görünenler olur (düzeltme turu). Ekranın reddettiği süzgeç 400 alır. Liste hem `*.Export` hem görüntüleme iznini ister. Fiyat (`Inventory.Price.View`) ve KVKK sütunları (`Parties.Parties.Details` ya da `Parties.Parties.Manage`, ekrandaki kural) izni olmayana hiç yazılmaz. 100.000 satırı aşan liste 400 alır. Her dışa aktarım bir denetim günlük satırı bırakır (kullanıcı, liste, satır sayısı, süzgeç adları, gizlenen sütunlar; içerik yok). Tarihler İstanbul saatiyledir.
- **İzinler.** Altı özellik, her biri `Import` ve `Export`:

  | Özellik | Anahtarlar | Şablonlar |
  |---|---|---|
  | Ürün kartları | `Catalog.Products.Import/Export` | ürün kartları, min/maks, ana kodlar |
  | Tanımlar | `Catalog.Definitions.Import/Export` | kayış profilleri (dışa aktarımda kategori, marka, birim de) |
  | Eşdeğerlik | `Catalog.Equivalence.Import/Export` | ek kod sözlüğü, sınıf ilişkileri, ana kod eşleri |
  | Eşdeğerlik istisnaları | `Catalog.EquivalenceExceptions.Import/Export` | kart istisnaları, eşdeğer grupları |
  | Cariler | `Parties.Parties.Import/Export` | cariler |
  | Raflar | `Inventory.Bins.Import/Export` | raflar |

  `Import` yalnız Yönetici'dedir; `Export` Şube Sorumlusu'nda da vardır. Ayarlar Roller'den değişir. Stok tarafındaki diğer listeler (lokasyonlar, ayırmalar, sayımlar, sayım farkları, muhafaza durumları, gerekçeler) da `Inventory.Bins.Export` ile aktarılır.
- **Ölçüm** (`ExcelImportBenchmark`, LocalDB, 50.000 kart; beş sütunlu yalnız yeni kart dosyası, düzeltme turundaki gerçekçi dosya aşağıda):

  | Ölçüm | Sonuç | Eşik |
  |---|---|---|
  | Deneme | 2,2 s (karışık dosyada 4,9 s) | ≤ 60 s |
  | Yazma | 19,9 s (100 parça × ~200 ms) | ≤ 180 s |
  | Dışa aktarım | 10,7 s, en çok 109 MB yönetilen bellek artışı | ≤ 30 s, ≤ 500 MB |

  08 R1 ve R3 ile 12'nin üç sınırı da eşiğin altında (aşağıdaki "13'te kapandı" notları).
- **13 ile 14 arasındaki çizgi.** 13 stok yazmaz. 14 yalnız "Açılış stoğu" şablonunu ve `IStockPosting` yazımını ekler.
- **Kabul.** Tarayıcı adımları (C-1…C-14) denetleyicide. Örnek dosyalar `.superpowers/sdd/execution-plan/test-data/task-13/`'te. Rapor: `.superpowers/sdd/execution-plan/task-13-report.md`.

**2026-12-15 — düzeltme turu (commit `75c0df8..`; incelemeler `review-13-engine.md`, `review-13-platform.md`; rapor `task-13-report.md` "Fix round").**
- **Yazma sonuna kadar sürer.** Bütün dosya doğrulandıktan sonra parçalar sunucunun belirteciyle yazılır; tarayıcı kapansa da yazma biter, arama dizini ve eşdeğerlik yenilemesi her durumda çalışır. Ekranın Excel çağrıları 15 dakika bekler.
- **Sınırlar.** 2.000.000 hücre, 64 MB paylaşılan metin, her XML parçası DTD'siz; süreç başına aynı anda 2 Excel işi, fazlası "Sistem meşgul, biraz sonra tekrar deneyin." (503).
- **Okuma.** Metin hücresindeki "1.500" belirsiz sayıdır ve reddedilir; tarihe dönmüş kod hücresi satır hatasıdır; gizli ilk sayfa uyarı verir.
- **Cariler.** Dosya tek transaction'dır. Var olan unvanla yeni cari, başka carideki vergi numarası ve dosyada iki kez yazılan vergi numarası uyarıdır, hata değildir (cila turunda düzeltildi; issue 04: aynı VKN'yle ikinci kart engellenmez).
- **Min/maks** yalnız min/maks yazar (kartın başka alanı yeniden denetlenmez, ana kod açılmaz). Bir kart dosyada hem İç kodla hem (Marka, Tam kod) ile yazılamaz.
- **İzin.** Ana kodlar `Catalog.Products.Import/Export` ile (yukarıdaki tablo düzeltildi). Kullanamadığı şablona bağlantıyla gelen kullanıcı "Bu şablonu kullanma izniniz yok." görür.
- **Dışa aktarım.** Düğmeler ekranın süzgeçlerini gönderir; denetim günlük satırı; İstanbul saati; iki kategorinin paylaştığı ad yerine kod öneki.
- **Ölçüm** (gerçekçi dosya: her kartta iki barkod ve tedarikçi, on kartta biri yeni markadan):

  | Ölçüm | Sonuç | Eşik |
  |---|---|---|
  | Deneme | 3,3 s (karışık dosyada 5,6 s) | ≤ 60 s |
  | Yazma | 29,1 s (100 parça × ~290 ms) | ≤ 180 s |
  | Güncelleme kipi, 50.000 var olan kart (5.000 değişik) | deneme 46,9 s, yazma 48,5 s | ≤ 60 s, ≤ 180 s |
  | Dışa aktarım | 16,1 s, en çok 170 MB yönetilen bellek artışı | ≤ 30 s, ≤ 500 MB |

  Güncelleme kipinin denemesi eşiğe yakındır (kart başına ~0,9 ms; yeni kartta ~0,07 ms). Bugünkü veride sorun değil; gerçek 50.000 kartlık güncelleme dosyası gelirse önce bu yol incelenmeli.

**2026-12-15 — cila turu (inceleme `review-13-fixround.md`; rapor `task-13-report.md` "Polish round").**
- **Cariler.** Aynı vergi numarası (başka bir caride ya da dosyanın iki satırında) artık uyarıdır: deneme raporu satırları ve numarayı taşıyan carinin kodunu listeler, satırlar yazılır. Bu, issue 04'teki kararla ve Cariler ekranıyla aynıdır.
- **Yanıtsız yazma.** Yazma yanıtı gelmezse (bağlantı koptu ya da süre doldu) ekran deneme raporunu siler, "Onayla ve yaz" kapanır ve "yazma sürüyor ya da tamamlanmış olabilir; yeniden Dene'ye basın" der. Böylece ikinci basış kodsuz yeni carileri iki kez açamaz.
- **Okuma sınırları** parçanın adına değil türüne bakar: adı ya da uzantısı değiştirilmiş sayfa ve paylaşılan metin parçası da sayılır.
- **Açık kalan.** Kayış kartı anahtar önbelleğinin artımlı tazelemesinin iki dar boşluğu (ekranda açılıp okumadan sonra kaydedilen, damgası eski kart; kayış kategorisinden çıkan kartın eski anahtarı) ve bu tazelemenin ayrı testi. İkisi de ekranın kendi tekrar yolundan dardır (ADR 0011).

**2026-12-15 — 14'te kapandı.** Açılış stoğu şablonu (`acilis-stogu`) 13'ün motoruna bir `IImportTemplate` olarak eklendi (ADR 0012). `ImportContext.ImportId` parça anahtarlarını (`import-{ImportId:N}-{n}`, parça 500 satır) ve belge kimliğini verdi. Ortak okuyucuya `ExcelColumn.Aliases` eklendi (sahibin başlıkları için). Eksik kart ve rafı açılış kendisi açar (`IOpeningCards` / `ProductWriter` toplu yolu ve `BinWriter`); 13'ün ortak yazıcıları bunun için yeterliydi ve "önce Ürün kartları şablonuyla aç" gerekmedi. Excel ekranına (hub) "Açılış tarihi" alanı eklendi.

**2026-12-16 — 15'te kapandı.** Beş yeni dışa aktarım kaynağı eklendi: `hareketler`, `hareket-satirlari`, `stok-durumu`, `stok-bakiyeleri`, `raf-icerigi`. Hareket kaynakları `Inventory.Movements.Export`, stok kaynakları `Inventory.Stock.Export` ister (Şube Sorumlusu); alış fiyatı ve satış fiyatı sütunları izinsizde dosyaya yazılmaz. Her kaynak ilk sayfadan önce sayar ve 100.000 satırı aşan listeyi hemen 400 ile reddeder.


**2026-12-21 — 17'de bağlandı:** İçe aktarım yayını `Catalog` konusu olarak bağlandı (`LiveCatalogSubscriber`; toplu kart yazımları ayrıca bir `Wide` sinyal yollar). Ürün Ara, ürün ayrıntı kutusu ve Tanımsız Ekler (ve zil) kendiliğinden yenilenir.
