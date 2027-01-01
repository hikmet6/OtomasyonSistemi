# Satış raporları geçerli satışları okur; geri alınan satış kendi döneminden çıkar

Durum: kabul edildi (2026-12-30).

T2 issue 11: Müşteri × Ürün, Ürün × Müşteri, Eşdeğer Grup Satışı. Satış `Sale` + `Deliver`'dır (S23). Bütün rakamlar okuma anında hesaplanır; saklanan toplam yoktur. Bu ADR ADR 0013'e view ekler ve ADR 0018'in "tutar `MovementLines`'tan alınır" cümlesini değiştirir; ikisinde de ek not vardır.

## Geri alınan satış hiçbir dönemde yoktur

Geri alma ayının eksisi değildir; asıl satış kendi tarihindeki dönemden çıkar. Geri alma yanlış bir kaydı düzeltir. Dönemlerin toplamı hep bütün zamanın toplamına eşittir ve hiçbir dönem eksiye düşmez. **Geçmiş ayın rakamı sonradan değişebilir** (geri alma ya da fiyat düzeltmesiyle).

## Tutar para birimi başınadır

- Para birimleri çevrilmez ve birbirine eklenmez; kur yok sayılır.
- Fiyatsız satış "Fiyatsız satır"da sayılır (hareket + ürün başına bir). Fiyat 0 bir fiyattır.
- `Inventory.Price.View` yoksa tutar ve fiyatsız satır sorgulanmaz, yanıtta **hiç yazılmaz**, Excel'de sütunu yoktur.
- Satır tutarı 4 ondalıktır; toplam kesin değerlerden alınır ve bir kez 2 ondalığa yuvarlanır.

## Düzeltilen satır: düzeltme fiyatı × temel miktar

Düzeltme fiyatı temel birim başınadır (ADR 0018). `MovementLines` onu girilen birime çevirip 4 ondalığa yuvarlar; bu küçük birimde yanlış tutar verir (10.000 mm, metresi 1,25 TRY: 12,50 yerine 13,00; 2026-12-30'dan beri fiyat 8 ondalıkla tutulur ve bu örnek doğru çıkar, ADR 0018; `MovementLines` yalnız temel birimden büyük birimin fiyatını 4 ondalığa yuvarlar). Bu yüzden `reporting.SaleLines` `MovementLines`'ın üstünde değildir; Inventory tablolarını doğrudan okur. Düzeltilmemiş satır yazıldığı gibi, girilen birimin fiyatı × girilen miktardır; sonradan yalnız kuru yazılmış satır da düzeltilmemiş sayılır (ADR 0018, 2027-01-01 eki).

## Her kart tek bir eşdeğerlik kümesindedir

- Sıra: elle grup; yoksa kök kategorisi içindeki eşdeğerlik anahtarı; yoksa kartın kendisi. Kural `Catalog.Contracts.EquivalenceBucket`'tadır; T2-12 de onu kullanır.
- **Geçişlilik yoktur.** Hem grubu hem anahtarı olan kart grubuna gider, iki kez sayılmaz.
- Küme ve temel birim başına bir satır; birim çevrilmez. Kart istisnaları uygulanmaz. Metin ve kategori süzgeci küme seçer, seçilen küme bölünmez.

## İzin ve sorgu

- Üç satış raporu hareket izinlerini kullanır (`Inventory.Movements.View` ve `Export`): aynı bilgi Hareket Geçmişi'ndedir. Yeni izin yoktur.
- Rapor **tek sorgudur**, harekete (ve para birimine) kadar gruplanır ve bellekte toplanır. Bir satışta aynı kart iki para biriminde ya da fiyatsız olabilir; para birimi başına sayılar toplanamaz. Cari adları ve küme kuralı başka modüllerdedir, sıralama ve sayfalama da bellektedir.
- **İndeks eklenmedi.** Ölçüm verisinde Müşteri × Ürün ilk sayfası için bütçe 90 günde (ekranın açılışı) 500 ms, bir yılda 1.500 ms'dir; son ölçüm 417 ve 1.144 ms. Yıl 500 ms'ye inmez: veri 113.001 satırdan 70.555 çift üretir ve her sayfa için bütün çiftler okunur, adlandırılır, sıralanır. Gerçek satış çok daha sık tekrar eder. Denemede hiçbir indeks yılı 500 ms'nin altına indirmedi.

## Considered Options

- **Geri almayı yapıldığı ayda eksi yazmak.** Reddedildi. Yanlış giriş iki ayın rakamını bozardı; ay eksiye düşebilirdi.
- **TRY'ye çevirip tek tutar.** Reddedildi. Kur her satışta doğru olmayabilir; fatura aşamasının işidir.
- **Tutarı `MovementLines`'tan almak.** Reddedildi. Girilen birime yuvarlanmış fiyat yanlış tutar veriyordu.
- **Geçişli küme (grup ile anahtarı birleştirmek).** Reddedildi. İlgisiz kartlar zincirle birleşirdi.
- **Yeni rapor izni.** Reddedildi. Hareket Geçmişi'ni gören bu rakamları zaten görür.
- **Para birimi başına gruplayıp sayıları toplamak.** Reddedildi. "Satış sayısı" yanlış çıkar.
- **SQL'de iki aşamalı gruplama.** Reddedildi. Ölçümde daha yavaştı.
- **İndeks eklemek.** Reddedildi. Ölçüm bunu gerektirmedi.

## Consequences

- **Kalıcı biçimler:** Excel anahtarları `musteri-urun-satislari`, `urun-musteri-satislari`, `esdeger-satislari`; ekran anahtarları `musteri-urun`, `urun-musteri`, `esdeger-satis`. Göç `AddSalesReportViews` yalnız view ekler; `Down` onları düşürür.
- `SaleLines` Inventory ve Catalog sütunlarına schema-bound olmadan bağlıdır; `ReportingViewsTests` kaymayı yakalar.
- **(2026-12-30'da kalktı, aşağıdaki ek.)** **Fatura aşamasından önce karar ister:** temel birim başına tutulan fiyat kutu satışında para kaybeder. 12'lik kutunun 100 TRY'lik fiyatı 8,3333 olarak tutulur; 1.000 kutu 100.000,00 yerine 99.999,60 eder. Kutu başına fiyatlı teslimde de böyledir (ADR 0018).

Kabul edilen sınırlar:

- Satış geçmişi canlıya geçişten başlar (S24).
- **(2026-12-30'da kalktı, aşağıdaki ek.)** Aşırı büyük bir düzeltme fiyatı `MovementLines` okuyan raporları (ör. Hareket Geçmişi) taşmayla durdurabilir; koddan okundu. Satış raporları etkilenmez.

## Ek (2026-12-30)

- Kutu fiyatı sınırı kalktı: temel birim fiyatı 8 ondalıkla tutulur (ADR 0018). 12'lik kutunun fiyatı 100 TRY ise 1.000 kutu 100.000,00 eder. Eski 4 ondalıklı kayıtlar düzeltme penceresinden onarılır.
- Taşma sınırı kalktı: `MovementLines` sığmayan çevrilmiş fiyatı boş verir, rapor durmaz.
- Yeni sınır: tutar, satır başına yaklaşık 1.000.000 temel birime kadar kuruşu kuruşuna doğrudur. Üstünde fark çıkabilir: 30.000 mm'lik rulonun fiyatı 100 ise 1.000 rulo 99.999,90 eder.
