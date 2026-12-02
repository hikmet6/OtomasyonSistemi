# 05 – Katalog çekirdeği

Status: needs-triage
Blocked by: 02

## Kapsam

- Kategori ağacı: kod öneki, özellik şablonu (hangi özellikler tutulur, hangileri ana kodu oluşturur, hangileri aranır), muhafaza takibi, hedef ay (varsayılan 3), eşdeğerlik modu (otomatik / elle).
- Marka; Birim ve ürün birimi katsayısı.
- Ana Kod: kanonik kod, kategori, özellik değerleri (sayısal değerler aranabilir).
- Stok Kartı: iç kod üretimi (`RLM-000123`), marka, tam kod, normalize tam kod, ad, takip tipi (yok / lot / seri), tercih edilen tedarikçi, opsiyonel liste fiyatı (dövizli), not, opsiyonel fotoğraf (sunucu diskinde), aktif/pasif; birden çok barkod ve alternatif kod.
- Lokasyon bazlı min/maks.
- Ekranlar: Ürün Kartları, Ana Kodlar, Kategoriler & Özellik Şablonları, Markalar, Birimler.

## Kabul ölçütleri

- İç kod kategori önekiyle ve çakışmasız üretilir (eşzamanlı iki kayıtta bile).
- Pasif kart aramada görünür, yeni girişe kapalıdır.
- Aynı barkod iki karta verilemez.
- Normalize: büyük harf kültürden bağımsızdır (Türkçe kültürde `i` → `I`, `İ` değil); boşluk, `-` ve `.` silinir; iki rakam arasındaki `/` ve inç kesri korunur (`62/22` ≠ `6222`).
- Liste fiyatı yalnızca satış fiyatı görme iznine (`Inventory.Price.View`) sahip olana görünür; izin bu işle kataloğa eklenir (02'den devralındı).
- Bir modül izin tanımlarken o iznin varsayılan olarak hangi başlangıç rollerine verileceğini de belirtebilir; katalog senkronu yeni izni yalnızca ilk eklendiğinde bu rollere verir (02'den devralındı).

## Bağlam

GLOSSARY: Stok Kartı, Ana Kod, Tam Kod, İç Kod, Marka

**2026-12-01 — uygulandı (API + Ürün Kartları, Ana Kodlar, Kategoriler & Özellik Şablonları, Markalar, Birimler ekranları).** Catalog (`catalog` şeması), her kayıtta `CompanyId`. Normalize (`CodeNormalizer`, saf, birim testli): invariant büyük harf, `İ` ve `ı` de `I` olur; boşluk, `-`, `.` silinir; yalnızca iki rakam arasındaki `/` (62/22, 3/8) ve `"` korunur, diğer `/` silinir (`6004-ZZ/C3` → `6004ZZC3`); `1-1/4` → `11/4` (karışık sayı ayrımı yapılmaz). İç kod: kategori öneki (2-6 harf/rakam, invariant büyük harf) + 6 hane; sayaç `CategoryCounters` tablosunda kategori başına satır, tek atomik `UPDATE ... OUTPUT`; 16 eşzamanlı oluşturma LocalDB testiyle çakışmasız. Başarısız kayıt numarayı boşta bırakabilir. Önek kategoride kart varken değişmez. Kategori: ağaç (döngü reddedilir), hedef ay 1-120 (varsayılan 3), muhafaza takibi, eşdeğerlik modu yalnızca ayar; özellik şablonu kategoriyle birlikte tek PUT'ta tamamen değiştirilir (kimlikli satır korunur); değeri girilmiş özellik çıkarılamaz ya da tipi değişmez. Ana Kod: kategori başına kanonik kod tekil; ana koda dahil özellikler için değer zorunlu tutulmadı (karar); sayısal değerler `(AttributeId, NumberValue)` indeksli, `GET /api/base-codes?attributeId&min&max` ile aralık sorgusu. Stok Kartı: kategori ana koddan gelir (ikisi çelişirse 400), blank ad tam kod olur, pasif markaya yeni atama reddedilir; barkod tekil (benzersiz indeks + yarış testi, büyük/küçük harf duyarsız); alternatif kodlar türlü (OEM/Eski/Tedarikçi/İnç/Diğer) ve normalize; ek birimler katsayılı; lokasyon min/maks `IBranchDirectory` ile doğrulanır; tercih edilen tedarikçi için `Parties.Contracts`'a `IPartyDirectory` eklendi, cari tedarikçi işaretli olmalı. Liste fiyatı + döviz (TRY/USD/EUR): `Inventory.Price.View` yoksa yanıtta `null`, yazarken de yok sayılır (kayıtlı fiyat korunur). İzinler: Products.View tüm başlangıç rollerine, Price.View Şube Sorumlusu ve Satış'a, Products.Manage ve Definitions.Manage yalnızca Yönetici'ye (denetleyici notu bunları belirtmediği için varsayım). `Catalog.Contracts.IProductCatalog` (bul, aktif mi, birim katsayısı); arama uçları pasif kartları `isActive` ile döndürür. Ekranlarda tedarikçi seçici ilk 500 cariden, lokasyon seçici `GET /api/branches`'ten dolar. Fotoğraf bu görevde yok; alanı bile açılmadı, 16b sonrasına bırakıldı. Eşdeğerlik, ek kod ayrıştırma ve kayış profilleri yok (06/07).

**2026-12-02 — düzeltme turu.** Stok kartında `rowversion` eşzamanlılık belirteci var: güncelleme isteği kartı açtığınız sürümü (`RowVersion`) taşır, kart bu arada değiştiyse (çocuk listeler dahil) 409 ve "Kart siz düzenlerken başka biri tarafından değiştirildi; yeniden açın." döner (sürüm gönderilmezse denetim yapılmaz). Tercih edilen tedarikçi seçicisi artık cari arama ucundan (en az 3 karakter) beslenen bir otomatik tamamlama; yalnızca aktif tedarikçiler seçilir, `IPartyDirectory` yalnızca `PartyReference` (kimlik, kod, ad, tedarikçi mi, aktif mi) döndürür. Benzersiz indeks ihlali yalnızca bilinen indeksler için (barkod, iç kod) doğrulama hatasına çevrilir, diğerleri yeniden fırlatılır; sayı alanları tr-TR kültürüyle (125,50); formlar doğrulamayı kaydet'e basılınca gösterir.

**2026-12-02 — S2: Türkçe harfe duyarsız ad araması ve ad tekilliği.** Veritabanı collation'ı değiştirilmedi. `Product.Name`, `Brand.Name`, `Unit.Name` ve `Category.Name` yanına aynı uzunlukta, indeksli `NameSearchKey` eklendi; ad her atandığında `SearchText.Fold` ile dolar (SharedKernel, birim testli: boşluk sadeleşir, i/İ/ı/I → `I`, aksanlar düşer, invariant büyük harf). Stok kartı aramasında ad katlanmış anahtarla eşleşir (kod araması `CodeNormalizer` yolunda, değişmedi); `GET /api/brands`, `/api/units` ve `/api/categories` uçlarına isteğe bağlı `q` eklendi ("timken" "TIMKEN" markasını, "cag" "ÇAĞ ..." adını bulur). Marka ve birim adı tekilliği `(CompanyId, NameSearchKey)` benzersiz indeksine taşındı (`IX_Brands_CompanyId_NameSearchKey`, `IX_Units_CompanyId_NameSearchKey`; ihlal yine "Bu adla bir marka/birim zaten var." 400'ü): "TİMKEN" ile "Timken" aynı markadır. Kategori adında bugün de tekil indeks yoktu, eklenmedi (farklı dallarda aynı ad olabilir). Var olan satırların anahtarı migration'da boş kalır, modülün açılış başlatıcısı C# ile doldurur (`SearchKeyBackfill`, düz UPDATE); benzersiz indeksler boş anahtarı dışarıda bırakır (`[NameSearchKey] <> N''`). Eski iki marka/birim aynı anahtara katlanıyorsa açılış durmaz: ikincisi uyarıyla loglanır, anahtarı boş kalır ve yeniden adlandırılınca dolar.
