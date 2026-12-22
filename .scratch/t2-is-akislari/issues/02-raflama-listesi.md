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

## Comments

**2026-12-22 — 01'den devir.**
- Raflama listesinin girdisi: "Kontrol tamamlandı" durumundaki mal kabullerin **Gelenler**'deki malı (partinin kaynak belgesi mal kabuldür). Onaylanan fazla mal sonradan Gelenler'e `ReceiptRelease` ile, aynı partide ve belgeye bağlı olmadan gelir. **Tutulan mal** Hasarlı'dadır ve raflanamaz.
- "Raflandı" mal kabulde ayrı bir alandır (`ShelvedAt`); durum (`Status`) ve kapanış (`ClosedAt`) değişmez. 01 bu alanı eklemedi. Farksız belge raflanmadan kapanır.
- Bekleyen İşler'e "raflanacak" sayacı bu iştedir; "Depoya gönder" 06'da bağlanır.
- Raflanmış belge iptal edilemez: mal Gelenler'den çıkınca kontrol hareketinin tersi motorca "yetersiz stok" ile reddedilir.
- `Batches` üzerinde kaynak belge indeksi 01'de yok (inceleme engine M-5); mal kabul ayrıntısı partileri bu alandan okur. İndeks bu işin göçüyle gelir.
