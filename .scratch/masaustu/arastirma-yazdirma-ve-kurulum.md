# Masaüstü uygulaması: yazdırma ve kurulum araştırması

Tarih: 2027-01-01. "Kaynak" bir sayfanın söylediğidir, "Çıkarım" benim yorumumdur, "Kanıtlanmamış" gerçek bilgisayar ve yazıcıda denenmelidir.

## Önce bilinmesi gereken üç şey

1. .NET 10'un desteklenen işletim sistemi listesinde Windows 10 22H2 yok. Windows 10 için yalnız 21H2 (E), 21H2 (IoT), 1809 (E), 1607 (E) yazıyor. Çıkarım: Home/Pro 22H2'de büyük olasılıkla çalışır, ama Microsoft desteği yoktur. https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md
2. Edge ve WebView2 Runtime, Windows 10 22H2'de en az Ekim 2028'e kadar güncellenecek. https://learn.microsoft.com/en-us/deployedge/microsoft-edge-supported-operating-systems
3. Microsoft Artifact Signing (imza hizmeti) Türkiye'deki bir işletmeye açık değil (bkz. bölüm 6).

## 1. HTML'i pencere sormadan yazdırma (WebView2)

**Sonuç:** `CoreWebView2.PrintAsync` kullanılır; mevcut HTML yazdırma sayfaları korunur. Kağıt boyu ve kenar boşluğu ayarlarda açıkça verilmeli, çünkü varsayılan A4 değildir.

- Sürüm: SDK 1.0.1518.46 ile geldi. Ayar sınıfı ve `PrintToPdfAsync` daha eskidir (1.0.1020.30). Çıkarım: güncel Evergreen Runtime yeterlidir.
- Ayarlar: `PrinterName` (boşsa varsayılan yazıcı), `MediaSize` (`Custom` ise `PageWidth`/`PageHeight`, inç), `MarginTop/Bottom/Left/Right`, `Orientation`, `ScaleFactor` (0.1-2.0), `ShouldPrintBackgrounds`, `ShouldPrintHeaderAndFooter`, `ShouldPrintSelectionOnly`, `Copies` (1-999), `Collation`, `ColorMode`, `Duplex`, `PagesPerSide`, `PageRanges`.
- Varsayılanlar: 8.5 x 11 inç (Letter), kenarlar 1 cm, dikey, ölçek 1.0, arka plan ve üst/alt bilgi kapalı.
- Durumlar: `Succeeded`, `PrinterUnavailable` (yazıcı yok, çevrimdışı veya hatalı), `OtherError`. Geçersiz ayar `ArgumentException` fırlatır.
- `Succeeded` anlamı: belge yalnız "yazıcıya yazdırma bitince tamamlanır" diyor. Çıkarım: bu, Windows kuyruğuna teslim demektir; kağıdın çıktığını garanti etmez.
- Aynı anda iki iş: bir WebView2'de tek yazdırma yürür; ikincisi (`PrintAsync`/`PrintToPdf*`) istisna fırlatır. Uygulama sıraya koymalı.
- `PrintToPdfAsync` dosyaya, `PrintToPdfStreamAsync` akışa PDF üretir; akış sürümünde `PrinterName`, `Copies`, `MediaSize` gibi yazıcı ayarları yok sayılır.
- CSS `@page`: resmi belgede WebView2 ayarlarıyla hangisinin kazandığı yazmıyor.
- İlgili GitHub kayıtları: #5577 (PDF yazdırınca boş sayfa, açık), #3779 (aynı sorunun eskisi), #5499 (bir Runtime güncellemesinden sonra PDF `PrintAsync` `OtherError`, Runtime'da düzeltildi), #5561 (PDF'te `ScaleFactor` etkisiz, 152.0.4176.0'da düzeltildi), #3717 (`PageWidth` için `MediaSize = Custom` gerekiyor), #5441 (koyu temada basım, açık). Adres: `https://github.com/MicrosoftEdge/WebView2Feedback/issues/<no>`
- Çıkarım: Runtime kendiliğinden güncellendiği için yazdırma bir gün bozulabilir; her zaman `ShowPrintUI` yedek düğmesi olmalı. `window.print()` yerine `Web.Ui` içinde bir yazdırma arayüzü (tarayıcıda `window.print()`, masaüstünde `PrintAsync`) gerekir.

Kaynaklar:
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/how-to/print
- https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.printasync
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/win32/icorewebview2printsettings
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/win32/icorewebview2printsettings2
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/win32/icorewebview2_16

Kanıtlanmamış:
- `@page { size: A4; margin: 12mm }` (`A4Page.razor`) ve etiket sayfasındaki `margin: 0` (`LabelPrintPage.razor`) `PrintAsync` ile aynı sonucu veriyor mu; çift kenar boşluğu veya ikinci boş sayfa var mı.
- Görünmeyen veya küçültülmüş pencerede yazdırma.
- Yazıcı kapalıyken ve kağıt yokken dönen durum.

## 2. Sunucudan gelen PDF'i sessiz yazdırma

**Sonuç:** PDF'i WebView2 ile değil, Windows'un `Windows.Data.Pdf` API'siyle sayfa sayfa resme çevirip WPF `XpsDocumentWriter` ile yazdırın. Ek kütüphane ve lisans gerekmez.

**Not (2027-01-01):** ölçüm tersine karar verdirdi, bkz. ADR 0037.

- WebView2 yolu: PDF gösterilip `PrintAsync` çağrılabiliyor, ama #5577 (boş sayfa) açık; #3779'da PDF yüklenmeden basma sorunu anlatılıyor. Riskli.
- `PdfDocument` Windows 10 10240'tan beri var; `PdfPage.RenderToStreamAsync(stream, PdfPageRenderOptions)` sayfayı resme çevirir.
- WinRT çağrısı için TFM `net10.0-windows10.0.19041.0` gibi sürümlü olmalı; yalnız `net10.0-windows` yetmez.
- Basım: `XpsDocumentWriter` (WPF içinde, ek paket yok). XPS sürücüsü değilse WPF içeriği kendisi GDI'ya çevirir. Diğer yol `System.Drawing.Printing` (`System.Drawing.Common` paketi, MIT, ücretsiz).
- Önerilmeyenler: PdfiumViewer (Apache 2.0, 2019'dan beri arşivde), PDFtoPrinter (NuGet sayfasında lisans yazmıyor; harici exe'ye dayanır).

Kaynaklar:
- https://learn.microsoft.com/en-us/uwp/api/windows.data.pdf.pdfdocument
- https://learn.microsoft.com/en-us/uwp/api/windows.data.pdf.pdfpage.rendertostreamasync
- https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/winrt-apis-desktop-apps
- https://learn.microsoft.com/en-us/dotnet/desktop/wpf/documents/printing-overview
- https://github.com/pvginkel/PdfiumViewer
- https://www.nuget.org/packages/PDFtoPrinter
- https://www.nuget.org/packages/System.Drawing.Common

Kanıtlanmamış:
- Sunucunun ürettiği teklif PDF'inde Türkçe harfler, ince çizgiler ve logo; hangi çözünürlük (öneri: 300 dpi ile başlayın), iş boyutu ve hız.

## 3. WPF yazdırma API'si (yazıcı ve kağıt seçimi)

**Sonuç:** Her bilgisayarda yazıcı adı bir kez seçilip yerelde saklanır; basarken kuyruk aranır, `PrintTicket` içinde A4 verilir, basılabilir alan yazıcıdan okunur.

- `LocalPrintServer.GetPrintQueues()` yazıcıları listeler.
- `PrintQueue.GetPrintCapabilities()` yetenekleri verir; `PrintTicket.PageMediaSize` için `PageMediaSizeName.ISOA4` vardır.
- `XpsDocumentWriter.Write(..., printTicket)` pencere açmadan kuyruğa gönderir.
- Durum: `IsOffline`, `IsNotAvailable`, `IsInError`, `IsOutOfPaper`; okumadan önce `Refresh()` çağrılmalı.
- `System.Printing` Windows servisi ve ASP.NET içinde desteklenmez (masaüstünde sorun değil).
- `PrintCapabilities.PageImageableArea` basılabilir alanı 1/96 inç biriminde verir; sürücü bildirmezse `null` olur.
- Çıkarım: kayıtlı ad listede yoksa kullanıcıya yeniden seçtirin; sessizce varsayılan yazıcıya basmayın.

Kaynaklar:
- https://learn.microsoft.com/en-us/dotnet/desktop/wpf/documents/printing-overview
- https://learn.microsoft.com/en-us/dotnet/api/system.printing.printqueue
- https://learn.microsoft.com/en-us/dotnet/api/system.printing.printcapabilities.pageimageablearea
- https://learn.microsoft.com/en-us/dotnet/api/system.printing.pagemediasizename

Kanıtlanmamış:
- `IsOffline` Wi-Fi'li L3250 kapalıyken gerçekten `true` oluyor mu (ağ ve USB için ayrı deneyin).

## 4. Epson L3250

**Sonuç:** A4 kenarsız basılamaz; her kenarda en az 3 mm boşluk kalır. Çift taraflı yalnız elle yapılır, uygulama tek taraflı basmalı.

- Kenar boşluğu: en az 3 mm (tek yaprak). Üstte 41 mm, altta 37 mm'lik bölgelerde kalite düşebilir (kenarlıklı basım).
- Kenarsız: yalnız fotoğraf kağıdında, 10 x 15 cm'ye kadar (4 x 6 inç).
- Çift taraflı: "Manual"; sürücü bir yüzü basıp kağıdı çevirmenizi ister.
- Bağlantı: USB, Wi-Fi, Wi-Fi Direct. Ürün sayfası modeli "artık satılmıyor" gösteriyor.
- Sürücü: kullanım kılavuzu Windows 11 ve 10 adımlarını içeriyor (AB ürün sayfasındaki işletim sistemi listesi eskidir, Windows 11 yazmaz).
- Açılabilecek pencereler: EPSON Status Monitor 3 (Maintenance > Extended Settings; mürekkep/kağıt izleme), "Epson Special Offers" reklam penceresi (her basımda görülebilir; Monitoring Preferences > "Display Epson Offers" kapatılır), mürekkep pedi ömrü uyarısı.
- Çıkarım: sessiz basımda bile bu pencereler açılabilir; 4 bilgisayarda kurulumda bir kez ayarlayın. Status Monitor'ü kapatmak uyarıları azaltır ama sorun bildirimini de keser.

Kaynaklar:
- https://files.support.epson.com/docid/cpd6/cpd60185/source/specifications/references/l3250/spex_printable_area_spc_l3250.html
- https://files.support.epson.com/docid/cpd6/cpd60185.pdf (kullanım kılavuzu)
- https://www.epson.eu/en_EU/products/printers/inkjet/consumer/ecotank-l3250/p/30226
- https://www.epson.eu/en_EU/support/sc/epson-l3250/s/s2058 (sürücü indirme)

Kanıtlanmamış:
- A4 etiket sayfasında kenar etiketleri kesiliyor mu, ölçek kayıyor mu (cetvelle ölçün).
- Windows 10 ve 11'de güncel sürücü sürümü; sessiz basımda hangi pencerelerin çıktığı.

## 5. Kurulum ve kendini güncelleme

**Sonuç:** Velopack. Ücretsiz (MIT), yönetici istemeden kullanıcıya kurar, kendi HTTPS sunucumuzdan güncellenir.

| Seçenek | Yönetici | İmza | Not |
|---|---|---|---|
| Velopack | Gerekmez | Zorunlu değil | Delta, sağlama denetimi, WebView2 ve .NET kurabilir |
| ClickOnce | Gerekmez | Zorunlu değil, imzasızda onay penceresi | .NET için MSBuild ve `.pubxml` gerekir (`dotnet publish` anlatılmıyor); `dotnet-mage` |
| MSIX + App Installer | Kendi sertifikada bir kez gerekir | Zorunlu ve güvenilir | `ms-appinstaller:` bağlantısı kapalı; dosya indirilip açılır |
| Kendi çözümümüz | Tasarıma bağlı | - | Çalışan exe'yi değiştirme, yarım indirme, geri dönüşü kendimiz yazarız; gereksiz |

Velopack ayrıntıları:
- Son kararlı sürüm 1.2.161 (2026-09-29). `vpk` aracı (`dotnet tool install -g vpk`) ile kütüphane sürümü aynı olmalı.
- WPF'de `Main` içinde ilk satır `VelopackApp.Build().Run()` olmalı (`App.xaml` derleme eylemi `Page` yapılır).
- Paketleme: `dotnet publish -c Release -r win-x64 --self-contained -o publish`, sonra `vpk pack --packId ... --packVersion ... --packDir publish --mainExe ...`.
- Üretilenler: `<id>-Setup.exe`, `-full.nupkg`, `-delta.nupkg` (önceki sürüm varsa), `-Portable.zip`, `releases.win.json`, `assets.win.json`, `RELEASES` (eski).
- Kurulum yeri `%LocalAppData%\<packId>`; `current` klasörü her güncellemede tamamen değişir. Ayarlar dışarıda tutulmalı.
- WebView2 kullanıcı veri klasörü varsayılan olarak exe'nin yanındadır; `%LocalAppData%` altında ayrı bir klasör verilmeli.
- Güncelleme: `CheckForUpdatesAsync`, `DownloadUpdatesAsync`, `ApplyUpdatesAndRestart`; açılışta bekleyen paket kendiliğinden uygulanabilir. Sürüm düşürme ayrıca açılmadıkça yapılmaz.
- Hata: boyut ve SHA256 (yoksa SHA1) tutmazsa `ChecksumFailedException`; delta uygulanamazsa tam paket iner; 10'dan fazla delta birikirse tam paket iner; yarım indirme `.partial` dosyasında sürer; kilit alınamazsa `AcquireLockFailedException`.
- Ön koşullar: `--framework webview2` (self-contained değilse ek olarak `net10.0-x64-desktop`). Ön koşul kurulumunun yönetici isteyip istemediği belgede yazmıyor.
- Özel akış: `SimpleWebSource`'ta başlık parametresi yok, ama özel `IFileDownloader` alır ve onun yöntemleri `headers` (ör. `Authorization`) kabul eder; ya da `IUpdateSource` yazılır.

Öneri (çıkarım): self-contained yayın; açılışta kısa zaman aşımlı denetim, sunucuya ulaşılamazsa program yine açılsın; uygulama açıkken kendiliğinden yeniden başlatmasın.

Kaynaklar:
- https://docs.velopack.io/getting-started/csharp
- https://docs.velopack.io/packaging/overview , /packaging/installer , /packaging/bootstrapping
- https://docs.velopack.io/integrating/overview , /integrating/update-sources , /integrating/preserved-files
- https://github.com/velopack/velopack (`src/lib-csharp/UpdateManager.cs`, `Sources/SimpleWebSource.cs`, `Sources/IFileDownloader.cs`)
- https://www.nuget.org/packages/Velopack
- https://learn.microsoft.com/en-us/visualstudio/deployment/clickonce-security-and-deployment
- https://learn.microsoft.com/en-us/visualstudio/deployment/clickonce-deployment-dotnet
- https://learn.microsoft.com/en-us/windows/msix/app-installer/app-installer-file-overview
- https://learn.microsoft.com/en-us/windows/msix/package/signing-package-overview
- https://learn.microsoft.com/en-us/windows/msix/package/create-certificate-package-signing
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/user-data-folder

Kanıtlanmamış:
- Standart (yönetici olmayan) kullanıcıda Setup.exe ve WebView2 ön koşulu; antivirüsün `Update.exe`'yi engellemesi; güncelleme sırasında elektrik kesilmesi.
- Aynı bilgisayarda iki Windows hesabı varsa her hesap ayrı kurulum ister (çıkarım).

## 6. İmzalama

**Sonuç:** 4 bilgisayar için sertifika almayın; ilk kurulumu yerinde, elle yapın. Önce Windows 11 bilgisayarlarda Smart App Control durumuna bakın; açıksa imzasız program çalışmayabilir.

SmartScreen:
- İmzasız indirilen dosyada "Windows protected your PC" çıkar; kullanıcı "Run anyway" seçmelidir (pencerede önce "More info" çıkar: bu kısım çıkarım). Kurum ilkesi bunu kapatabilir. Her yeni sürüm sıfırdan itibar toplar.
- Kendinden imzalı sertifika: imzasızla aynı davranış. 4 bilgisayara elle kurmak MSIX kurulumunu mümkün kılar (`LocalMachine\TrustedPeople`, yönetici), SmartScreen ve Smart App Control için yardım ettiğine dair kaynak yok.
- SmartScreen internetten inen dosyaları denetler; ağ paylaşımındaki dosyalarda korumaz. İnternet işareti (Mark of the Web) yalnız NTFS'te durur; FAT32/exFAT USB'ye kopyalanınca kaybolur. İşaretsiz dosyada uyarı çıkmaması çıkarımdır (kaynak Microsoft mühendisinin blogu, resmi belge değil).
- Çıkarım: Velopack güncellemeleri tarayıcıdan inmediği için SmartScreen penceresi beklenmez.

Smart App Control (Windows 11):
- İndirilen olsun olmasın tüm çalıştırılabilir dosyaları denetler. Bilinmeyen ve imzasız kodu engeller.
- Tek uygulamaya izin verme yolu yok; ya tamamen kapatılır ya da program güvenilir bir sertifikayla imzalanır (Microsoft Trusted Root Program).
- Güncel Windows güncellemeleriyle temiz kurulum olmadan yeniden açılabilir; isteğe bağlı tanılama verisi kapalıysa sıfırlama gerekir.
- Genellikle kendiliğinden açılır; "Değerlendirme" modunda kalıp sonra açılabilir. Durum: Windows Güvenliği > Uygulama ve tarayıcı denetimi.
- Çıkarım: Windows 10'da yoktur.

Maliyet:
- Artifact Signing: ayda 9,99 USD'den başlar. Genel güven sertifikası yalnız ABD, Kanada, AB, Birleşik Krallık, Avustralya, Yeni Zelanda, Japonya, Güney Kore, Singapur, İsviçre, Norveç, İsrail kuruluşlarına; bireyler yalnız ABD ve Kanada. Türkiye yok.
- OV sertifika (SSL.com): 1 yıl 129 USD; anahtar için YubiKey +379 USD ya da ayrıca ücretli eSigner bulut aboneliği. Türkiye'den başvuru koşulu sayfada yazmıyor.
- OV veya EV uyarıyı hemen kaldırmaz; Microsoft EV'nin artık ayrıcalığı olmadığını yazıyor. İmzalıda yayıncı adı görünür, itibar haftalar ve yüzlerce kurulum isteyebilir. Velopack belgesindeki "anında itibar" cümlesi bununla çelişir; Microsoft'u esas alın.

Kaynaklar:
- https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation
- https://learn.microsoft.com/en-us/windows/security/operating-system-security/virus-and-threat-protection/microsoft-defender-smartscreen/
- https://support.microsoft.com/en-us/windows/smart-app-control-frequently-asked-questions-285ea03d-fa88-4d56-882e-6698afdb7003
- https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/overview
- https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart
- https://www.ssl.com/products/software-integrity/code-signing/ov/
- https://docs.velopack.io/packaging/signing
- https://textslashplain.com/2016/04/04/downloads-and-the-mark-of-the-web/

Kanıtlanmamış:
- İki Windows 11 bilgisayarda Smart App Control durumu (ilk bakılacak şey).
- Açıksa imzasız `Setup.exe`, `Update.exe` ve DLL'lerin davranışı.

## 7. Güncelleme güvenliği

**Sonuç:** İmzasız paketlerde tek koruma HTTPS ve sunucunun güvenliğidir. Sunucuyu ele geçiren 4 bilgisayarda kod çalıştırır. Akış dosyasını kendi anahtarımızla imzalamayı ekleyin.

- Velopack indirilen paketin boyutunu ve SHA256'sını akış dosyasındaki değerle karşılaştırır. Bu değer aynı sunucudan gelir: bozulmayı yakalar, sahteciliği yakalamaz (çıkarım). İncelenen `UpdateManager.cs` bölümünde imza denetimi görülmedi.
- Öneri (çıkarım): `releases.win.json` yayın bilgisayarında ECDSA anahtarıyla imzalanır; uygulamadaki `IUpdateSource` açık anahtarla doğrular, geçmezse güncellemez. Akıştaki SHA256 paketleri de kapsar. Özel anahtar sunucuda durmaz.
- Ayrıca: sürüm dosyalarını API dağıtımından ayrı, yalnız yükleme yetkili kullanıcıyla koyun; sürüm düşürmeyi kapalı bırakın; akış adresi yalnız HTTPS olsun. İlk kurulum dosyasını yayın bilgisayarından elle taşıyın.
- Akışı token ile korumak kimin indirebileceğini sınırlar, dosyanın gerçekliğini kanıtlamaz.

Kaynaklar:
- https://github.com/velopack/velopack/blob/master/src/lib-csharp/UpdateManager.cs
- https://docs.velopack.io/integrating/update-sources

Kanıtlanmamış:
- İmzalı akış doğrulaması delta ve tam güncellemede çalışıyor mu; değiştirilmiş akış ve değiştirilmiş paket reddediliyor mu (test yazılabilir).
- `Update.exe`'nin kendisinin ek bir imza denetimi yapıp yapmadığı incelenmedi.
