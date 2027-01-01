# 03 – Teklif sunucusu ve toplamlar

Status: resolved
Blocked by: 01, 02

## Kapsam

- Tablolar: teklif, revizyon, satır, olaylar; varsayılanlar için Teklif Ayarları (geçerlilik 15 gün, KDV %20). Numara `TK-000001`.
- `QuoteMath` (`Crm.Contracts`): para hesabının tek yeri.
- Durum hesabı: Kaybedildi / Kapatıldı, Siparişe döndü, Kısmen siparişe döndü, Taslak, Süresi doldu, Gönderildi (bu öncelikle).
- `/api/quotes`: ayrıntı, revizyon okuma, oluşturma (eşdeğerlik anahtarıyla), taslağı kaydetme. Teklif listesi issue 08'dedir.
- İzinler `Crm.Quotes.View/Manage`; canlı konu `Quotes = 13`.

## Kabul ölçütleri

- [x] Net = Liste × (1 − iskonto/100), 4 hane; net elle yazılınca iskonto 2 hane hesaplanır ve net yazıldığı gibi kalır.
- [x] İki eşitlikten hiçbirini sağlamayan üçlü `discountPercent` alanında 400 alır; net listeden yüksekse reddedilir; liste fiyatı yoksa iskonto kabul edilmez.
- [x] Satır tutarı ve brüt 2 haneye yarımdan yukarı yuvarlanır.
- [x] Toplamlar TRY, USD, EUR sırasıyla ayrıdır: ara toplam, iskonto, KDV matrahı, oran başına KDV, genel toplam; alternatifler girmez.
- [x] TL karşılığı yalnız bütün dövizlerin bilgi kuru varsa hesaplanır.
- [x] Durum fonksiyonu tablo testiyle doğrulanır; hiç gönderilmemiş teklif "Siparişe döndü" görünmez.
- [x] Ana satır altında alternatifler kaydedilir; alternatifin alternatifi ve 200'den fazla satır reddedilir.
- [x] Kartlı satırda ürün var olmalı ve birim kartın birimi olmalıdır; serbest satırda birim listeden seçilir; açıklama zorunludur.
- [x] Alan hataları `lines[2].alternatives[0].netPrice` biçimindedir; sığmayan tutar 500 değil alan hatasıdır.
- [x] Aynı anahtarla tekrar aynı teklifi döndürür; eski revizyon sürümüyle kayıt 409 alır.
- [x] Müşteri, hiç gönderilmemiş teklifte değiştirilebilir; yalnız müşteri ya da aday seçilebilir.
