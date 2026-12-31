# 05 – Gönderme, revizyon, kapatma

Status: ready-for-agent
Blocked by: 04

## Kapsam

- "Gönderildi olarak işaretle": revizyonu kilitler. Program e-posta göndermez.
- "Revize et": yeni taslak; başlık kopyalanır, tarih bugün, geçerlilik bugün + varsayılan gün, her kalemin açık miktarı.
- "Taslağı sil" (yalnız No > 1).
- "Kapat" (Kaybedildi: isteğe bağlı neden ve not; Kapatıldı: not) ve "Yeniden aç".
- Geçmiş: oluşturuldu, gönderildi, revizyon açıldı, taslak silindi, kapatıldı, yeniden açıldı.

## Kabul ölçütleri

- [ ] En az bir ana satır, alternatifler dahil her satırda net fiyat ve bugün ya da sonrası geçerlilik olmadan gönderilemez.
- [ ] Gönderilmiş revizyonu sunucu değiştirtmez (karta bağlama dışında).
- [ ] Bir teklifte en çok bir gönderilmemiş revizyon vardır.
- [ ] Yeni revizyon açık miktarı olmayan kalemi almaz; kart metinleri yazıldığı gibi kalır.
- [ ] R(n+1) gönderilince Rn'de açık kalan sona erer; eski revizyon okunur.
- [ ] Kapalı teklif revize edilemez; yeniden açılınca edilir.
- [ ] Açık taslak varken teklifte "Rn taslağı var" çipi görünür.
- [ ] Her işlem önce teklif satırını kilitler; aynı anda iki gönderme ve iki revize testle denenir.
- [ ] Eski sürümle yapılan işlem 409 alır; her işlem geçmişe kim ve ne zaman yazar.
