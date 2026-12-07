# Stok bakiyesi (ürün, raf, parti, muhafaza, belge) anahtarıyla, değiştirilemez hareket defterinden tutulur

Aynı ürün farklı raflarda, farklı girişlerden ve farklı muhafaza durumlarında (Kutulu, Açık, Poşetli…) bulunuyor; FIFO ve muhafaza önceliği ancak bu ayrım stokta tutulursa uygulanabilir. Bu yüzden bakiye (`StockQuant`) şu anahtarla tutulur: Stok Kartı + Raf/Alan + Parti + Muhafaza Durumu + (Gidecekler, Ayrılanlar ve Yoldaki için) bağlı belge. Muhafaza durumu ürün kartının değil stoğun özelliğidir. Parti yalnızca giriş tarihini (ve varsa lot, tedarikçi, alış fiyatını) taşır; üretim tarihi tutulmaz.

Bakiye tek başına değiştirilmez: her değişiklik değiştirilemez bir hareket satırı olarak yazılır ve tüm hareketler tek bir domain servisinden (`StockPosting.Post`) geçer. Bu servis tek transaction içinde raf/alanda negatif stok, sayım kilidi, tahsis ve yetki kontrollerini yapar, hareketi yazar ve bakiyeyi kilitleyerek (UPDLOCK veya rowversion) günceller. Hatalı kayıt ters hareketle düzeltilir.

## Considered Options

- **Raf × ürün miktarı (parti ve muhafaza olmadan):** FIFO ve "önce açık olanı sat" kuralı uygulanamaz; reddedildi.
- **Muhafaza durumunu ürün kartında tutmak:** Aynı ürünün bir kısmı kutulu, bir kısmı açık olabildiği için yanlış; reddedildi.
- **Bakiyeyi her sorguda hareketlerden toplamak:** 50.000 kart ve yıllarca hareketle arama hızını (300 ms hedefi) tutamaz; bakiye ayrı tutulur, hareketler denetim izi olur.

## Consequences

- Açılış stoğunda giriş tarihi bilinmediği için partiler açılış tarihini taşır; o partiler arasında FIFO yalnızca muhafaza önceliğiyle ayrışır.
- Aynı bakiyeye eşzamanlı iki çıkış negatif stoğa yol açmamalıdır; bu davranış gerçek SQL Server'a karşı entegrasyon testiyle doğrulanır.

bkz. ADR 0007: kilit yerine tek ifadelik koşullu UPDATE, tetikleyiciyle korunan defter, temel birimde miktar.
