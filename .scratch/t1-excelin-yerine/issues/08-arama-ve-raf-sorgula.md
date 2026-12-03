# 08 – Arama ve Raf Sorgula

Status: needs-triage
Blocked by: 07, 10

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
