# 08 – Arama ve Raf Sorgula

Status: ready-for-human
Blocked by: 07, 09, 10

## Kapsam

- Arama sırası: barkod → iç kod → alternatif kod → ayrıştırılmış sorgu.
- Yazdıkça arama: son yazılan parça tamamlanmamış sayılır (`6004 2R` → 2RS, 2RSH, 2RZ…).
- Sonuç katmanları: tam eşdeğer → koşullu eşdeğer → aynı ana kodda yazılan ekleri içeren varyantlar (`6004 2RS C3`) → aynı ana koddaki diğer varyantlar (`6004 ZZ`) → aynı ebattaki diğer ana kodlar. Katman içinde satılabilir stoğu olanlar, önce bulunulan lokasyon olmak üzere, üstte.
- Ölçü araması (`20x42x12`, `20x42`, `17x1350`) ve kayış araması; ek kod filtre çipleri ve ölçü filtresi.
- Sonuç satırında lokasyon bazında stok kolonları: satılabilir, Gelenler (raflanmadı), Ayrılanlar, Gidecekler, Yoldaki, Hasarlı, Kontrolde; muhafaza durumu renkle.
- Katalog için bellekte arama dizini (katalog olaylarıyla güncellenir); stok kolonları SQL'den.
- Raf Sorgula: raf kodu ya da raf QR'ı ile rafın içeriği.

## Kabul ölçütleri

- `6004 2RS` sonuçları yukarıdaki katman sırasına uyar.
- 50.000 kartla arama 300 ms altında yanıt verir (ölçülür).
- Kamerayla okutulan barkod ya da iç kod doğrudan ürünü, raf QR'ı (`B:<lokasyon>:<raf>`) rafı açar.

## Bağlam

ADR 0002 · GLOSSARY: Eşdeğer, Koşullu Eşdeğer, Satılabilir Stok

## Comments

**2026-12-03 — 06'dan devralınanlar.** Ölçü araması (`17x1350` ve yazım çeşitleri) liste uçlarında eşitlikle zaten çalışıyor. Bu iş onu yazdıkça aramaya, katmanlı sıralamaya ve bellekteki arama dizinine ekler. Ölçü sorgusu şu an metin aramasının yerine geçer; ikisinin birlikte nasıl sıralanacağı burada karara bağlanır.

**2026-12-04 — 07'den devralınanlar.** Kartta `EquivalenceKey`, `EquivalenceBase` (kanonik ana kod) ve `EquivalenceRootCategoryId` var. İndeksler: `(CompanyId, EquivalenceRootCategoryId, EquivalenceKey)` filtreli ve `(CompanyId, EquivalenceRootCategoryId, EquivalenceBase)`; katman 3–4 bunlarla kurulur. Değişiklik olayı `ICatalogChangeFeed` hazır; abonesi yok. Tek örnek `CatalogChangeFeed` şu olayları verir: `Saved` (her kart kaydı bir kez), `Recomputed` (yeniden hesaplanan her grup) ve `Changed` (sözlük ya da tablo değişti). Arama dizini buna abone olur. Koşullu anahtarlar `ConditionalKeys.For(key, relations, conditionalAliases)` ile bulunur (saf; en çok 2 değişiklik, en çok 32 anahtar). Kartın eşdeğerlerini kuran mantık `EquivalenceQueryEndpoints.EquivalentsAsync` içinde. Ürün listesinde `parseStatus` süzgeci var. Toplu sözlük değişikliğinde rozet bitene dek eski anahtar geçerli; `GET /api/equivalence/status` bekleyen kart sayısını verir.

**2026-12-06 — iş sahibi kararı: iki biçimde okunan kodda arama iki okumayı da getirir.** `6082RS` gibi ayırıcısız yazılıp iki türlü okunabilen kodlarda (ana kod 608 + `2RS` ya da ana kod 6082 + `RS`) arama okumalardan birini seçmez, ikisinin sonuçlarını birlikte getirir. İş sahibinin sözü: "hem 608-2RS hem 6082-RS sonucunu da göreyim." Kabul ölçütü: arama metni ya da kartın tam kodu iki türlü okunuyorsa her okumanın katmanlı sonuçları (katman sırası okuma içinde aynen geçerli) ayrı bir grup olarak, grubun başında okumanın etiketiyle (`608 · 2RS`, `6082 · RS`) listelenir. Aynısı Belirsiz kartın kendi Eşdeğerler panelinde de geçerli; panel her okuma için ayrı grup gösterir (panel bu işin kapsamındaysa burada, değilse kart ekranının işine not düşülür). Örnekler: `6082RS` yazılınca 608 2RS kartları ve eşdeğerleri ile 6082 RS kartları ve eşdeğerleri iki grup olarak gelir; `22062RS` yazılınca 2206 2RS ve 22062 RS grupları gelir; `62042RS` tek biçimde okunur (6204 + `2RS`), tek grup gelir ve okuma etiketi çıkmaz. Motor tarafı: ayrıştırıcı bugün ana kodun kesim uzunluklarını (`BaseCodeReader.CutLengths`) bulup `DesignationParser` içinde okumalardan birini seçiyor ve kartı Belirsiz işaretliyor; bu iş motorun belirsiz bir kodun tüm okumalarını (ana kod + ekler) dışarı vermesini ister, yalnız birini değil. Ayrıştırma önizlemesi de iki okumayı birlikte göstermeli (iki "Ana kod" çipi); bu, 07'deki R3'ü kapatır. Kartın kaydı değişmez: Belirsiz kalır ve yalnızca kart istisnasıyla eşleşir; iki okuma yalnız arama ve önizlemede gösterilir.

**2026-12-06 — 09'dan devralınanlar.** Sıra 09 → 10 → 08; bu iş artık 09'a da bağlı. Raf adresleme hazır: `BinLabel` (SharedKernel; `Format`, `TryParse`, önek `B:` büyük/küçük harf duyarsız), `IBinDirectory` (`Inventory.Contracts`: `FindAsync`, `FindByCodeAsync(lokasyonKodu, rafKodu)`, `ListAsync(branchId, kinds, includeInactive)`; sıra alanlar önce, sonra raflar `SortKey`'e göre) ve `GET /api/bins/resolve?label=B:MAGAZA:AB01` (okunamayan etiket 400 `label`, bilinmeyen 404, erişim yoksa 403; pasif raf da döner, ekran "Pasif" yazar). Raf Sorgula yalnızca etiket biçimini çözer; çıplak raf kodu bir lokasyonun rafını tesadüfen seçmesin diye lokasyon seçiciyle (`GET /api/bins/branches`) birlikte aranmalı. 08 brifindeki `BinLabel` adımı kalktı (09'da yapıldı); 08 brifindeki 08a/08b bölme metni eskidi, brifin sonundaki "Sahip kararları" (S2 b: bölme yok) geçerlidir.

**2026-12-07 — 09 inceleme düzeltmeleri.** `resolve` artık önce lokasyonu denetler: görme yetkisi olmayan kullanıcı, raf var olsun olmasın, 403 alır. `IBinDirectory.FindByCodeAsync` bir alan kodu (`GELENLER` …) sorulduğunda lokasyonun eksik alanlarını önce tamamlar.

**2026-12-07 — 10'dan devralınanlar.** `IStockAvailability.GetAsync(productIds)` hazır. 08 brifindeki taslaktan farkları:
- `InInspection` yok.
- `Incoming` ayrı sütun değil, `Available`'ın içindeki parça ("12 (3'ü Gelenler'de)").
- Yalnız stoklu lokasyonlar gelir, sıra `IBranchAccess.ListAsync`'in sırasıdır; "Satılabilir > 0 önce" sıralaması 08'in işi.
- `AvailableByCondition` öncelik sırasıyla gelir.

Çağıranın kimliği ve `Inventory.Stock.View` izni (kanal duyarlı) içeride sorulur. İzin yoksa ya da çağıran yoksa (arka plan işi) sözlük boş döner, stoksuz kart da sözlükte yoktur. 100 kart yaklaşık 5 ms, 1000 kart 28 ms (`StockBenchmark`). Raf Sorgula'nın veri ucu `GET /api/stock/bins/{binId}/contents?skip=&take=` (en çok 500): iç kod ve giriş tarihine göre sıralı, fiyat ve maliyet içermez. Bin `IBinDirectory.FindByCodeAsync` ile bulunur. Ürünün lokasyon ve raf kırılımı `GET /api/stock/products/{productId}`. Kart bilgisi tek turda `IProductCatalog.FindManyAsync` ile okunur. "Cihazın lokasyonu" sorgusu hâlâ 08'in işidir.

**2026-12-08 — uygulama notu (commit `e3c59ae..`, adımlar 1–12; rapor `.superpowers/sdd/execution-plan/task-08-report.md`).** Kod ve testler tamam. Tarayıcı kabulü denetleyicide (Status `ready-for-human`).
- **Bellek dizini, tek örnek (ADR 0008).** `CatalogSearchIndex` uygulama açılırken kurulur. Kayıt işlemi bitince aynı istekte `ICatalogChangeFeed` ile güncellenir: yeni `BaseCodeSaved` ve `ReferenceDataChanged` olayları var, kategori/marka/birim/kayış profili uçları uç süzgeciyle yayınlar. Bir kartın iki yenilemesinden sonra okuyan kazanır. Başarısız yenileme dizini kirli bırakır; beş dakikalık sürüklenme denetimi farkı görünce dizini yeniden kurar. İki uygulama örneği çalışırsa dizinler birbirini görmez, fark en geç beş dakikada onarılır. Stok dizinde değildir.
- **Okuma ve katman modeli.** Sıra: kimlik (barkod → iç kod → alternatif kod) → `QueryReader` okumaları → beş katman. Her okuma ayrı gruptur. Birden çok okumada gruplar etiketlidir ("608 · 2RS"); Belirsiz kart grupta "Olası" olarak görünür. Son jeton tamamlanır (`6004 2R`). Tek karakterlik yarım jeton (`6004 2`) tamamlanmaz; ana kod okuması ve "Çok sayıda olası ek" bildirimi verir. Tohum sözlüğünde 12'den çok anahtar çıkmadığı için brifteki "12'den çok" kuralı ayrıca tek karakter kuralıyla tamamlandı. Önde yazılan marka tercih olur (S4); yalnız o markanın ekiyle okunan kod (`6204 VV` → NSK) markaya kapsamlı okunur.
- **Ölçü rolü.** `AttributeDefinition.SizeRole` (d, D, B) yalnız sayı özelliğinde ve kategoride rol başına bir kez olur. Rol alanını göndermeyen kayıt rolü siler. 5. katman ve ölçü araması bu rollerden okur; ölçüsü girilmemiş ana kodda "Bu ana kodun ölçüsü girilmemiş" bildirimi çıkar.
- **Ölçü sorgusu metnin yerine geçer.** `20x47x14` ya da `17x1350` kart bulursa ölçü grupları metin grubunun yerine geçer ("Rulman d × D", "Kayış d × L"); kart bulamazsa metin grubu gelir. Ölçü verisi yokken `17x1350`'nin yanıtı `Designation` türünde ve grupsuzdur.
- **Stok birleştirme.** Tutulan adayların stoğu tek `IStockAvailability.GetAsync` çağrısıyla gelir. Katman içinde stok katmanı önce gelir: seçili lokasyonda stoklu → başka lokasyonda stoklu → stoksuz; sonra aktiflik, marka, kural, kod. Katman en çok 1000 aday tutar (metin 50). Kesim stoksuz sıraya göre yapılır; stok yalnız tutulan adayları yeniden sıralar. Satırda yalnız Satılabilir görünür ("12 (3'ü Gelenler'de)"). Ayrılanlar, Gidecekler, Yoldaki ve Hasarlı yalnız > 0 ise işaret bırakır ve tıklayınca açılan ayrıntıda listelenir. Kontrolde hiçbir yerde yok (2026-12-08 kararı).
- **API.** `GET /api/search` ve `GET /api/search/resolve` `Catalog.Products.View` ister. Fiyat `Inventory.Price.View`, stok `Inventory.Stock.View` ister. Bilinmeyen `branchId`, `categoryId` ya da `brandId` 400, görülemeyen lokasyon 403 döner. `categoryId` metnin okunduğu kökü de daraltır. `resolve` raf etiketini yalnız tanır (`Bin`), rafı aramaz. `GET /api/devices/current` onaylı cihazın lokasyonunu verir. Yönetim listesi `GET /api/products?q=` SQL'de kalır: 50.000 kartta `6204` için ~291 ms ölçüldü, 300 ms eşiğinin altında.
- **Dev tohumu.** `POST /api/dev/stock/seed` yalnız Development ortamında haritalanır ve yönetici ister. Sabit işlem anahtarları sayesinde tekrar çağrı bir şey değiştirmez. `OpeningBalance` yalnız rafa yazdığı için Gelenler payı "AA01'e 15 açılış + 3 Gelenler'e taşı" ile kurulur. Sonuç brifteki sayılardır: Satılabilir 12, Gelenler 3, Ayrılanlar 2, Hasarlı 1. 11'in giriş ekranları gelince uç kaldırılabilir.
- **Ölçüm** (`SearchBenchmark`, 50.011 kart): dizin 0,23 s'de kurulur ve ~14 MB tutar. Karışık sorgu setinde HTTP p95 48 ms, sunucu p95 38 ms. Bir kart 1,1 ms'de yenilenir.
- **Devir notları.**
  - **11:** Giriş ekranlarının yazdığı stok Ürün Ara'da hemen görünür, çünkü stok dizinde değil. Dev tohumu o zaman kaldırılabilir.
  - **13:** Ana kod + ölçü şablonu `SizeRole` sütunlarını (d, D, B) doldurur. Kategori/özellik içe aktarımı mevcut `SizeRole`'ü göndermeli; göndermezse rol silinir. Ürün içe aktarımı `ProductWriter` üzerinden giderse dizin olayları çalışır. Doğrudan toplu yazımdan sonra tek `ReferenceDataChanged` ya da `RebuildAsync()` çağrılmalı. M8 (Tanımsız Ekler tam tablo sorguları) 13'ten önce yapılmalı.
  - **16b:** Üst çubuğa `ProductSearchBox` (`Web.Ui/Search`) konur. Lokasyon seçici aynı tarayıcı anahtarını kullanır (`LocationPreference`, `otomasyon.lokasyon`). Kamera düğmesi `GET /api/search/resolve` ve `GET /api/bins/resolve` uçlarını kullanır. Mobil alt çubuktaki "Ara" `/urun-ara`'ya gider.
  - **17:** Stok değişince açık Ürün Ara ve Raf Sorgula ekranları güncellenmeli.
