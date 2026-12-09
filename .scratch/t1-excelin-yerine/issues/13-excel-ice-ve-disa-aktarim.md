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
- **Dışa aktarım.** 21 liste ve 20 liste sayfasında "Excel'e aktar" düğmesi var. Kaynak ekranın kendi sorgusunu okur. Liste hem `*.Export` hem görüntüleme iznini ister. Fiyat (`Inventory.Price.View`) ve KVKK sütunları (`Parties.Parties.Details`) izni olmayana hiç yazılmaz. 100.000 satırı aşan liste 400 alır.
- **İzinler.** Altı özellik, her biri `Import` ve `Export`:

  | Özellik | Anahtarlar | Şablonlar |
  |---|---|---|
  | Ürün kartları | `Catalog.Products.Import/Export` | ürün kartları, min/maks |
  | Tanımlar | `Catalog.Definitions.Import/Export` | ana kodlar, kayış profilleri |
  | Eşdeğerlik | `Catalog.Equivalence.Import/Export` | ek kod sözlüğü, sınıf ilişkileri, ana kod eşleri |
  | Eşdeğerlik istisnaları | `Catalog.EquivalenceExceptions.Import/Export` | kart istisnaları, eşdeğer grupları |
  | Cariler | `Parties.Parties.Import/Export` | cariler |
  | Raflar | `Inventory.Bins.Import/Export` | raflar |

  `Import` yalnız Yönetici'dedir; `Export` Şube Sorumlusu'nda da vardır. Ayarlar Roller'den değişir. Stok tarafındaki diğer listeler (lokasyonlar, ayırmalar, sayımlar, sayım farkları, muhafaza durumları, gerekçeler) da `Inventory.Bins.Export` ile aktarılır.
- **Ölçüm** (`ExcelImportBenchmark`, LocalDB, 50.000 kart):

  | Ölçüm | Sonuç | Eşik |
  |---|---|---|
  | Deneme | 2,2 s (karışık dosyada 4,9 s) | ≤ 60 s |
  | Yazma | 19,9 s (100 parça × ~200 ms) | ≤ 180 s |
  | Dışa aktarım | 10,7 s, en çok 109 MB yönetilen bellek artışı | ≤ 30 s, ≤ 500 MB |

  08 R1 ve R3 ile 12'nin üç sınırı da eşiğin altında (aşağıdaki "13'te kapandı" notları).
- **13 ile 14 arasındaki çizgi.** 13 stok yazmaz. 14 yalnız "Açılış stoğu" şablonunu ve `IStockPosting` yazımını ekler.
- **Kabul.** Tarayıcı adımları (C-1…C-14) denetleyicide. Örnek dosyalar `.superpowers/sdd/execution-plan/test-data/task-13/`'te. Rapor: `.superpowers/sdd/execution-plan/task-13-report.md`.
