# Araştırma 07: Ek kod çelişkileri ve Rulman alt kategorileri

Tarih: 2026-12-04. Kapsam: iki Excel dosyasının (ek kod listesi ve eşdeğerlik tablosu) birbiriyle çelişen noktalarının üretici kataloglarına göre çözümü. Yalnızca araştırma; kod değişmedi.

Okuma notu: "Liste" = `ek-kodlar-SuffixListesi.xlsx`, "Tablo" = `Rulman_Kod_Esdegerlik_Tablosu.xlsx`. Kaynak olarak yalnızca üretici katalogları ve üreticinin kendi sayfaları kullanıldı. Satıcı sitelerinden (RS, Misumi, Zoro vb.) gelen bilgi sadece "piyasada böyle yazılıyor" kanıtı olarak ve açıkça işaretlenerek anılır. Ulaşılamayan veya doğrulanamayan her şey ilgili yerde "DOĞRULANAMADI" diye yazıldı.

## Kısa sonuç (bir bakışta)

| # | Konu | Sonuç |
|---|---|---|
| 1 | Paslanmaz önek | SKF = `W`, FAG/INA (Schaeffler) = `S`. Tablo haklı, liste "S (SKF)" yazarak yanılmış. |
| 2 | `H` | NTN paslanmaz için `H` KULLANMIYOR (bulunamadı). `H` adaptör burcu serisidir. Listedeki satır yanlış, yüklenmemeli. |
| 3 | `VV` / `LL` | `VV` NSK'dır, Nachi değil. `LL` Koyo'nun eki değildir; `LLU`/`LLB` NTN'indir. Koyo: `2RS`, `2RU`, `2RD`, `2RK`. |
| 4 | FAG `-C` | İki ayrı anlam, ama seriden ayırt edilir: 60/62/63 sabit bilyalıda "Generation C" tasarımı; B70/B72 gibi hassas eğik bilyalıda 15° temas açısı. |
| 5 | FAG `2BRS` | TEMASSIZ (labirent). Temaslı olan `2HRS` (Gen C) ve eski `2RSR`. Liste "temaslı" demekle yanılmış, tablo doğru. |
| 6 | Alt kategori ağacı | 8 çekirdek tür + yataklı rulman; aksesuarlar, lineer ve rot başı ayrı. Aşağıda tam liste. |
| 7 | 32xx/33xx ↔ 52xx/53xx | Aynı ölçü (30x62x23,8), ama aynı iç yapı değil. "Aynı rulman" demek fazla güçlü; Koşullu daha güvenli. |

---

## 1. Paslanmaz önek: `S` mi `W` mi?

**Liste:** `W` = Paslanmaz, `S` = "Paslanmaz (SKF)", `SS` = Tam paslanmaz, `H` = "Paslanmaz (NTN)".
**Tablo:** Paslanmaz çelik satırı: SKF `W (W 6204)`, FAG `S (S6204)`, diğer markalar `—`. Not: "Önekle yazılır".

**Üreticiler ne diyor:**

- **SKF = `W` öneki.** SKF paslanmaz sabit bilyalı rulman kataloğu: "the prefix "W" has been implemented to indicate that the material is stainless steel" (örnekler `W 6204-2RS1/VP311`, `W 618/1`). SKF'nin inç serisinde `WBB1` öneki geçer. SKF'de paslanmaz için `S` öneki yoktur. Kaynak: [SKF paslanmaz rulman broşürü (PDF)](https://cdn.skfmediahub.skf.com/api/public/094cc500316fc14e/pdf_preview_medium/094cc500316fc14e_pdf_preview_medium.pdf).
- **FAG / INA (Schaeffler) = `S` öneki.** Schaeffler korozyona dayanıklı ürünler yayını (TPI 64): "The bearing rings, cages and rolling elements are made from corrosion-resistant steel and have the prefix S"; tabloda `S` = "Corrosion-resistant steel", standart; örnekler `S6004-2RS`, `S6204-2RS`, `S62..-2Z`. Kaynak: [Schaeffler TPI 64, Corrosion-resistant products](https://www.schaeffler.com/remotemedien/media/_shared_media/08_media_library/01_publications/schaeffler_2/tpi/downloads_8/tpi_64_de_en.pdf). Not: bu yayında standart keçe `2RS`; satıcı listelerinde `S6204-2RSR-HLC` / `-FD` gibi yazımlar da görülür (satıcı bilgisi, üretici belgesinde doğrulanmadı).
- **Diğer markalar:**
  - NTN: mikro rulmanlarda `F` öneki = martensitik paslanmaz (AISI 440C eşdeğeri); Sentinel serisi yataklı ünitelerde `S` = paslanmaz (`S UC PA 208`); paslanmaz kapak `Z1/ZZ1`. Kaynak: [NTN Numbering System Quick Reference Guide](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf). NTN'nin standart (6204 gibi) paslanmaz rulman kodu bu belgede YOK, DOĞRULANAMADI.
  - Koyo (JTEKT): malzeme kodu `ST` = paslanmaz; ek olarak gösterilir, önek olarak değil. Kaynak: [JTEKT bearing number sayfası](https://www.jtekt.co.jp/products/bearing/en/support/bearing-knowledge/6-3000.html).
  - Timken: `H` = paslanmaz rulman, ek (sonek) olarak. Kaynak: [Timken Deep Groove Ball Bearing Catalog](https://timken.com/wp-content/uploads/2022/05/Deep-Groove-Ball-Bearing-Catalog_10857.pdf) (şemada "Common Suffixes: H - stainless steel bearing"). Bu, listedeki "H = paslanmaz" karışıklığının büyük olasılıkla kaynağı (Madde 2).
  - NSK: paslanmaz hattı "ES1" adıyla satılıyor ([NSK ES1 sayfası](https://www.nsk.com/am-en/products/bearings/ball-bearings/deep-groove-ball-bearings/es1-stainless-steel-deep-groove-ball-bearings/)); sayfada kod yazımı verilmiyor. DOĞRULANAMADI.
  - Nachi: paslanmaz kod yazımı bulunamadı. DOĞRULANAMADI.
  - `SS6204-2RS` gibi `SS` öneki piyasada yaygın ama RS PRO, KSM gibi satıcı/marka yazımı; bir rulman üreticisinin standardı olarak doğrulanamadı.

**Öneri (sisteme nasıl yüklensin):**

| Jeton | Konum | Marka | Kategori | Sınıf | Etki |
|---|---|---|---|---|---|
| `W` | Önek | SKF | Sabit Bilyalı (ve alt ağaç) | `INOX` | Belirleyici |
| `S` | Önek | FAG (ve INA) | Sabit Bilyalı | `INOX` | Belirleyici |
| `SS` | Önek | markasız | Sabit Bilyalı | `INOX` | Belirleyici (piyasa yazımı, isteğe bağlı) |

Not: `W` ayrıca NSK'da çelik kafes SONEKİ (Nötr) ve SKF'de `W33`/`W64` gibi sonek parçalarında geçer; sistem Önek/Sonek ayrımını zaten yapıyor, çakışma çıkmaz. SKF `W` önekini markasız yüklemeyin; marka kapsamı "W" yi yanlış markada paslanmaz saymaktan korur. Marka bilinmiyorsa (ORS kodu `W 6204` yazıyorsa) kart Belirsiz olur ve sahip karar verir, bu iyi bir davranış.

---

## 2. `H`: NTN paslanmaz mı, adaptör burcu mu?

**Liste:** `H` = "Paslanmaz (NTN)". **"Ana Kod ve Seriler" sayfası:** `H, HE, HA` = tespit (adaptör) burcu, örnek `H 310`.

**Üreticiler ne diyor:**

- **NTN'de paslanmaz için `H` yok.** NTN'nin numaralandırma rehberinde paslanmaz göstergeleri: `F` (mikro rulman, 440C), `Z1/ZZ1` (paslanmaz kapak), Sentinel `S`. `H` ise inç konik makaralıda seri harfi ("H: Heavy", `HH`, `HM`, `LM` ile aynı grup). Kaynak: [NTN Quick Reference Guide](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf). NTN'nin standart rulman kataloğunda paslanmaz `H` aradım ve bulamadım (DOĞRULANAMADI sayılmaz; "yok" denemez, ama kanıt yok).
- **`H` adaptör burcu serisidir.** SKF `H 208` = metrik delikli adaptör burcu, `KM 8` somun ve `MB 8` pul ile birlikte verilir; `HE 208` inç delikli. Kaynak: [SKF H 208](https://www.skf.com/us/products/rolling-bearings/accessories/adapter-sleeves/productid-H%20208), [SKF HE 208](https://www.skf.com/group/products/rolling-bearings/accessories/adapter-sleeves/productid-HE%20208). Çekme burcu `AH` farklı bir üründür: [SKF AH 2309](https://www.skf.com/us/products/rolling-bearings/accessories/withdrawal-sleeves/productid-AH%202309).
- **`H` önek/sonek olarak başka anlamlar taşır:** Timken'de sonek, paslanmaz (yukarıda); JTEKT/Koyo'da malzeme kodu "E, F, H, Y: case-carburizing steels" (sonek, sementasyon çeliği); NTN inç konikte seri harfi. Yani "H" tek başına bir rulman koduna güvenle önek olarak eklenebilecek bir jeton değil.

**Öneri:** `H` paslanmaz olarak YÜKLENMESİN. `H`, `HE`, `HA` "Rulman Aksesuarları > Adaptör Burcu" kategorisinde Seri öneki olarak (S5 kararı ile uyumlu). Paslanmaz NTN için kod, sahip elindeki gerçek bir NTN paslanmaz kart/etiket gösterene kadar boş kalsın.

---

## 3. `VV` hangi marka? Çift kauçuk keçe (temaslı / temassız) kodları ve Koyo `LL`

**Liste:** `VV` = "Çift mühür (Nachi)", `LL` = "Çift mühür (Koyo)", ikisi de `MUHUR-2`. **Tablo:** `VV` NSK sütununda (temassız satırı); Koyo çift kauçuk keçe `-2RS`, Koyo temassız `-2RU`; Nachi çift keçe `-2NSE`.

**Üreticiler ne diyor:**

- **`VV` NSK'dır ve temassızdır.** NSK: "VV (rubber seal) and ZZ (steel-plate shield) designations are non-contact while DDU and DDW seals make contact". Kaynak: [NSK Deep Groove Ball Bearings](https://www.nsk.com/tools-resources/abc-bearings/deep-groove-ball-bearings/). NTN'nin marka karşılık tablosu da NSK `VV` = NTN `LLB` = SKF/FAG/Timken `2RZ` (temassız çift keçe) ve NSK `DDU` = NTN `LLU` = SKF `2RS1` = Timken `2RS` (temaslı) diyor. Kaynak: [NTN Quick Reference Guide, Prefix & Suffix Interchange](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf). Nachi'nin kendi katalog sayfasında `VV` yok.
- **Nachi** kodları: `NSE` / `2NSE` temaslı, `NKE` / `2NKE` temassız, `ZE` / `ZZE` metal kapak (örn. `6204-2NSE9`, `6204NKE9`, `6204ZZE`). Kaynak: [Nachi deep groove ball bearings kataloğu (PDF)](https://www.nachi-fujikoshi.co.jp/dcms_media/other/B3402E-2.pdf).
- **Koyo `LL` yok.** JTEKT/Koyo: temaslı `RS/2RS`, `RK/2RK`, `U/UU`; "extremely light contact" `RD/2RD`; temassız `RU/2RU`, `ZU/2ZU`; metal kapak `Z/ZZ`, çıkarılabilir `ZX/ZZX`. Kaynak: [JTEKT bearing number sayfası](https://www.jtekt.co.jp/products/bearing/en/support/bearing-knowledge/6-3000.html). `LL` harfleri NTN'in (`LLU`, `LLB`, `LLH`); listedeki "LL (Koyo)" satırı yanlış, tablo (Koyo `-2RS`) doğru.
- **SKF `2RSL` ile `2RZ`:** SKF yazısına göre `RSL` (düşük sürtünmeli) eski `RZ`nin yerine geçti; dış çapı 25 mm'ye kadar olanlarda temassız, 25-52 mm arası olanlarda hafif temaslı. Yani 6204 (dış çap 47) için `2RSL` aslında HAFİF TEMASLI. `RSH` (eski `RS1`) temaslı. Kaynak: [SKF Evolution makalesi, RSL ve RSH keçeler (PDF)](https://cdn.skfmediahub.skf.com/api/public/0901d1968033b166/pdf_preview_medium/0901d1968033b166_pdf_preview_medium.pdf).
- **NTN `LLH`** "light contact" (hafif temaslı), `LLB` temassız, `LLU` temaslı. Kaynak: [NTN Quick Reference Guide](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf) ve [NTN Shield and Seal Types (PDF)](https://www.ntn-snr.com/sites/default/files/2025-03/EN_NTN_Ball_bearings-Shield-and-Seal-types.pdf).

### Sabit bilyalı rulmanda keçe/kapak kodları (iki taraflı yazım)

| Marka | Temaslı kauçuk keçe | Hafif temaslı / düşük sürtünmeli | Temassız kauçuk keçe | Metal kapak | Kaynak |
|---|---|---|---|---|---|
| SKF | `2RSH` (eski `2RS1`) | `2RSL` (6204 için hafif temaslı) | `2RZ` (eski; `2RSL` yerini aldı) | `2Z` | [SKF Evolution](https://cdn.skfmediahub.skf.com/api/public/0901d1968033b166/pdf_preview_medium/0901d1968033b166_pdf_preview_medium.pdf), [NTN tablosu](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf) |
| FAG (Gen C) | `2HRS` (eski `2RSR`, `2ELS`) | - | `2BRS` (labirent) | `2Z` | [Schaeffler TPI 165](https://www.at.schaeffler.com/remotemedien/media/_shared_media/08_media_library/01_publications/schaeffler_2/tpi/downloads_8/tpi_165_de_de.pdf) |
| NSK | `DDU` (`DDW`) | - | `VV` | `ZZ` | [NSK](https://www.nsk.com/tools-resources/abc-bearings/deep-groove-ball-bearings/) |
| NTN | `LLU` | `LLH` | `LLB` | `ZZ` (paslanmaz `ZZ1`) | [NTN Quick Ref](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf) |
| Koyo (JTEKT) | `2RS`, `2RK`, `UU` | `2RD` (çok hafif temaslı) | `2RU`, `2ZU` | `ZZ` (çıkarılabilir `ZZX`) | [JTEKT](https://www.jtekt.co.jp/products/bearing/en/support/bearing-knowledge/6-3000.html) |
| Nachi | `2NSE` | - | `2NKE` | `ZZE` | [Nachi katalog (PDF)](https://www.nachi-fujikoshi.co.jp/dcms_media/other/B3402E-2.pdf) |
| Timken | `2RS` | - | `2RZ` | `ZZ` | [Timken kataloğu](https://timken.com/wp-content/uploads/2022/05/Deep-Groove-Ball-Bearing-Catalog_10857.pdf) |

Notlar: FAG için `2ZR`/`-C-2Z` (Tablo'daki `2ZR`) Schaeffler'in Gen C belgesinde `2Z` olarak geçer; `2ZR` yazımını bir üretici belgesinde doğrulayamadım. Nachi ve Koyo `2RS`/`2NSE` yazımlarını Tablo ile uyumlu buldum.

**Öneri (sisteme nasıl yüklensin):**

- `VV`: marka NSK, Sonek, `MUHUR-2-TEMASSIZ`, Belirleyici. Nachi için `VV` YÜKLENMESİN.
- `LL` (Koyo): listeden KALDIRILSIN. Koyo için `2RS` (`MUHUR-2`), `2RU`/`2ZU` (`MUHUR-2-TEMASSIZ`), `2RK` (`MUHUR-2`), `2RD` (aşağıdaki karar), eklensin.
- `LLU` (NTN) `MUHUR-2`; `LLB` (NTN) `MUHUR-2-TEMASSIZ`; `LLH` (NTN) hafif temaslı (karar).
- Nachi: `2NSE`, `NSE` `MUHUR-2/-1`; `2NKE`, `NKE` `MUHUR-2-TEMASSIZ/-1-TEMASSIZ`.
- SKF `2RZ` `MUHUR-2-TEMASSIZ`; `2RSL`: S2 kararı gereği `MUHUR-2-TEMASSIZ` (aşağıdaki karar maddesine bak).

---

## 4. FAG `-C`: Generation C mi, 15° temas açısı mı?

**Liste:** `C` = "Generation C tasarımı (FAG)" (Tasarım, sınıfsız). **Tablo:** "Açık" satırında FAG `(ek yok) / -C`; "Temas açısı 15°" satırında FAG `-C`, NSK/NTN/Koyo/Nachi `C`; açıklama: Gen C `-C` açık rulman demektir.

**Üreticiler ne diyor:**

- **Generation C:** Schaeffler TPI 165: "C: Rillenkugellager Generation C" (Änderungskennzeichen, yani iç yapı değişikliği işareti); "Generation C ist in den Reihen 60, 62 und 63 lieferbar" (yalnızca 60, 62, 63 serileri). Yani `6204-C-2HRS`, `6204-C-2Z`, `6204-C-2BRS`; yalnızca tek sıralı sabit bilyalı. Kaynak: [Schaeffler TPI 165 (Almanca PDF)](https://www.at.schaeffler.com/remotemedien/media/_shared_media/08_media_library/01_publications/schaeffler_2/tpi/downloads_8/tpi_165_de_de.pdf). Gen C'nin amacı düşük gürültü ve düşük sürtünme; ölçüler aynı, bu yüzden ticarette "aynı ebat 6204" sayılması makul (Tablo ve sahibin altın örnekleri böyle).
- **15° temas açısı (eğik bilyalı):** JTEKT/Koyo: eğik bilyalıda temas açısı kodları `C` = 15°, `A`/yok = 30°, `AC` = 25°, `B` = 40°. Kaynak: [JTEKT bearing number sayfası](https://www.jtekt.co.jp/products/bearing/en/support/bearing-knowledge/6-3000.html). FAG hassas (iş mili) eğik bilyalıda `B7206-C-T-P4S-UL` kodundaki `-C` = 15° (Schaeffler ürün sayfası bunu "contact angle α = 15°" olarak veriyor; ben sayfayı doğrudan açamadım, bilgi arama sonucu özetinden, bu yüzden "büyük olasılıkla doğru, üretici sayfasında teyit edilmeli"). Örnek ürün sayfası: [Schaeffler B7205-C-T-P4S-UL](https://medias-at.schaeffler.com/en/product//b7205-c-t-p4s-ul/p/362078). Standart tek sıralı `7206-C-TVP` (15°) için üretici belgesi bulamadım; `7206-B-XL-TVP` (40°) var ([Schaeffler 7206-B-XL-2RS-TVP](https://medias-at.schaeffler.com/en/product/rotary/waelz--und-gleitlager/kugellager/schraegkugellager/7206-b-xl-2rs-tvp/p/359346)). DOĞRULANAMADI: FAG standart `72xx-C`.
- **NTN'de de `C` iki yerde geçer:** sabit bilyalıda "Internal design: C: Capacity up bearings", eğik bilyalıda 15°. Kaynak: [NTN Quick Reference Guide](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf). Aynı harf, aynı marka, ama kategoriye göre anlam değişiyor.

**Koddan ayırt etme kuralı (basit):** Ana kodun başındaki seriye bakılır.
- Ana kod `60/62/63` (6004, 6204, 6308; Gen C'de 618/619 yok) → `-C` = Generation C, açık/kapaklı/keçeli aynı ürün, Nötr.
- Ana kod `B70/B72/B73` ya da `70/72/73` (7206, B7206, HCB7006) → `-C` = 15° temas açısı, Belirleyici (7206 B 40° ile ≠ 7206 C 15°).
- Yani kural "kategori + marka + konum" yeter; bu sistemin sözlük yapısına (kategori düğümü) birebir uyuyor.

**Öneri:**
- `C` (FAG), Sonek, kategori **Sabit Bilyalı**: Nötr (Gen C). Aynı jeton `C` (FAG), kategori **Eğik Bilyalı**: Belirleyici, sınıf `TEMAS-15`.
- `C` NSK/NTN/Koyo/Nachi eğik bilyalıda: `TEMAS-15` (Belirleyici). NTN sabit bilyalıda `C` ("capacity up") Nötr. Bu sayede `6204` ile `6204-C-2HRS` eşdeğer, `7206 B` ile `7206 C` ayrı olur.
- Sabit Bilyalı ve Eğik Bilyalı alt kategorileri ayrı olmadığı sürece `C` tek başına tehlikeli; alt kategori şart (S5 kararı ile zaten kuruluyor).

---

## 5. FAG `2BRS`: temaslı mı, temassız mı?

**Liste:** `2BRS` = "İki taraflı temaslı mühür (FAG)", `MUHUR-2`. **Tablo:** FAG `-C-2BRS` temassız satırında.

**Üretici kaynağı:** Schaeffler TPI 165 sonek tablosu (almanca): `2BRS` = "beidseitig berührungsfreie Dichtung (Labyrinthdichtung)", NBR (nitril kauçuk); `2HRS` = "beidseitig ... berührende Dichtung (Lippendichtung)", temaslı; `2RSR` = "beidseitig berührende Dichtung" temaslı (eski tip); `2Z` = "beidseitig berührungsfreie Deckscheibe (Spaltdichtung)", temassız metal kapak. Gen C'de standart keçe `2HRS` (temaslı) ve `2BRS` (temassız). Kaynak: [Schaeffler TPI 165](https://www.at.schaeffler.com/remotemedien/media/_shared_media/08_media_library/01_publications/schaeffler_2/tpi/downloads_8/tpi_165_de_de.pdf).

**Sonuç:** `2BRS` TEMASSIZ; liste yanlış, tablo doğru. FAG'da `2HRS` = SKF `2RSH` = NSK `DDU` = NTN `LLU` = Koyo `2RS` = Nachi `2NSE` (sınıf `MUHUR-2`); FAG `2BRS` = NSK `VV` = NTN `LLB` = SKF `2RZ` = Koyo `2RU` = Nachi `2NKE` (sınıf `MUHUR-2-TEMASSIZ`). Eski FAG `2RSR` (`6204-2RSR`) de temaslı (`MUHUR-2`); FAG `2ELS` temaslı ([NTN karşılık tablosu](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf)).

**Öneri:** `2BRS`, `BRS` marka FAG, Sonek, `MUHUR-2-TEMASSIZ` / `MUHUR-1-TEMASSIZ`. `2HRS`, `HRS`, `2RSR`, `RSR`, `2ELS`, `ELS` `MUHUR-2/-1`.

---

## 6. Rulman altında önerilen alt kategori ağacı

Dayanak: seri/tür tablosu için JTEKT/Koyo kataloğunun "Table 6-1 Bearing series code" ve ürün şeması bölümleri ([JTEKT katalog, catb2001e_a.pdf](https://www.jtekt.co.jp/products/bearing/support/catalog-download/uploads/catb2001e_a.pdf)); iğneli, yataklı ve aksesuar kodları için sahibin "Ana Kod ve Seriler" sayfası, [NTN Quick Reference Guide](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf) (UC yatak yuvaları, inç konik) ve [SKF adaptör burcu sayfası](https://www.skf.com/us/products/rolling-bearings/accessories/adapter-sleeves/productid-H%20208).

### Rulman (kök kategori)

| Alt kategori (Türkçe) | Seri öneki / sayı aralığı | Dikkat |
|---|---|---|
| **Sabit Bilyalı** | 618xx, 619xx, 160xx, 60xx, 62xx, 63xx, 64xx; geniş: 622xx, 623xx, 630xx; 67xx/68xx/69xx (mini); `16xxx` | 68xx = 618xx, 69xx = 619xx (S4 kuralı). |
| **Eğik Bilyalı** | Tek sıra: 70xx, 72xx, 73xx, 718xx, 719xx (`B7xxx` hassas); çift sıra: 32xx, 33xx, 52xx, 53xx; dört nokta: `QJ` | Alt gruplar gerekirse: Tek Sıra / Çift Sıra / Dört Nokta. Temas açısı eki (`B`, `C`, `E`, `A5`) ürünü ayırır. |
| **Oynak Bilyalı** | 12xx, 13xx, 22xx, 23xx (4 hane), genişletilmiş iç bilezik 112xx/113xx | 22xx/23xx (4 hane) ≠ 222xx/223xx (5 hane, oynak makaralı). Hane sayısı ayırır. |
| **Silindirik Makaralı** | `NU`, `NJ`, `NUP`, `N`, `NF`, `NH`, çift sıra `NN`, `NNU` | `NU` ≠ `NJ` ≠ `NUP` (ayrı ürün). Seri öneki ana kodun parçası. |
| **Konik Makaralı** | Metrik: 302xx, 303xx, 313xx, 320xx, 322xx, 323xx, 329xx, 330xx, 331xx, 332xx; inç: `LM`, `L`, `M`, `HM`, `H`, `HH`, `JL`, `JM` (+ NTN `4T-`, `ET-` önekleri) | Koni ve kap ayrı kodlanır (örn. LM 11949/910). Marka önek/sonekleri (`HR`, `4T`, `E`, `J`, `JR`) çözümlenir. |
| **Oynak Makaralı** | 213xx, 222xx, 223xx, 230xx, 231xx, 232xx, 238xx, 239xx, 240xx, 241xx (5 hane) | Toroidal `C 2210` (SKF CARB) buraya, "yalnızca SKF" notuyla. `K` konik delik ayrı ürün. |
| **İğneli** | `NA`, `RNA`, `NK`, `NKI`, `HK`, `BK`, `K` (iğne kafes) | `NA`/`RNA` iç bilezikli/iç bileziksiz. Ölçü kodları (K 35X42X20). |
| **Eksenel** | Bilyalı: 511xx-514xx, 522xx-524xx, 532xx-534xx, 542xx-544xx; silindirik makaralı: 811xx, 812xx, 893xx, 894xx; oynak makaralı: 292xx, 293xx, 294xx | İstenirse üç alt grup: Eksenel Bilyalı / Eksenel Silindirik Makaralı / Eksenel Oynak Makaralı. |
| **Yataklı Rulman (Y Rulmanı ve Ünite)** | Y rulmanı (insert): `UC`, `YAR`, `YET`, `1726xx`; ünite (yataklı): `UCP`, `UCF`, `UCFL`, `SY`, `FY`, `P2B` | S4'e göre `UC205 ≈ YAR205`, `UCP205 ≈ SY25` Koşullu çift. Yatak yuvası olmadan satılan insert ile yuvalı ünite ayrı alt kategori olabilir. |

### Ayrı ana kategoriler (rulman ağacının DIŞINDA)

| Ana kategori | İçerik | Seri öneki |
|---|---|---|
| **Rulman Aksesuarları** | Adaptör burcu (SKF `H 208` + `KM 8` somun + `MB 8` pul birlikte gelir) | `H`, `HE`, `HA`, `HS` |
| | Çekme burcu | `AH`, `AHX` |
| | Rulman somunu | `KM`, `KML`, `HM`, `HME` |
| | Somun pulu (kilit pulu) | `MB`, `MBL` |
| | Yatak gövdesi (ayrılabilir) | `SN`, `SNL`, `SAF`, `TSN` |
| **Lineer** | Lineer rulman/burç ve ray-araba | `LM`, `LME`, `LMB`, `LMK`, `LMH`, `MGN`, `HGH`, `HGW`, `EGH` (S5: ayrı "Linear Rulman" grubu, sahipte zaten ayrı) |
| **Rot Başı / Küresel Mafsal** (kaymalı yatak) | Rot başı, mafsal | `GE`, `GEH`, `GX`, `SA`, `SI`, `PHS`, `POS` (rulman değil kaymalı yatak; stokta çok yoksa şimdilik açılmasın) |

Gerekçe: Koyo'nun kendi kataloğu da adaptör takımlarını, çekme burçlarını, bilezik/somun grubunu ve rulmanları ayrı bölümlerde veriyor; SKF'de adaptör burcu "rolling bearings > accessories" altında, rulmanlardan ayrı. Bu parçalar ana kodu rulmanla aynı olamaz (örn. `H 310` ≠ rulman), bu yüzden eşdeğerlik anahtarı kök kategori ile ayrılmalı (07 kararı: aynı anahtar yalnızca aynı kök kategoride eşdeğer). Aksi halde aynı rakamlı bir rulman koduyla yanlış eşleşme çıkabilir.

Not: Seri ayrımının kodu "rakam sayısı" ile yapılması gereken tek yer oynak bilyalı (4 hane) ile oynak makaralı (5 hane) arasındadır, ve ürün kartı bir alt kategoriye yanlış konursa eşdeğerliği değil yalnızca gezinmeyi etkiler (eşdeğerlik kök kategori düzeyinde).

---

## 7. `32xx/33xx` ile `52xx/53xx`: aynı rulman mı? `3206` ile `5206`?

**Tablo:** "32, 33, 52, 53 (çift sıralı eğik bilyalı): 3206 ile 5206 aynı rulmandır (eski/yeni yazım)."

**Üreticiler ne diyor:**

- **Aynı ölçü, ayrı seri.** JTEKT/Koyo kataloğu 32/33 ve 52/53'ü çift sıralı eğik bilyalı rulmanın iki ayrı seri kodu olarak sayıyor (Table 6-1) ve 52/53 için keçeli yazımı (`52...2RS`) ayrıca veriyor. Kaynak: [JTEKT katalog](https://www.jtekt.co.jp/products/bearing/support/catalog-download/uploads/catb2001e_a.pdf). Satıcı listelerinde `3206` ve `5206` aynı ölçüde: 30 x 62 x 23,8 mm ([RS: SNR 3206A](https://uk.rs-online.com/web/p/ball-bearings/0705107), [RS: NTN 5206CZZ](https://uk.rs-online.com/web/p/ball-bearings/0705719); satıcı kaynağı).
- **İç yapı farklı.** NSK'nın tür tanıtım sayfası: yalnızca `3206`'da bilye doldurma yuvası var, `5206`'da yok (5xxx'te iki sıra yol vardır); aynı ölçülerde, yük değerleri farklı. Kaynak: [NSK, Angular Contact Ball Bearings](https://www.nsk.com/tools-resources/abc-bearings/angular-contact-ball-bearings/), [NSK 5206](https://www.nsk.com/engineering/5206-apn.html). (Ben bu iki sayfayı araç özeti üzerinden okudum, aslına sadık kalmak için sayısal yük değerlerini yazmıyorum; "doğrudan satır teyidi" yapılmadı.) NSK ayrıca "aynı kodlar farklı üreticilerde farklı anlam taşıyabilir" uyarısı veriyor.
- **"Eski/yeni yazım" iddiası:** DIN 628 veya 52/53 serisinin eski yazım olduğuna dair üretici belgesi BULAMADIM; DOĞRULANAMADI. Üretici belgeleri iki seriyi ayrı tasarım olarak veriyor.

**Sonuç:** `3206` ile `5206` aynı boyutta, aynı yere takılabilen, ama aynı iç yapıya sahip olmayan rulmanlardır; ticarette birbirinin yerine verilmesi yaygın olabilir ama "aynı ürün" demek üreticilerin anlatımıyla tam örtüşmüyor.

**Öneri:** Sahibin S4 kararı (`3206 = 5206` Tam, esas yazım `5206`) uygulanabilir, ama daha güvenli yol Koşullu ana kod eşi (`3206 ≈ 5206`): arama sonucunda "ikinci katmanda" görünür, otomatik tam eşdeğer sayılmaz. `32##/33##` ↔ `52##/53##` genel kuralı yüklenmesin (S4 ile uyumlu); sahip teyit ederse Koşullu olarak eklenir.

---

## Yüklenecek jetonların özeti (CSV için)

| Jeton | Konum | Marka | Kategori | Sınıf | Etki | Not |
|---|---|---|---|---|---|---|
| `W` | Önek | SKF | Sabit Bilyalı | `INOX` | Belirleyici | Bölüm 1 |
| `S` | Önek | FAG, INA | Sabit Bilyalı | `INOX` | Belirleyici | Bölüm 1 |
| `H` | Seri | - | Rulman Aksesuarları > Adaptör Burcu | - | Nötr | Paslanmaz DEĞİL (Bölüm 2) |
| `VV` | Sonek | NSK | Sabit Bilyalı | `MUHUR-2-TEMASSIZ` | Belirleyici | Nachi için yok |
| `LL` | - | Koyo | - | - | - | Satır silinsin (Koyo kodu değil) |
| `2RS`, `RS` | Sonek | Koyo, Timken, ORS | Sabit Bilyalı | `MUHUR-2/-1` | Belirleyici | |
| `2RU`, `2ZU`, `RU`, `ZU` | Sonek | Koyo | Sabit Bilyalı | `MUHUR-2-TEMASSIZ/-1-TEMASSIZ` | Belirleyici | |
| `2RD`, `RD`, `LLH`, `2RSL`, `RSL` | Sonek | Koyo / NTN / SKF | Sabit Bilyalı | "hafif temaslı" kararına bağlı | Belirleyici | Karar 4 |
| `2NSE`, `NSE` | Sonek | Nachi | Sabit Bilyalı | `MUHUR-2/-1` | Belirleyici | |
| `2NKE`, `NKE` | Sonek | Nachi | Sabit Bilyalı | `MUHUR-2-TEMASSIZ/-1-TEMASSIZ` | Belirleyici | |
| `2BRS`, `BRS` | Sonek | FAG | Sabit Bilyalı | `MUHUR-2-TEMASSIZ/-1-TEMASSIZ` | Belirleyici | Bölüm 5 |
| `2HRS`, `HRS`, `2RSR`, `RSR`, `2ELS` | Sonek | FAG | Sabit Bilyalı | `MUHUR-2/-1` | Belirleyici | |
| `C` | Sonek | FAG | Sabit Bilyalı | - | Nötr | Generation C |
| `C` | Sonek | FAG, NSK, NTN, Koyo, Nachi | Eğik Bilyalı | `TEMAS-15` | Belirleyici | 15° |

---

## Karar gerekenler (sahibe)

1. **Paslanmaz önekleri (Bölüm 1).** Öneri: `W` yalnızca SKF, `S` yalnızca FAG/INA olarak Önek ve `INOX` Belirleyici yüklensin. `SS` markasız isteğe bağlı: öneri, evet, ama piyasa yazımı olduğunu bilerek. NSK/NTN/Koyo/Nachi paslanmaz kodu yüklenmesin; sahip elindeki gerçek etiketi gösterirse eklenir.
2. **`H` (Bölüm 2).** Öneri: paslanmaz olarak yüklenmesin; adaptör burcu serisi olarak kalsın.
3. **`VV` ve `LL` (Bölüm 3).** Öneri: `VV` yalnızca NSK; `LL` satırı listeden silinsin; Koyo için `2RS`, `2RU`, `2RD`, `2RK` yazımları kullanılsın.
4. **Hafif temaslı keçeler (`2RSL` büyük ölçüde, `LLH`, `2RD`).** Üreticiye göre bunlar tam temassız değil, "çok hafif temaslı / düşük sürtünmeli" ailesi. Öneri: S2 kararını bozmadan hepsi `MUHUR-2-TEMASSIZ` ile yüklensin (yani 2RS ile Koşullu). Üçüncü bir sınıf açmak yalnızca sahip bu üçünü ayrı saymak isterse.
5. **FAG `C` (Bölüm 4).** Öneri: kategoriye göre iki satır: Sabit Bilyalı'da Nötr (Generation C), Eğik Bilyalı'da `TEMAS-15` Belirleyici. "Eğik Bilyalı" alt kategorisi şart.
6. **`2BRS` (Bölüm 5).** Öneri: temassız (kesin, Schaeffler belgesiyle doğrulandı); karar gerektirmiyor, yalnızca onay.
7. **`3206 = 5206` (Bölüm 7).** Sahibin S4 kararı Tam. Öneri: Koşullu olarak yükleyin (aynı ölçü, farklı iç yapı), ya da Tam bırakın ve bu riski bilerek kabul edin. Esas yazım `5206` kalabilir.
8. **Alt kategori ağacı (Bölüm 6).** Öneri: 9 alt kategori (Sabit Bilyalı, Eğik Bilyalı, Oynak Bilyalı, Silindirik Makaralı, Konik Makaralı, Oynak Makaralı, İğneli, Eksenel, Yataklı Rulman). "Rulman Aksesuarları" ve "Lineer" ayrı ana kategori; Rot Başı stokta yoksa açılmasın.
9. **Yataklı rulman yeri.** Öneri: `UC/YAR` ve `UCP/SY` Rulman altında "Yataklı Rulman" olarak kalsın (S4 koşullu çiftleri aynı ağaçta olsun); yalnızca gövde parçaları (`SN`, `SNL`) Aksesuar'a gitsin.

---

## Çözülemeyen noktalar (üretici belgesiyle doğrulanamadı)

- NSK, Nachi, Koyo ve NTN'nin standart sabit bilyalı rulmanda paslanmaz kod yazımı (NSK "ES1" adı dışında kod yok, Koyo `ST` yalnızca malzeme kodu olarak, NTN `F`/Sentinel `S` kendi serilerinde).
- FAG standart tek sıralı eğik bilyalıda `-C` (15°) için `7206-C-TVP` gibi doğrulama; FAG `B7206-C-T-P4S` için Schaeffler ürün sayfası doğrudan açılamadı (arama özeti kullanıldı).
- `3206`/`5206` farkı: NSK sayfaları ve JTEKT katalogu araç özetiyle okundu; "52xx eski yazım" iddiası hiçbir üretici belgesinde bulunamadı.
- ISO 15 / ISO 5753 için ayrıca bir araştırma gerekmedi: iç boşluk kodları (C2, C3, C4) tüm markalarda aynı yazılıyor ([JTEKT](https://www.jtekt.co.jp/products/bearing/en/support/bearing-knowledge/6-3000.html), [NTN Quick Reference](https://ntnamericas.com/wp-content/uploads/2025/12/UPDATED-NTN-Catalog-Gen-NomenclatureQRG-A-22NTNQREF.pdf)).
