# 03 – Teklif sunucusu ve toplamlar

Status: ready-for-agent
Blocked by: 01, 02

## Kapsam

- Tablolar: teklif, revizyon, satır, olaylar; varsayılanlar için Teklif Ayarları (geçerlilik 15 gün, KDV %20). Numara `TK-000001`.
- `QuoteMath` (`Crm.Contracts`): para hesabının tek yeri.
- Durum hesabı: Kaybedildi / Kapatıldı, Siparişe döndü, Kısmen siparişe döndü, Taslak, Süresi doldu, Gönderildi (bu öncelikle).
- `/api/quotes`: liste, ayrıntı, revizyon okuma, oluşturma (eşdeğerlik anahtarıyla), taslağı kaydetme.
- İzinler `Crm.Quotes.View/Manage`; canlı konu `Quotes = 13`.

## Kabul ölçütleri

- [ ] Net = Liste × (1 − iskonto/100), 4 hane; net elle yazılınca iskonto 2 hane hesaplanır ve net yazıldığı gibi kalır.
- [ ] İki eşitlikten hiçbirini sağlamayan üçlü `discountPercent` alanında 400 alır; net listeden yüksekse reddedilir; liste fiyatı yoksa iskonto kabul edilmez.
- [ ] Satır tutarı ve brüt 2 haneye yarımdan yukarı yuvarlanır.
- [ ] Toplamlar TRY, USD, EUR sırasıyla ayrıdır: ara toplam, iskonto, KDV matrahı, oran başına KDV, genel toplam; alternatifler girmez.
- [ ] TL karşılığı yalnız bütün dövizlerin bilgi kuru varsa hesaplanır.
- [ ] Durum fonksiyonu tablo testiyle doğrulanır; hiç gönderilmemiş teklif "Siparişe döndü" görünmez.
- [ ] Ana satır altında alternatifler kaydedilir; alternatifin alternatifi ve 200'den fazla satır reddedilir.
- [ ] Kartlı satırda ürün var olmalı ve birim kartın birimi olmalıdır; serbest satırda birim listeden seçilir; açıklama zorunludur.
- [ ] Alan hataları `lines[2].alternatives[0].netPrice` biçimindedir; sığmayan tutar 500 değil alan hatasıdır.
- [ ] Aynı anahtarla tekrar aynı teklifi döndürür; eski revizyon sürümüyle kayıt 409 alır.
- [ ] Müşteri, hiç gönderilmemiş teklifte değiştirilebilir; yalnız müşteri ya da aday seçilebilir.
