# 10 – Dönemsel tam sayım

Status: needs-triage
Blocked by: 05

## Kapsam

- Lokasyon düzeyinde sayım oturumu: kapsam (raflar), ilerleme, kör sayım, raf raf inceleme ve onay (yalnız sayılan raf kilitlenir, satış sürer) (`CountSession` genişler, ADR 0010).
- Gelenler ve Hasarlı sayımı.
- Belgeye bağlı alanların (Ayrılanlar, Gidecekler) nasıl doğrulanacağı triage'da netleşir.

## Kabul ölçütleri

- Sayılmayan raf kendiliğinden sıfırlanmaz; oturum eksikleri gösterir.
- Onaylanmamış fark stoğu değiştirmez.
- Birden çok kişi aynı oturumda ayrı raflar sayabilir.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S22: yalnız o an sayılan raf kilitlenir; raf raf onaylanır, satış sürer.
