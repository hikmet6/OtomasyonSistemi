# Araştırma: masaüstü uygulamasının çalışma ortamı

Tarih: 2027-01-01. Kararlar: `sorular.md`. İşaretler: **[K]** kaynak böyle diyor, **[Ç]** benim çıkarımım. Denenmesi gerekenler "Kanıtlanmamış" altında.

## Önce: `sorular.md` ile çelişen ya da onu etkileyenler

1. **.NET 10, Windows 10 22H2 Home/Pro'yu resmen desteklemiyor.** S52 "ikisinde de çalışmalı": çalışması beklenir, destekli değildir (§1).
2. **İşyeri, tüketici ESU'yu kullanamaz.** Ticari ESU ücretli; Home sürümü için ticari yol görünmüyor (§2).
3. Hedef `net10.0-windows` yetmez; `net10.0-windows10.0.17763.0` gerekir (§4).
4. .NET 10'da WPF `BlazorWebView` içindeki denetim değişti; açık hata kayıtları var. S49'daki sekmeleri çok sayıda `BlazorWebView` ile yapmak riskli (§5).
5. WebView2'nin Ekim 2028'e kadar güncellenmesi doğrulandı (§3).

## 1. .NET 10 ve Windows 10 22H2

**Sonuç:** Listede yalnız Windows 10 LTSC/Enterprise var (21H2, 1809, 1607). 22H2 yok; ESU koşuluyla da yazılmamış. .NET 10 LTS desteği **14 Kasım 2028**'de biter.

- [K] Windows satırı: Windows 10 21H2 (E), 21H2 (IoT), 1809 (E), 1607 (E); Windows 11 sürümleri ayrıca. Dosyanın güncellenme tarihi 2026-09-28.
- [K] Yayıncısının desteği biten işletim sistemi sürümleri .NET tarafından "not tested or supported".
- [K] learn sayfası: Windows 10 desteği yalnız LTSC ve Enterprise sürümleriyle sınırlı.
- [K] Yaşam döngüsü belgesi: sürüm desteklenmez olunca test ve destek bırakılır.
- [Ç] Kurulumu ya da çalışmayı engelleyen bir kural kaynaklarda yok. "Desteklenmiyor" = yalnız orada görülen bir hata için Microsoft düzeltme sözü vermez. ESU bunu değiştirmez.
- [K] En güncel yama 10.0.16 (2026-12-08). Depo zaten 10.0.16 kullanıyor.

Kaynaklar:
- https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md (ve `supported-os.json`)
- https://learn.microsoft.com/en-us/dotnet/core/install/windows
- https://github.com/dotnet/core/blob/main/os-lifecycle-policy.md
- https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core

**Kanıtlanmamış:** Uygulamanın iki Windows 10 bilgisayarda açılıp çalışması. Önce küçük bir deneme programı kurulmalı.

## 2. Windows 10 22H2'nin kendisi

**Sonuç:** Destek 14 Ekim 2025'te bitti. Güvenlik güncellemesi yalnız ESU ile gelir. İki bilgisayar işyerinde olduğundan ticari ESU gerekir.

- [K] Home, Pro, Pro Education, Pro for Workstations: 22H2 son sürüm; destek 14 Ekim 2025'te bitti.
- [K] Tüketici ESU: güncellemeler **12 Ekim 2027**'ye kadar. Ücretsiz (PC ayarlarını eşitleyerek), 1.000 Rewards puanı ya da bir kez 30 USD. Yönetici hakkı olan Microsoft hesabı ister. Ticari kullanımda, etki alanına / Entra'ya bağlı ya da MDM'li cihazda kullanılamaz.
- [K] Ticari ESU: toplu lisans (Volume Licensing); 1. yıl cihaz başı 61 USD, her yıl iki katı, en çok 3 yıl. Yıllar birikimlidir: 2. yılda alan 1. yılı da öder. En az 1 lisans.
- [K] Yıl sonları: 13 Ekim 2026, 12 Ekim 2027, **10 Ekim 2028**. Ticari kapsam: Enterprise, Education ve ticari kullanımdaki Pro.
- [K] Etkinleştirme: 22H2 + KB5066791 ve KB5072653, yönetici hakkı, `slmgr.vbs` ile anahtar.
- [Ç] Bugün başlanırsa cihaz başı 61+122 = 183 USD (Ekim 2027'ye kadar), üçüncü yılla 427 USD. İki cihaz: 366 / 854 USD. Liste fiyatıdır; Türkiye'deki satıcı fiyatı farklı olabilir.
- [Ç] Home sürümü ticari kapsam listesinde yok; Home ise Pro'ya yükseltmek ya da donanım yenilemek gerekebilir.

Kaynaklar:
- https://learn.microsoft.com/en-us/lifecycle/products/windows-10-home-and-pro
- https://www.microsoft.com/windows/extended-security-updates
- https://learn.microsoft.com/en-us/windows/whats-new/extended-security-updates
- https://learn.microsoft.com/en-us/windows/whats-new/enable-extended-security-updates
- https://learn.microsoft.com/en-us/lifecycle/faq/extended-security-updates

**Kanıtlanmamış:** İki bilgisayarın sürümü (`winver`: 22H2, Home mu Pro mu); ESU kaydı olup olmadığı; Türkiye'de tek-iki lisans satan bayi.

## 3. WebView2 runtime

**Sonuç:** Windows 11'de işletim sisteminin parçası; Windows 10'da çoğu cihazda var ama garanti değil, kurulumda denetlenmeli. Windows 10 22H2'de **en az Ekim 2028**'e kadar güncellenir.

- [K] Yöneticili (elevated) çalıştırılırsa per-machine, değilse per-user kurulur; yönetici hakkı şart değil. Per-machine Edge Updater varsa per-user kurulum kendiliğinden per-machine olur.
- [K] Bootstrapper (~2 MB, indirip kurar, internet ister) ve Standalone Installer (çevrimdışı, tam). Sessiz kurulum: `/silent /install`.
- [K] Denetim: `EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}` altında `pv` (HKLM WOW6432Node ve HKCU) ya da API. .NET karşılığı `CoreWebView2Environment.GetAvailableBrowserVersionString`; `null` ise kurulu değil.
- [K] Evergreen kendini günceller; çalışan uygulama yeni sürümü yeniden başlayınca (ya da ortam yeniden kurulunca) alır: `NewBrowserVersionAvailable`.
- [K] Edge ve WebView2, 22H2'de en az Ekim 2028'e kadar güncellenir. Sayfadaki ESU cümlesi belirsiz ("ESU programı cihazların bu güncellemeleri almayı sürdürmesini gerektirir"); ESU kaydı koşulu açıkça yazılmamış.

Kaynaklar:
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution
- https://learn.microsoft.com/en-us/deployedge/microsoft-edge-support-lifecycle
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/

**Kanıtlanmamış:** Dört bilgisayarda kurulu olup olmadığı ve sürümü; güncellemenin engellenmiş olup olmadığı.

## 4. Paketler

**Sonuç:** `Microsoft.AspNetCore.Components.WebView.Wpf` **10.0.130** (MIT). En yeni kararlı `Microsoft.Web.WebView2` **1.0.4443.33** (BSD tarzı lisans, `LICENSE.txt`).

- [K] WPF paketi `net10.0-windows7.0` hedefli; `Microsoft.AspNetCore.Components.WebView` >= 10.0.0 ve `Microsoft.Web.WebView2` >= **1.0.4314.35** ister. NuGet'te 11.x de var; o .NET 11 içindir.
- [K] Resmi WPF eğitimi: .NET 10'da `WebView2CompositionControl`'e geçildiği için projeye Windows 10 sürümü eklenir: `net10.0-windows10.0.17763.0`.
- [K] WebView2, Windows 10 1709+ ve Windows 11'de çalışır.
- [Ç] Bu hedefle en düşük Windows 10 1809 (17763) olur; 22H2 ve 11 bunun üstünde.
- [Ç] Depo kuralı gereği sürümler `Directory.Packages.props`'a yazılır.

Kaynaklar:
- https://www.nuget.org/packages/Microsoft.AspNetCore.Components.WebView.Wpf/10.0.130
- https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4443.33
- https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/tutorials/wpf

**Kanıtlanmamış:** WebView2 1.0.4443.33 ile WPF 10.0.130'un birlikte derlenip çalışması (paket 4314.35 ile yayınlandı).

## 5. BlazorWebView davranışı

**Sonuç:** Tek pencere + tek `BlazorWebView` + sekmeler Razor içinde, en güvenli tasarım [Ç].

2027-01-01: Ölçümden sonra başka karar verildi: her sekme ayrı bir WebView2'dir, hazır `BlazorWebView` kullanılmaz (ADR 0036).

Statik dosyalar ve sayfa:
- [K] `HostPage` (genelde `wwwroot\index.html`) kök klasörü belirler; RCL dosyaları `_content/{PACKAGE ID}/...` yolundan gelir. Bilinmeyen noktalı iç adreste host sayfası döner.
- [K] Kaynak kodu: uygulama adresi `https://0.0.0.1` (eski `0.0.0.0` bir AppContext anahtarıyla); dosyalar exe yanındaki diskten okunur, istekler `WebResourceRequested` ile karşılanır.
- [Ç] `index.html` `blazor.webview.js` yükler. `app.css` ve `download.js` şimdi `Web.Client/wwwroot`'ta; `Web.Ui`'nin `wwwroot`'u yok, taşınmaları ya da kopyalanmaları gerekir.
- [Ç] Göreli `api/...` adresleri sunucuya değil `0.0.0.1`'e gider. Firma logosu (`<img src>`, `LogoAddress`) bu yüzden bozulur; `<img>` token de gönderemez.

JS interop:
- [K] Bileşenler .NET sürecinde doğrudan çalışır (WebAssembly yok); WebView ile yerel kanal üzerinden konuşur (`postMessage`). `IJSRuntime` aynı biçimde kullanılır.
- [K] WebView içindeki kod güvenilmez sayılmalı; oradan gelen olay ve çağrılar doğrulanmalı.

Denetim, süreç, klasör:
- [K] Aynı user data folder'ı kullanan denetimler tarayıcı sürecini paylaşır; ayarları aynı olmalı, yoksa ikincisi oluşturulamaz.
- [K] Kaynak kodu: WPF'de varsayılan klasör `%LocalAppData%\{EntryAssembly}.WebView2`; `BlazorWebViewInitializing` içinde `UserDataFolder`, `BrowserExecutableFolder`, `EnvironmentOptions` verilir.
- [K] Her sayfa bağlamı kendi DI scope'unu açar (`PageContext`). [Ç] İki `BlazorWebView`, scoped servisleri (oturum durumu vb.) paylaşmaz; paylaşılacaksa singleton gerekir.

Airspace ve .NET 10 sorunları:
- [K] WPF'de her HWND kendi bölgesine sahiptir; WPF içeriği onun üstüne çizilemez.
- [K] .NET 10 WPF `BlazorWebView` artık `WebView2CompositionControl` kullanır (görüntü yakalama ile çizer; daha düşük kare hızı olabilir, DRM içerik sorunlu). [Ç] Klasik airspace sorunu bu denetimde beklenmez.
- [K] dotnet/maui açık kayıtları: #32812 pencere boyutlandırırken titreme/boş ekran, #35494 görüntü yenilenmiyor (çok denetimli), #35496 iç içe denetim kapanırken çökme (Server 2019, build 17763), #36128 10.0.x'te sürükleme/olay yavaşlığı, #39658 RDP / yazılım çiziminde boşta CPU. Denetimi geri çevirecek bir ayar kaynak kodunda yok.

Bağlantı, hata, dosya:
- [K] Dış bağlantılar (farklı host ya da `target="_blank"`) varsayılan tarayıcıda açılır; `UrlLoading` ile `OpenExternally`, `OpenInWebView`, `CancelLoad` seçilir. Varsayılanı değiştirmek önerilmez.
- [K] Yakalanmayan hatalar: WPF için `AppDomain.CurrentDomain.UnhandledException`.
- [K] İndirme: `DownloadStarting` ele alınmazsa varsayılan indirme penceresi görünür; `Handled`, `Cancel`, `ResultFilePath` ile yönetilir.
- [Ç] Teklif PDF'i `window.open('')` ile yeni sekme açıyor; BlazorWebView yeni pencereyi dış tarayıcıya yollar, bu akış çalışmaz. Masaüstü kendi `IFileDownloader`'ını yazmalı (kaydetme penceresi, PDF görüntüleme).
- [Ç] `InputFile` Windows'un dosya seçme penceresini açar (resmi bir cümle bulmadım).

Kaynaklar:
- https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/ (`static-files`, `routing`, `security/security-considerations`)
- https://github.com/dotnet/maui/tree/10.0.130/src/BlazorWebView/src
- https://github.com/dotnet/aspnetcore/blob/release/10.0/src/Components/WebView/WebView/src/PageContext.cs
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/process-model ve `.../user-data-folder`
- https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.wpf.webview2compositioncontrol
- https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/technology-regions-overview
- https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.downloadstarting
- https://github.com/dotnet/maui/issues/32812 (ve 35494, 35496, 36128, 39658)

**Kanıtlanmamış:** Dört bilgisayarda titreme, CPU, sürükle-bırak (MudBlazor), açılır pencereler, Türkçe klavye ve odak; `InputFile`, indirme ve PDF akışı.

## 6. Self-contained yayın

**Sonuç:** Self-contained uygun. Trimming yok. **Evet: çalışma zamanı güvenlik düzeltmesi yalnız yeniden yayınlayınca gelir.**

- [K] Self-contained yayın .NET'i pakete koyar ve makinedeki yeni yamaya geçmez; yeni yama için yeniden yayın gerekir. `publish`, kullanılan SDK'nın bildiği en yeni yamayı alır.
- [K] WPF trimming ile uyumsuz; .NET SDK'da kapalı.
- [K] Single-file mümkündür; yerel kitaplıklar için `IncludeNativeLibrariesForSelfExtract`. `Assembly.Location` boş döner.
- [K] Kaynak kodu: `BlazorWebView` bu durumda `AppContext.BaseDirectory`'ye düşer.
- [Ç] `wwwroot` içerik dosyaları exe yanında ayrı kalır; tek dosyanın kazancı azdır. Klasör yayını + kurulum paketi yeterli. Trimming ve AOT kullanılmaz.
- [Ç] Aylık .NET yamasında SDK güncellenip yeniden yayınlanmalı; kendini güncelleme bunu dağıtır. Framework-dependent seçilirse yama Microsoft Update ile gelir, ama her bilgisayara .NET Desktop Runtime kurulur.

Kaynaklar:
- https://learn.microsoft.com/en-us/dotnet/core/deploying/
- https://learn.microsoft.com/en-us/dotnet/core/deploying/runtime-patch-selection
- https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities
- https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview

**Kanıtlanmamış:** Yayın boyutu, açılış süresi, Windows 10'da ek bağımlılık gerekip gerekmediği.

## 7. Kimlik doğrulama ve güvenlik

**Sonuç:** Token .NET tarafında tutulur, WebView'a verilmez; diskte DPAPI `CurrentUser` ile şifrelenir. .NET SignalR istemcisi token'ı başlıkta yollar; query string yalnız tarayıcı içindir.

- [K] Blazor Hybrid: parola/token gibi veriler WebView bağlamında saklanmamalı, JavaScript'e geçirilmemeli; kimlik akışı yerel tarafta yapılmalı. Token saklamak için kimlik sağlayıcının kendi yöntemi önerilir; Windows için DPAPI'yi adıyla **önermez**.
- [K] DPAPI: `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)` yalnız aynı Windows kullanıcısı çözer; paket `System.Security.Cryptography.ProtectedData`.
- [Ç] S53 hızlı kullanıcı değiştirmede herkes aynı Windows hesabını kullanıyorsa DPAPI uygulama kullanıcılarını birbirinden ayırmaz.
- [K] `AccessTokenProvider` her HTTP isteğinden önce çağrılır; yenileme orada yapılır. .NET istemcisi `Authorization` başlığı kullanır.
- [K] Tarayıcı WebSocket/SSE'de başlık ekleyemediği için token `access_token` query string'inde gider. Sunucu bunu `JwtBearerEvents.OnMessageReceived` içinde, yalnız hub yolu için okur.
- [K] Query string sunucu günlüklerine düşebilir; HTTPS şart, `access_token` günlükten çıkarılmalı.
- [K] Bağlantı kurulunca kullanıcı önbelleğe alınır; yetki değişikliği kendiliğinden yansımaz. Depoda ADR 0014 bunu kesme ile çözüyor.
- [Ç] Depo bugün yalnız çerez kullanıyor (ADR 0004 "masaüstü gelince token eklenir"). .NET istemcisi için `OnMessageReceived` gerekmez; `ILiveAccess.IdentifyAsync` token kimliğini okumalı.

Kaynaklar:
- https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/security/
- https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/security/security-considerations
- https://learn.microsoft.com/en-us/dotnet/standard/security/how-to-use-data-protection
- https://learn.microsoft.com/en-us/aspnet/core/signalr/authn-and-authz?view=aspnetcore-10.0
- https://learn.microsoft.com/en-us/aspnet/core/signalr/security

**Kanıtlanmamış:** Token türü ve ömrü (tasarım kararı); Caddy arkasında başlıklı WebSocket; uyku/ağ kopması sonrası yeniden bağlanma.
