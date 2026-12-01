# 09 – Raflar ve etiketler

Status: needs-triage
Blocked by: 04

## Kapsam

- Raf: lokasyon, serbest kod (sistem kalıp ayrıştırmaz), aktif/pasif; koda göre doğal sıralama (`AA2` < `AA10`).
- Oluşturma: tek tek, liste yapıştırarak, Excel ile; açılış aktarımında eksik raflar otomatik açılır.
- Özel alanlar her lokasyonda sistemce yönetilir ve silinemez.
- QR etiket: içerik `B:<lokasyonKodu>:<rafKodu>`, görünen yazı "MAĞAZA · AB01"; A4 etiket kağıdı şablonu (QRCoder, tarayıcıdan yazdırma).
- Ekran: Lokasyonlar & Raflar (+etiket).

## Kabul ölçütleri

- Aynı lokasyonda aynı raf kodu ikinci kez açılamaz; farklı lokasyonlarda açılabilir.
- Seçilen raflar için A4 etiket sayfası basılır ve iPhone kamerasıyla okunur (manuel test).
- Stoğu olan raf pasife alınamaz.

## Bağlam

GLOSSARY: Raf, Alan, Lokasyon
