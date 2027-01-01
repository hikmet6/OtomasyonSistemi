# Teklif PDF'i sunucuda MigraDoc 6.2.4 ile üretilir ve gönderilen revizyonun dosyası saklanır

Durum: kabul edildi (2027-01-01).

Teklif müşteriye dosya olarak gider; gönderilen dosyanın aynısı sonradan da alınabilmelidir (issue 06).

## Kütüphane

- `PDFsharp-MigraDoc` 6.2.4 ve `PDFsharp` 6.2.4; ikisi de MIT. Kullanma hakkı ciroya bağlı değildir; yerli kütüphane gerektirmez.
- **Sürüm yükseltilmez.** 6.5.0 ve sonrası AGPL-3.0 ya da ücretlidir; sıradan bir paket güncellemesi kapalı bir uygulamayı AGPL altına sokardı.
- `Directory.Packages.props` içinde açıklamalı sabit sürüm; mimari testi sürümü ve paketi yalnız Crm projesinin kullandığını denetler.
- Üretim tek bir arayüzün (`IQuotePdf`) arkasındadır.

## Yazı tipi

- Statik Noto Sans Regular ve Bold, SIL OFL 1.1; lisans metniyle birlikte depodadır ve dosyaya gömülür. Kendi `IFontResolver`'ımız bir kez kurulur.

## Saklama

- Gönderirken PDF aynı transaction'da `crm.QuoteFiles`'a yazılır; gönderilmiş revizyon hep o baytları verir. Taslak istendikçe üretilir ve "TASLAK" işaretlidir.

## Considered Options

- **MigraDoc 6.5 ve sonrası.** Reddedildi: AGPL-3.0 ya da ücretli lisans.
- **QuestPDF.** Reddedildi. Ücretsiz lisansı yıllık brüt cirosu 1 milyon USD altındaki kuruluşlar içindir; aşılınca 90 gün içinde ücretli lisans (Professional yıllık 1.999 USD'den) ya da bırakmak gerekir ve program uyarmaz. API'si daha iyidir; sahip ciroyu doğrular ve yıllık denetimi kabul ederse ikinci seçenektir.
- **Typst (Apache-2.0).** Reddedildi. Ayrı program, süreç çağrısı ve ayrı şablon dili ister.
- **Sunucuda başsız Chromium.** Reddedildi. Tarayıcı başına yüzlerce MB ve Ubuntu'da sandbox ayarı ister.
- **Tarayıcıdan yazdırma.** Reddedildi. Sayfa numarası ve görünüm cihaza göre değişir; gönderilen dosya saklanamaz.

## Consequences

- 6.2.4 düzeltme almaz; ileride bir .NET değişikliği bozarsa sürümde kalmak, ücretli lisans ya da QuestPDF arasında seçim gerekir.
- Saklanan PDF'ler veritabanını büyütür; yedeğe kendiliğinden girer.
- Saklanan PDF müşterinin adresini ve ilgili kişinin adını taşır; kişi kartı KVKK için boşaltılsa da dosya değişmez, tetikleyici silmeyi reddeder. Yasal bir silme talebinde dosyayı yalnız veritabanı yöneticisi elle, tetikleyiciyi geçici olarak kapatarak kaldırır.
- Büyük PNG logo çizilmeden önce kendi kodumuzla (`QuotePdfPng`) en çok 1300 × 450 piksele küçültülür; kütüphane pikselleri neredeyse açık halde dosyaya koyduğundan 3000 × 3000 bir logo teklif başına 26 MB ediyordu. JPEG olduğu gibi girer ve dosyaya en çok kendi boyu (1 MB) kadar ekler.
- Linux üzerinde üretim henüz denenmedi; canlıya geçişte Ubuntu sunucusunda denenir (issue 06).
- Buradaki lisans okuması hukuki görüş değildir.
