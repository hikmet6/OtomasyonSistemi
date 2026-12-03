# 06 – Kayış profilleri

Status: needs-triage
Blocked by: 05

## Kapsam

- Kayış Profilleri tablosu: profil, tür (klasik / dar / triger / poly-V), yapı (düz / dişli), üst genişlik, yükseklik, varsayılan uzunluk tipi (klasik: Li, dar SP: Lw), Li↔Lw↔La farkları, eş profil (B≈BX, SPB≈XPB koşullu).
- Ana kod: V kayışta profil + uzunluk + uzunluk tipi; trigerde profil + uzunluk + genişlik; poly-V'de kanal sayısı + profil + uzunluk.
- Ayrıştırılacak yazımlar: `SPC 5300 Lw`, `SPC5300`, `B 1350 Li`, `BX 1350`, `17x1350`, `6PK1200`, `1200-8M-30`.
- Uzunluk tipi yazılmazsa profilin varsayılan tipi kullanılır; diğer tiplere tablodaki farklarla çevrilir.
- Kullanıcının ek kod listesindeki kayış satırları (A, B, SPZ, HTD, 8M…) bu tabloya taşınır; malzeme (PU, PVC) ve açık uç (L) kayış eki olarak kalır.
- İnç gösterimi (B53) alternatif kod olarak girilir.

## Kabul ölçütleri

- `SPC 5300 Lw` ile `SPC5300` aynı ana kodu verir.
- `17x1350` araması `B 1350 Li` (düz) ve `BX 1350 Li` (dişli) kartlarını getirir.
- Farklı uzunluk tipiyle yazılmış aynı kayış, tablodaki farka göre aynı ana koda çevrilir.
- Profil tablosu Excel'le içe ve dışa aktarılabilir.

## Bağlam

ADR 0002 · GLOSSARY: Kayış Profili, Uzunluk Tipi

## Comments

**2026-12-03 — uygulandı (API + Kayış Profilleri, Kategoriler ve Ana Kodlar ekranları).** Sahip kararları (S1–S6 önerildiği gibi): standart yükleme listesi A, B, C, Z, SPZ, SPA, SPB, SPC, XPZ, XPA, XPB, XPC, AX, BX, CX; triger 3M, 5M, 8M, 14M, T5, T10, AT5, AT10, GT2 (HTD öneki yok sayılır); poly-V PJ, PK, PL; kategoriler V Kayış `VKY`, Triger Kayış `TRG`, Poly-V Kayış `PLV` (Kayış kod şeması; tohumlanmadı, ekrandan açılır). Sahibin vurgusu ölçü araması: `17x1350`, `17X1350`, `17*1350`, `17×1350`, `17 x 1350` ana kod listesinde ve Ürün Kartları `q` aramasında aynı sonucu (B ve BX 1350 Li) getirir, entegrasyon testiyle gösterildi; eşlik tablosu yalnızca veri.

Kararlar: Kategoriye `CodeScheme` (Standart = 0, Kayış = 1) eklendi; kalıtılmaz, yeni alt kategori ekranda üstünün şemasını alır, ana kodu olan kategoride değişmez (400). Kayış ölçüleri `BaseCodeValue` şablonuna değil ayrı `BeltSpec` tablosuna yazılır (ana kodla 1:1, silme zinciri; `(ProfileId, ReferenceLengthMm)` indeksi); kayış ana kodu özellik değeri almaz (400). Çözümleme (`BeltCodeParser`, `BeltLength`, `BeltCodeFormatter`) saf, ham metin üzerinde, invariant büyük harfle (`Lİ`/`lı` → `LI`); profil en uzun koddan eşlenir; ayraç profil ya da sayının içine düşerse eşleşme sayılmaz. Ld ve Lp, Lw okunur. Triger yazımı uzunluk-profil-genişlik (`1200-8M-30`, `12008M30`) ya da ayraçlı profil-uzunluk-genişlik (`8M-1200-30`, `T5 1000 25`). Uzunluk aralığı V kayışta 250–30000, triger ve poly-V'de 50–30000 (küçük triger kayışları için, brifin tek aralığından sapma); tip yazılmamış V kayışta 250'nin altı inç gösterimi (`B53`, `B120`) sayılır, 400 "Alternatif Kod (İnç gösterimi) olarak girin". Triger ve poly-V profilinde varsayılan tip ve fark yoktur (S3: triger adım boyu, poly-V Lw sayılır, çevrilmez); V profilinde yapı ve varsayılan tip zorunlu. Ölçü sorgusu (`G x U`, `x`/`X`/`*`/`×`, virgül ya da nokta ondalık) ana kod değildir; aramada metin eşleşmesinin yerine geçer (yazımı ne olursa olsun aynı sonuç; uzunluğu 250'nin altındaki `20x42` gibi metinler ölçü sorgusu sayılmaz, normal metin aramasına düşer). Kayış kodu araması (`SPC 5244 Li`) mevcut metin eşleşmesine eklenir. Üst genişliği aynı olan profiller birlikte gelir: standart listede C ve SPC ikisi de 22 mm, `22x5300` ikisini de getirir (uzunluk her profilin kendi varsayılan tipinde karşılaştırılır). Profil kodu `CodeNormalizer` ile kanonikleşir, `(CompanyId, CanonicalCode)` benzersiz; kod en fazla 10 harf/rakam, en az bir harf, Li/Lw/Ld/Lp/La/HTD olamaz. Kullanılan profilin kodu, türü, varsayılan tipi ve farkları değişmez, silinemez (pasife alınır); pasif profil yeni ana kodda reddedilir, var olan ana kodunda kalır, aramada okunur. Profilde `rowversion` (eski sürümle kayıt 409). "Standart profilleri yükle" idempotent; ISO üst genişlik/yükseklik yalnızca V profillerine yazıldı, triger ve poly-V boyutları boş (profile değil kayışa bağlı); Li↔Lw↔La farkları boş, sahip ekrandan girer. Eşlik çifti sırasız tek satır (SQL Server uniqueidentifier sırasıyla, kontrol kısıtı), standart yükleme B≈BX ve SPB≈XPB ekler; her zaman Koşullu sayıldığı için tür sütunu yok. `BeltProfile` `IAuditable`; `BeltSpec` ve `BeltProfileEquivalence` alt/bağ tablosu olarak `BaseCodeValue` gibi istisna. Yarım milimetrelik farkla çeviri iki yönde ayrı yuvarlanır (Lw−Li 40,5 ile `B 1390 Lw` → B1350LI, gösterilen Lw 1391). Yeni izin anahtarı yok (görme `Catalog.Products.View`, profil yönetimi `Catalog.Definitions.Manage`, kayış ana kodu `Catalog.Products.Manage`). Kanonik benzersizlik (firma, kategori) bazında kaldı.

07'ye: `ProductWriter`/`CategoryWriter` çıkarımı yapılmadı (07'nin ilk adımı); ana kod kuralı `BaseCodeCanonicalizer.ResolveAsync` içinde tek çağrı. `BeltCodeParser` kartın tam kodundan ana kodu türetmeye hazır; eş profil tablosu (`BeltProfileEquivalences`) eşdeğerlik hesabına katılmadı. `Product.NormalizedDesignation` değişmedi. 08'e: `BeltCodeParser` (`LengthTypeExplicit` ve `BeltSizeQuery` ayrımı), `BeltLength.AllTypes`, `BeltProfileSource` (profil tablosunu `BeltProfileInfo` listesi olarak okur, önbellek yok), `BeltSearch` ve `(ProfileId, ReferenceLengthMm)` indeksi hazır; katmanlı/yazdıkça arama, varsayılan tip önce sıralaması, filtre çipleri 08'de. 13'e: profil Excel şablonunun doğal anahtarı `Code` (kanonik `CanonicalCode`), sütunlar düz; Excel kabul ölçütü ("Profil tablosu Excel'le içe ve dışa aktarılabilir") 13'e taşındı.
