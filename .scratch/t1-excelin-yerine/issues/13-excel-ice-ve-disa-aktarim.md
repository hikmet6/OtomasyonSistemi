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
