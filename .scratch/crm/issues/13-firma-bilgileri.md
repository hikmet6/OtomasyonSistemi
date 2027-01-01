# 13 – Firma bilgileri ve logo

Status: resolved
Blocked by: 10

## Kapsam

- "Firma Bilgileri" ekranı: firma adı, adres, telefon, e-posta, web sitesi, vergi dairesi ve numarası, logo. Bilgiler Organization modülündedir.
- Firma adını ya da logoyu gösteren her yer aynı kaydı okur: uygulama başlığı, teklif PDF'i ve firma adını basan bütün A4 belgeler.
- Logo değiştirilebilir ve kaldırılabilir; logo yokken bugünkü görünüm kalır.

## Kabul ölçütleri

- [x] Ad değişince bütün belgelerde ve uygulamada yeni ad görünür; yeniden başlatma onu eski haline döndürmez. Gönderilmiş teklifin saklanan PDF'i eski adı taşır (issue 06).
- [x] Logo yalnız PNG ya da JPEG'dir; içeriği denetlenir, en çok 1 MB ve kenar başına 3000 pikseldir. SVG reddedilir.
- [x] Ekranı yalnız `Organization.Company.Manage` izni olan açar; başlangıçta yalnız Yönetici.
- [x] Teklif PDF'inde carinin kayıtlı adresi yazar; PDF'i yalnız cari detaylarını görme izni olan açabilir.

## Kararlar

- S75, sahip (2027-01-01), "Teklif PDF'inde müşterinin adresi yazsın mı?": "Evet".
- S76, sahip (2027-01-01), "Firma adınız belgelerde nasıl yazılsın?": "Ben ayarlardan ekleyebileyim sonrasında her yerde aynı gözüksün.Ben değiştirebileyim."
- S78, sahip (2027-01-01), logo: "Geçici simge ile başlayalım daha sonra değiştirebileyim."
- Telefona kurulan uygulamanın simgesi logoyu izlemez: yayının parçasıdır ve telefon eskisini saklar. Değişmesi için logo dosyası bir sonraki yayına konur, uygulama ana ekrana yeniden eklenir.
