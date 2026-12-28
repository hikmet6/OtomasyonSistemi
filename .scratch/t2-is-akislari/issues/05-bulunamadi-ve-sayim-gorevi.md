# 05 – Bulunamadı ve sayım görevi

Status: needs-triage
Blocked by: 04, T1-12

## Kapsam

- Toplamada "Bulunamadı / Eksik" işareti; o raf için sayım görevi açılır.
- Raf sayılana kadar önerilerde sona düşer; kalan miktar için başka raf önerilir.
- Sayım ekranında görev listesi; görevden raf sayımı başlar, sayım onayıyla görev kapanır.
- Bulunamayanlar raporu.

## Kabul ölçütleri

- "Bulunamadı" tek başına stoğu değiştirmez.
- Aynı raf için ikinci açık görev oluşmaz.
- Görev Bekleyen İşler'de görünür; raf sayılınca düşer.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S14: raf kilitlenmez; stok sayıma kadar aynı kalır.
- Çelişki 9: Bulunamayanlar raporu bu iştedir.

## Comments

**2026-12-27 — 04'ten devir (ADR 0017, 0018).**
- `PickListLines.Id` ve `PickListPicks` hazırdır. "Bulunamadı" kendi sütununu ya da tablosunu ekler; stok değiştirmez. Liste satırı bugün yalnız açık ya da toplanmıştır (türetilir).
- Öneri sırasında rafı sona atan parametre bu işte eklenir.
