# 12 – Son denetim

Status: resolved
Blocked by: 01, 02, 03, 04, 05, 06, 07, 08, 09, 10, 11, 13

## Kapsam

- 01–09 ve `../spec.md` "Bitti sayılır" maddelerinin uçtan uca denetimi; bulunanların düzeltilmesi.
- Telefon ve bilgisayarda tarayıcı denemesi; geliştirme veritabanına dokunulmaz.
- Belgelerin uygulamayla karşılaştırılması.

## Kabul ölçütleri

- [x] Bütün test paketi yeşildir: 2027-01-01, 7827 test, 7814 başarılı, 0 başarısız, 13 atlandı (yalnız isteyince çalışan hız ölçümleri ve örnek dosya yazıcıları). Rapor ölçümleri ayrıca çalıştırıldı, hepsi hedefin içinde.
- [x] Aday → teklif → gönderme → PDF → revizyon → siparişe çevirme → teslim → kur girme akışı 375 px'te ve bilgisayarda yürür. (Kur girme adımı yalnız bilgisayar genişliğinde denendi.)
- [x] Aynı teklifte ekran, sunucu yanıtı ve PDF toplamları aynıdır.
- [x] İzinsiz kullanıcı hiçbir uçtan fiyat ya da kişisel veri okuyamaz.
- [x] Gerçek yazıcıda A4 baskı gibi sahipte kalan denemeler yazılır (aşağıda).
- [x] `GLOSSARY.md`, ADR 0029–0033 ve `sorular.md` uygulamayla uyuşur.

## Denenmeyenler

- Gerçek telefon, gerçek yazıcıda A4 baskı: sahipte.
- Linux sunucuda üretilen PDF: canlıya geçişte (T1-18, issue 06).
- Süresi gerçekten dolmuş teklif tarayıcıda denenemedi (ekran geçmiş tarihle göndermeye izin vermez); otomatik testler saati ileri alarak dener.
- Cari kartlar sayfası bir kez boş açıldı (`dotnet.runtime` dosyası alınamadı); 24 yeni yüklemede yinelenmedi, nedeni bulunamadı.

## Bilinen sınırlar

- Siparişin yanıtı kaybolup sayfa yenilenirse program o denemeyi hatırlamaz; teklif yine de siparişi listesinde gösterir ve yalnız kalan miktarı sunar.
- Yarıda kesilen sipariş denemesi bir sipariş numarası atlatır.
- Kayıtlı net fiyat, teklif yeniden açıldıktan sonra silinip yerine liste fiyatı yazılırsa iskonto kendiliğinden gelmez; "Müşteri iskontosunu uygula" getirir.
