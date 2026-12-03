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
