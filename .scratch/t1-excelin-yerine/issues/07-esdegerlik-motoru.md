# 07 – Eşdeğerlik motoru ve tabloları

Status: needs-triage
Blocked by: 05, 06

## Kapsam

- Tam kodun kategoriye göre ana kod + önek + soneklere ayrıştırılması. Sözlük kaydı bir kategori düğümüne bağlıdır (alt kategorilerde geçerli, daha özel tanım geneli ezer); konum ve marka da hesaba katılır; en uzun eşleşme alınır; `G#` gibi basit kalıplar desteklenir.
- Ana kod eşleri ve kuralları: 68xx=618xx ve 69xx=619xx (kural); 3206=5206 (elle); UC205≈YAR205-2F ve UCP205≈SY25TF (koşullu); HR, 4T- gibi marka önekleri nötr. ORS 211≠6211 ve 62/22≠6222 asla otomatik eşlenmez.
- Eşdeğerlik: kanonik ana kod + sıralı belirleyici sınıflar; koşullu sınıf ilişkileri; kart istisnaları (eşdeğer / değil / koşullu); ek mantığı olmayan ürünler için Eşdeğer Grupları.
- Tanımsız Ekler kuyruğu: ek, kaç kartta geçtiği, tek tıkla sözlüğe ekleme.
- Tablolardan biri değişince etkilenen kartların eşdeğerliği arka planda yeniden hesaplanır.
- İlk sözlük kullanıcının ek kod listesinden yüklenir, şu düzeltmelerle: gres ekleri nötr; 2RSL, 2RZ, LLB, VV ayrı sınıf ve 2RS ile koşullu; S öneki konum + marka ile çözülür; G10/G20/G40/G100 nötr; lineer seri kodları (LM, MGN, HGH…) ana kodun parçası.
- Ekranlar: Ek Kod Sözlüğü, Sınıf İlişkileri, Ana Kod Eşleri, Kart İstisnaları, Eşdeğer Grupları, Tanımsız Ekler.

## Kabul ölçütleri (birim testleri, TDD)

- `SKF 6204-2RSH = FAG 6204-C-2HRS = NSK 6204DDU = NTN 6204LLU = ORS 6204 2RS`
- `6204 ZZ C3 ≠ 6204 ZZ`; `ORS 6004 ZZ G100 C3 = 6004 ZZ C3`
- `6806 = 61806`; `62/22 ≠ 6222`; `ORS 211 ≠ 6211`
- `6004 2RSL` ile `6004 2RS` koşullu eşdeğer
- "B" eki kayış kategorisinde profil, eğik bilyalı rulmanda 40° temas açısı olarak ayrıştırılır
- Sözlüğe yeni bir sınıf eklenince ilgili kartın eşdeğerliği ve araması güncellenir

## Bağlam

ADR 0002 · GLOSSARY: Ek Kod, Ek Kod Sözlüğü, Eşdeğerlik Sınıfı, Belirleyici Ek, Nötr Ek, Tanımsız Ek, Ana Kod Eşi, Eşdeğer, Koşullu Eşdeğer, Eşdeğer Grubu

Kaynak dosyalar kullanıcıda: `ek-kodlar-SuffixListesi.xlsx` (146 ek, grup ve eşdeğerlik sınıfıyla) ve `Rulman_Kod_Esdegerlik_Tablosu.xlsx` (kurallar ve örnekler). Repoya alınmadı; bu iş başlarken istenir.

## Comments

**2026-12-02 — son incelemeden devralınanlar (05 sonrası).** (1) Kart kaydetme kuralları şu an `ProductEndpoints` içinde özel kod; bu iş başlamadan önce iç bir `ProductWriter`/`CategoryWriter` servisine çıkarılmalı ki eşdeğerlik anahtarı her kart kaydında tek yerde hesaplansın ve arama (08) için olay tek yerden çıksın. Endpoint dışında açılan bir kategorinin sayaç satırı olmazsa iç kod üretimi 500 verir; yazıcı servis bunu da kapsamalı. (2) 05'te kartın Ana Kodu elle seçiliyor ve tam kodla tutarlılığı denetlenmiyor; ADR 0002 ana kodun tam koddan ayrıştırılmasını söylüyor. Bu işte karar: `BaseCodeId` ayrıştırmadan türetilir, elle seçim işaretli bir istisna olarak kalır mı? (3) Kanonik kod şu an (firma, kategori) bazında benzersiz; "6204" iki kategoride olabilir. Sözlük kategori ağacında yukarı doğru çözülecekse benzersizliğin firma ya da kök kategori bazında olup olmayacağı bu işte karara bağlanır.

**2026-12-03 — 06'dan devralınanlar.** B≈BX ve SPB≈XPB eş profil çiftleri yalnızca veri olarak var (hep Koşullu, `BeltProfileEquivalences`); eşdeğerlik hesabına katılan bir davranış yok. Kayış seçenek ekleri (PU, PVC, PAZ, açık uç için L) tam kodun parçası olarak kalır; bunları ek sözlüğü yorumlar. `ProductWriter`/`CategoryWriter` çıkarımı bu işin ilk adımı; `BaseCodeCanonicalizer` da buna taşınır.

**2026-12-04 — uygulandı (motor, tablolar, API, altı ekran).** Sahip kararları S1–S16 uygulandı; tohum satırlarının hangi karardan geldiği `Equivalence/Defaults/affixes.csv` ve `relations.csv` içindeki Not sütununda yazılı. Kararlar: Yazma kuralları üç iç yazıcıda (`ProductWriter`, `BaseCodeWriter`, `CategoryWriter`); uçlar yalnızca eşler. Sayacı olmayan kategoride ilk iç koddan önce sayaç satırı tek atomik `INSERT … WHERE NOT EXISTS` ile açılır. Ayrıştırma saf (`DesignationParser`, `AffixSegmenter`, `BaseCodeReader`, `BaseCodeResolver`, `EquivalenceKeyBuilder`, `ConditionalKeys`) ve kültürden bağımsız. Bölümleme en uzun eşleşmeyi, eşitlikte en az jetonu seçer; aynı uzunlukta farklı sınıf kümesi veren iki bölümleme Belirsiz sayılır. Bitişik yazımda delik sınırı uygulanır: 622/623/630 ailesi ≤ 12, 160 ≤ 40. Anahtar biçimi `kanonik-ana-kod|SINIF+SINIF`; sınıflar ordinal sıralı, Belirleyici sınıf yoksa sondaki `|` kalır (`6305|`). Ana kod kartta yazıldığı gibi tutulur; anahtar Tam eş ya da kuralla çözülür (zincir yok, derin kategorideki eş üsttekini ezer). Kartın ana kodu tam koddan türetilir; yoksa kartla aynı kayıtta açılır (S3 (a)); yarışta tekil indeks hatası kazananın kimliğiyle yeniden denenir. Seçilen ana kod türetilenle uyuşmazsa 400 (`baseCodeId`). Kod okunamaz ve ana kod elle seçilmişse kart Elle işaretlenir. Her karta kök kategori (`EquivalenceRootCategoryId`) yazılır; eşleşme yalnızca aynı kök altında aranır. Kanonik ana kod benzersizliği (firma, kategori) bazında kaldı (2026-12-02 notunun 3. sorusu). Sürüm damgalı yeniden hesaplama çalışır. `EquivalenceState.Version` anahtarı değiştiren her yazımla aynı işlemde artar: sözlük, Tam eş, kural, kategori üst/mod değişimi, kayış profili. Değişikliğin kapsamı dışında kalan güncel kartlar aynı işlemde yeni sürüme taşınır. `EquivalenceRecomputeService` geri kalanları 500'lük gruplarla, uyandırılınca, dakikada bir ve açılışta işler; kuyruk tablosu yoktur. 50.001 kart varsayılan sözlükle LocalDB'de yaklaşık 12 saniyede yeniden hesaplandı. Sınıf ilişkisi, Koşullu eş, kart istisnası ve grup anahtarı değiştirmez; sorgu anında okunur. Sözlük anlık görüntüsü bellekte ve sürüme bağlıdır; kategori, marka ya da kayış profili değişen bir kayıt (`EquivalenceSourceInterceptor`) bu görüntüyü düşürür. Varsayılan sözlük CSV olarak repoda gömülü; yükleme elle ve kategori eşlemesiyle yapılır, idempotenttir, eksik marka ve eşlenmemiş grup `Skipped` ile döner. Sınıf ilişkisinin sıra kısıtı ikili harmanlamayla karşılaştırır (kod ordinal sıralar). İzinler S7'ye göre ayarlandı: üç anahtar da Şube Sorumlusu'na verildi, Eşdeğerler paneli `Catalog.Products.View` ile görülür.

Bilinen yan etki: yeniden hesaplama ve kapsam dışı taşıma kartın `RowVersion`'ını değiştirir. Hesaplama sırasında açık olan kart düzenleme penceresi kaydederken 409 alabilir; kabul edildi. Marka adı değişince sürüm artmaz; marka adı tam koddan atıldığı için eski kartlar yeniden hesaplanana dek eski anahtarla kalır. Yüklenmeyenler: inç konik seriler (LM, L, M, HM), iğneli `K` serisi, FAG `-E` (eğik bilyalı) ve `BW` (`7206BW` = B + W(NSK) okunur). Kayışta `BeltProfileEquivalences` hâlâ anahtara katılmaz. `ProductWriter.CreateManyAsync` yazılmadı (13'ün işi).
