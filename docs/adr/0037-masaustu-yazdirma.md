# Masaüstü uygulaması, yazıcıyı adıyla vererek WebView2 ile pencere sormadan basar

Durum: kabul edildi (2027-01-01); yapımını sahip 2027-01-01'de sonraya bıraktı.

Uygulamada "Yazdır" yazıcı sormamalı (sahip kararı S49), web'deki kâğıt sayfaları da olduğu gibi kalmalı. Uygulama ve `IPagePrinter` henüz yazılmadı; denemeler kâğıda değil, PDF dosyası yazan bir sanal yazıcıya yapıldı (`.scratch/masaustu/olcum-sekme-ve-yazdirma.md`).

Karar uygulanana kadar olağan yazdırma penceresi (`window.print`) kullanılır. Aşağıda kalıcı yol olarak reddedilmiştir; şimdilik kabul edilebilir, çünkü sahip pencerenin açılmasına razıdır, web'de de bu pencereyle basılır ve ortak sayfalar değişmez.

## Kural

- Kâğıt sayfalarının "Yazdır" düğmeleri `Web.Ui`'deki `IPagePrinter`'ı çağırır: tarayıcıda bugünkü gibi yazdırma penceresi açılır, masaüstünde sayfanın kendi web view'u sormadan basar (`PrintAsync`).
- Her iş Ayarlar'da seçilen yazıcıyı adıyla verir. Boş ad, Microsoft'un belgesine göre, bilgisayarın varsayılan yazıcısı demektir (denenmedi); bu yüzden yazıcı seçilmemişse ya da yoksa hiçbir şey basılmaz ve program bunu söyler.
- Her iş kâğıt boyunu da verir. Verilmezse US Letter alınır ve her şey küçülür (63,5 mm'lik kutu 59,8 mm çıktı). Arka planlar açık, üst ve alt bilgi kapalı, ölçek 1'dir. Kenar boşluklarını sayfanın kendi CSS'i söyler.
- Hazır PDF (teklif) gizli, düz bir web view'da açılır ve aynı çağrıyla, aynı ayarlarla basılır. Bellekten verilir, diske yazılmaz; bunun çalıştığı issue 06'da denenecek. Denemede PDF bir dosyadan açıldı; web view gizli değildi, ekranın dışındaydı.
- Etiketler her zaman sayfadan basılır, PDF'ten değil: PDF görüntüleyicisi sayfayı yazıcının basılabilir alanına küçültebilir.
- Bir sekmede aynı anda tek iş basılır (ikincisi hata verir), o da sayfa "hazırım" dedikten sonra (erken basılırsa kâğıda "Yükleniyor" çıkar).
- "Yazıcıya gönderildi" Windows'a teslim demektir; kâğıdın ya da mürekkebin bittiğini program fark etmez.
- Windows'ta "Windows'un varsayılan yazıcımı yönetmesine izin ver" ayarı açıksa, hangi yolla basılırsa basılsın, basmak bizim yazıcıyı varsayılan yapar. Program ne ayarı değiştirir ne varsayılanı geri koyar; her zaman adla basar.
- Çıkış yolu: "Pencereyle yazdır", olağan yazdırma penceresi.

## Considered Options

- **Tarayıcının `window.print`'i.** Reddedildi. Varsayılan yazıcı seçili bir pencere açar ve bizim ayarlarımızı kullanmaz.
- **PDF sayfalarını resim yapmak (`Windows.Data.Pdf` ve `XpsDocumentWriter`).** Reddedildi. Çalışıyor, ama 300 dpi'de dosya 286 KB yerine 1911 KB ve yazı daha yumuşak. WebView2'de PDF basmak bir gün bozulursa yedek yoldur.
- **GDI ile basmak.** Reddedildi. Daha yavaş; başlangıç noktası basılabilir alanın köşesi olduğundan yazıcının kenar payını kendimiz düşmemiz gerekirdi.
- **Her işten sonra varsayılan yazıcıyı geri koymak.** Reddedildi. Bu davranış kişinin Windows ayarıdır; program adla bastığı için ona bağlı değildir.

## Consequences

- Epson L3250'de her kâğıt sayfasından birer tane basılıp ölçülmelidir: her kenarda en az 3 mm basılamayan şerit ve kendi ölçekleme seçenekleri vardır. Henüz denenmedi.
- Bir WebView2 güncellemesi yazdırmayı değiştirebilir.
