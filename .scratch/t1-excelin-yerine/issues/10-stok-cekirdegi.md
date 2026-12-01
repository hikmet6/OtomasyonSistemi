# 10 – Stok çekirdeği

Status: needs-triage
Blocked by: 05, 09

## Kapsam

- Muhafaza Durumları listesi ve tüketim öncelikleri: Açık(1), Açık Poşetli(2), Kendi Poşet (Açık)(3), Poşetli(4), Kendi Poşet(5), Kutulu(6), Belirtilmemiş(6); takip kategori bazında açılır.
- Parti: giriş tarihi + opsiyonel lot, tedarikçi, kaynak belge, alış fiyatı (döviz + kur). Üretim tarihi tutulmaz.
- Bakiye anahtarı (Stok Kartı, Raf/Alan, Parti, Muhafaza Durumu, bağlı belge) ve değiştirilemez hareket defteri.
- `StockPosting.Post`: tek transaction; raf ve alanlarda negatif stok yasak, sayım kilidi, tahsis ve yetki kontrolleri; bakiye kilitlenerek güncellenir.
- Akıllı seçim önerisi: işlem lokasyonu → muhafaza önceliği → giriş tarihi → raf kodu. Partisi ayırt edilemeyen çıkışta en eski parti düşülür.
- Satılabilir stok hesabı.

## Kabul ölçütleri (TDD + LocalDB entegrasyon testleri)

- Rafta olmayan miktar çıkarılamaz.
- Aynı bakiyeden eşzamanlı iki çıkış stoğu negatife düşüremez.
- Sayım kilitli raftan çıkış reddedilir.
- Açık bir ürün, daha eski tarihli kutulu üründen önce önerilir.
- Hareket satırları güncellenemez ve silinemez; düzeltme ters hareketle yapılır.
- Bir lokasyonda yalnızca Görüntüle erişimi olan kullanıcı orada stok hareketi yapamaz (02 ve 04'ten devralındı; erişim Identity.Contracts üzerinden sorulur).

## Bağlam

ADR 0003 · GLOSSARY: Muhafaza Durumu, Parti, Giriş Tarihi, Satılabilir Stok, Tahsis, Hareket
