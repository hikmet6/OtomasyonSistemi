# 02 – Raflama listesi

Status: needs-triage
Blocked by: 01

## Kapsam

- Tamamlanan mal kabulden ve Gelenler'deki maldan raflama listesi; öneri, ürünün o lokasyonda zaten durduğu raflar.
- Çalışan rafı ve miktarı değiştirir; telefonda raf QR → ürün → adet; A4 çıktı, raf koduna göre sıralı.
- Liste ekranı; bütün satırlar raflanınca mal kabul "Raflandı" olur.
- "Depoya gönder" düğmesi 06'da bağlanır.

## Kabul ölçütleri

- Önerilen ve gerçekleşen raf/miktar ayrı saklanır.
- Kilitli (sayımdaki) rafa raflama yapılamaz; öneri onu atlar.
- Gelenler'de kalan miktar listede açık görünür ve Bekleyen İşler'de "raflanacak" sayılır.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S6: kısmi raflama olur, kalan Gelenler'de listede açık durur.
