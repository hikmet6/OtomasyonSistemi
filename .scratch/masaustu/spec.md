# Masaüstü uygulaması

## Amaç

Dört Windows bilgisayarda (2 Windows 10, 2 Windows 11) çalışan bir uygulama olsun: uygulama içi sekmeler; yazdırma olağan yazdırma penceresiyle. Ekranlar web'dekilerle aynıdır. Web yedek olarak açık kalır. İnternet gerekir.

Kaynaklar: sahip kararları `sorular.md`, araştırma `arastirma-calisma-ortami.md` ve `arastirma-yazdirma-ve-kurulum.md`, ölçümler `olcum-sekme-ve-yazdirma.md`, kararlar `docs/adr/0004`, `0014`, `0034`, `0035`, `0036`, `0037`, terimler `GLOSSARY.md`.

## Sahip kararları (2027-01-01)

| Soru | Karar |
|---|---|
| İşletim sistemi | Yalnız Windows (şimdilik) |
| S48 | İnternetsiz çalışma yok |
| S49 | Uygulama içi sekmeler ve pencere sormadan yazdırma; klavye kısayolu istenmedi. Pencere sormadan yazdırma sonraya bırakıldı |
| S50 | Epson L3250 (A4); etiket yazıcısı yok |
| S51 | Barkod okuyucu şimdilik yok |
| S52 | 4 bilgisayar: 2 Windows 10, 2 Windows 11; hepsinde çalışmalı |
| S53 | Hızlı kullanıcı değiştirme var |
| S54 | Web açık kalır |
| S55 | CRM'den sonra |
| Görünüm | DIA benzeri düzen; sahibin verdiği ekran görüntüsü referanstır. Logosu, metni ve çizimleri kopyalanmaz |

## Mimari

| Proje | Hedef | İçerik |
|---|---|---|
| `src/Web/Otomasyon.Web.Http` | `net10.0` | `Web.Client`'tan taşınan tipli API istemcileri (`ApiHttp`, bütün `Http*Client`'lar, `SessionExpiryHandler`, SignalR taşıması). Davranış değişmez; tarayıcı ve masaüstü aynı kopyayı kullanır |
| `src/Desktop/Otomasyon.Desktop.Core` | `net10.0`, WPF yok | Oturum ve token ile giriş istemcisi, çalışma alanı ve sekme modeli, canlı bağlantı paylaşımı, ayar modeli, firma logosunun okunması |
| `src/Desktop/Otomasyon.Desktop` | `net10.0-windows`, `EnableWindowsTargeting` | WPF pencereleri, kendi WebView2 sekmelerimiz, DPAPI, güncelleme (denetim, imza, yeniden başlatma kararı), dosya pencereleri, günlük |
| `tests/Otomasyon.Desktop.Tests` | `net10.0-windows` | `Desktop.Core` ve WPF projesinin testleri |

- `Web.Client`'ta kalanlar: yönlendirici, çerezli `AuthenticationStateProvider`, JS uyarlamaları, `wwwroot`.
- SignalR istemci paketi yalnız `Web.Http`'dedir.
- Mimari kuralları: `Desktop*` yalnız `Web.Ui`, `Web.Http`, `Contracts`, `SharedKernel` ve `Desktop.Core`'a başvurur. `src` altında hiçbir şey `Desktop*`'a başvurmaz. Yalnız `Otomasyon.Desktop` Windows'u hedefler. API host'u ona başvurmaz. Sunucunun veri paketleri masaüstüne girmez.

## Giriş ve cihaz

Ayrıntı: ADR 0034.

- Masaüstü ayrı kapıdan girer: `POST /api/auth/desktop/login` ve `.../logout`. Çerezli giriş ve çerez ayarları değişmez. `GET /api/auth/me` ikisine de hizmet eder.
- Oturum token'ı yalnız programın belleğindedir: her açılışta şifre sorulur.
- Cihaz token'ı bu bilgisayarda DPAPI (`CurrentUser`) ile, uygulamanın veri klasöründe saklanır.
- Her bilgisayar bir kez yönetici onayından geçer. Masaüstü kapısından kaydolan cihaz baştan "Masaüstü uygulaması" türündedir; onay bu türü değiştiremez ve tarayıcıya veremez.
- Yönetici, bekleyen cihazın hangi bilgisayar olduğunu kullanıcı aracısından görür: `Otomasyon-Masaustu/<sürüm> (Windows <sürüm>; <bilgisayar adı>)`.
- Yeniden deneme için tutulan şifre (onay bekleyen cihaz, ulaşılamayan sunucu) 5 dakika sonra unutulur ve yalnız yazıldığı sunucuya gider. Giriş ekranı sunucunun adresini gösterir; paketin adresinden başkaysa uyarır.
- Hız sınırı, kilitleme, işyeri ağı, kanal için giriş izni, günlük satırları ve Türkçe ret sözleri çerezli girişle ortaktır.

## Çalışma alanı ve hızlı kullanıcı değiştirme

- Bir çalışma alanı = giriş yapmış bir kişi: oturumu, canlı bağlantısı, açık sekmeleri.
- Bu bilgisayarda giriş yapmış kullanıcı adları hatırlanır (yalnız ad); listeden silinebilir (en çok 10 ad).
- "Kullanıcı değiştir" hatırlanan adlarla giriş ekranını açar; ad seçilince yalnız şifre istenir.
- Öbür kişinin çalışma alanı gizli ve kilitli kalır; canlı bağlantısı durur. Dönmek için o kişinin şifresi istenir; aynı sekmeler görünür.
- Dönüş yeniden giriştir (yeni token, eskisi silinir); bilgisayarda yerel kilit açma yoktur.
- En çok 3 çalışma alanı. Çıkış yapmak birini kapatır; kaydedilmemiş değişiklik varsa sorar.
- Oturum biterse (401) çalışma alanı "Oturumunuz sona erdi" ile kilitlenir; aynı kişi yeniden girince aynı sekmelerle sürer.

## Sekmeler

- Çerçeve yerel WPF'dir. Her sekme ayrı bir WebView2 ve bir DI scope'udur.
- Menü (`ScreenCatalog`, izinler) ekranı bir sekmede açar; ekran açıksa o sekmeye gider. Ctrl ya da orta tık, veya sekmenin menüsü, bir tane daha açar.
- Sekme içindeki bağlantı sekmede kalır. `target=_blank`, Ctrl ve orta tık uygulamada yeni sekme açar. Dış adresler bilgisayarın tarayıcısında açılır.
- "Ana Sayfa" hep açıktır, ilk sıradadır, kapatılamaz ve yerinden gitmez: oradan seçilen ekran kendi sekmesinde açılır.
- Son sekmeden sonraki "+" ana sayfa görünümlü yeni bir sekme açar; orada seçilen ekran o sekmede açılır, başka sekmede açık olsa da.
- Sekme adı sayfa başlığından gelir. Kapatırken o sekmenin `UnsavedChanges`'ı sorar; "Stok Giriş", "Stok Çıkış", "Raf Taşı / Düzelt" ve "Yeni sipariş" ekranları, ürün, miktar ya da müşteri/tedarikçi girilip kaydedilmediyse web'de de sorar; yalnız not, gerekçe, tarih ya da raf yazılmışsa sormaz.
- Çalışma alanı başına en çok 12 sekme.
- Gizli sekme canlı sinyal almaz; yeniden gösterilince, sinyal kaçırdıysa, bir kez "yeniden oku" alır (`ILiveTransport.Resumed`).
- Çalışma alanı başına tek hub bağlantısı vardır; sekmeler paylaşır. Her olay ve ortak ekranların zamanlayıcıları ekranlara arayüz iş parçacığında ulaşır (arayüz iş parçacığının `TimeProvider`'ı).

Sekmeleri Blazor'a hazır `BlazorWebView` denetimi değil, kendi küçük host'umuz `TabView` bağlar (ADR 0036). Gizli sekme yüklü kalır: yalnız gizlenir, askıya alınmaz, bellek hedefi düşürülür (ADR 0036).

## Görünüm

Sahibin verdiği DIA ekran görüntüsünden düzen ve sıklık alınır; logosu, metni, çizimleri ve renkleri alınmaz. Renkler kendi lacivert tonlarımız, simgeler Material'dır (ana sayfada iki tonlu olanlar).

**Pencere**

- En solda tam boy, dar, koyu şerit: üstte firma logosu (yoksa adının baş harfleri; adın tamamı üzerine gelince görünür), altında "Menü", "Bildirimler" (okunmamış bildirim sayısıyla) ve "Görevler" (bekleyen iş sayısıyla); en altta tarih ve saat.
- "Menü" ağaç menüyü "menüde ara" kutusuyla yandan açar. Başta kapalıdır; asıl menü ana sayfadır.
- Üstte aynı koyu renkte sekme şeridi: simge, ad ve kapatma çarpısı; öndeki sekme açık renklidir; sonda "+". Sağ uçta kullanıcının adı ve menüsü (bu bilgisayarın kayıtlı adı, Kullanıcı değiştir, Ayarlar, Çıkış yap).
- Şeridin altında sayfanın ince, açık çubuğu: ürün arama, lokasyon, canlı işareti (ortak bir Blazor yerleşiminden).
- Altta açık durum çubuğu: solda uygulamanın son mesajı ve saati (bağlantı, güncelleme); sağda sunucu, bağlantı ve sürüm.

**Ana sayfa**

- Ortada büyük arama kutusu: web'in üst çubuğundaki aramanın aynısı (ekran ve ürün).
- Altında kutusuz, çerçevesiz simge ızgarası; simgenin altında kısa adı. Yalnız izinli ekranlar, `ScreenCatalog` gruplarının kısa başlıkları altında. Yıldız, simgenin üstüne gelince ya da klavyeyle seçilince görünür.
- En altta koyu başlıklı, sık satırlı üç bölme: "Bekleyen İşler", "Favori Ekranlar", "Favori Raporlar". Küçük bir ok hepsini katlar.
- Favoriler eklenme sırasıyla durur. Sıra düğmeleri ilk sürümde yoktur: sunucu sıra değiştirmeyi bilmiyor (sonraki iş).
- Masaüstüne özgü ayrı bir bileşendir; web'in ana sayfası ve öbür ortak sayfalar değişmez.

Karşılığı olmayan öğeler (sosyal medya, hesap makinesi, telefon, dönem) konmaz. Yazı karşıtlığı ve %100-%150 Windows ölçeği gerçek pencerede denetlenir.

## Yazdırma

İlk sürümde masaüstü web gibi yazdırır: sayfanın "Yazdır" düğmesi, sekmenin web view'unda olağan yazdırma penceresini açar; yazıcı, kopya ve kâğıt orada seçilir. Ortak sayfalar değişmez. Teklif PDF'i "PDF aç" görüntüleyicisinden basılır.

- Kâğıt sayfaları: teslim fişi, sevk fişi, toplama listesi, dağıtım listesi, raflama listesi, raf etiketleri ve teklif PDF'i.
- Kilitlenmiş bir çalışma alanının yazdırma penceresi görünür kalmaz.
- Kâğıtlar web'dekiyle aynı görünür.
- Tarayıcının üst ve alt bilgi satırları (tarih, adres) kâğıda çıkmaz: masaüstünün stil dosyası o kenarları kendi boş kutusuyla doldurur, pencere de seçeneği göstermez. Yalnız rulo etiket, sayfası A4 olan bir yazıcıya gönderilirse seçenek durur ve açık başlar; etiket sayfası zaten kapatılmasını söyler.
- Pencere, Windows'un varsayılan yazıcısı, A4, gerçek boyut ve kapalı arka planla açılır; PDF'te ölçek "Yazdırılabilir alana sığdır" ile başlar ve ayrı tutulur. Seçilen yazıcı ve ayarlar program açık kaldıkça bütün sekmelerde hatırlanır; program yeniden başlayınca unutulur (gizli kip).
- Pencere sekmenin web view'unun içindedir: sekme değişince ve çalışma alanı kilitlenince onunla gizlenir, sekme kapanınca onunla kapanır. Açıkken o sekmenin sayfası durur, öbür sekmeler çalışır.

Pencere sormadan yazdırma sonraya bırakıldı (`issues/06-yazdirma.md`, ADR 0037).

## Dosyalar

- Excel ve PDF "indir": kaydetme penceresi.
- "PDF aç": uygulama içinde görüntüleyici; ince çubuğunda "Yazdır" (olağan yazdırma penceresini açar) ve "Kaydet".
- Firma logosu: web, logoyu adresinden çerezle yükler; WebView'da çerez yoktur. Masaüstünde yalnız bu adresi program cevaplar: logo baytlarını kişinin oturumuyla alır ve bellekte tutar. Aynı baytlar sol şeritte de gösterilir (yan yatık bir JPEG fotoğraf düzeltilerek). Ortak sayfalar değişmez.
- Stok verisi bilgisayarda saklanmaz: API verisi yalnız .NET belleğinden geçer. WebView gizli kipte çalışır ve program kapanınca sayfaların verisini unutur; ekranların hatırladıkları (son seçilen lokasyon, etiket sayfası) programın ayar dosyasındadır (ADR 0036).

## Kurulum ve güncelleme

Ayrıntı: ADR 0035.

- Velopack: Windows kullanıcısına `%LocalAppData%` altına kurulur, yönetici istemez. Self-contained `win-x64`, trimming yok. WebView2 yoksa kurulum getirir.
- Ayarlar, cihaz token'ı, günlük ve WebView klasörü programdan ayrı veri klasöründedir: güncelleme ve kaldırma ona dokunmaz (yerleri ADR 0035'te).
- İlk kurulum: kurulum dosyası tarayıcıyla sunucunun `/masaustu/` adresinden indirilir; adresi yönetim rehberi verir. Web sayfalarına yeni bağlantı eklenmez.
- Paket sunucu sürümünün içindedir ve API host'u `/masaustu/` altında anonim verir (gizli bir şey taşımaz). Uygulama sunucunun sürümünü alır; geri dönüşten sonra eski sürümü de alır.
- Sürüm yayın damgasından gelir: yıl.aygün.saatdakika (ör. `2027.101.903`).
- Açılışta, yarım saatte bir, canlı bağlantı geri gelince, bilgisayar uyanınca ya da ağ dönünce ve başka sunucu seçilince denetler. Açılış cevabı beklemez. İndirme giriş ekranında gösterilir.
- Kimse bir şey yapmazken (açık çalışma alanı yok, giriş ya da WebView2 sorun ekranı) yeni sürümle kendiliğinden yeniden başlar. Yoksa "Yeni sürüm hazır" şeridi "Yeniden başlat" ve "Sonra" (4 saat) ile çıkar. Kimsenin işinin üstüne yeniden başlamaz.
- Yeniden başlatıldığı halde kurulamayan sürüm için bir daha kendiliğinden yeniden başlamaz ve bunu söyler.
- Güncelleme ancak akış dosyasının imzası doğruysa alınır.
- `deploy/masaustu-paket.sh` paketi yayın yapan Windows bilgisayarında hazırlar; `deploy/publish.sh` sürüme koyar. Açık bir anahtarla yalnız web yayınlanabilir. Sunucu derlemesi ve betikleri Windows istemez.
- Sunucu adresi pakette yoksa (paketleme betiği yazar) ilk açılışta sorulur. Yalnız `https`; `http` yalnız localhost için.

## Hata ekranları

Her biri ne yapılacağını söyleyen sade bir Türkçe ekrandır:

- WebView2 yok ya da eski.
- Sunucuya ulaşılamıyor.
- Cihaz onay bekliyor.
- Sekmenin WebView süreci öldü: sekme bunu söyler ve "Yeniden aç" sunar.

Beklenmeyen hatalar veri klasöründeki günlük dosyasına yazılır.

Program ikinci kez başlatılırsa ikinci bir kopya açılmaz, açık pencere öne gelir.

## Güvenlik ve gizlilik

- Oturum token'ı saklanmaz; günlüğe token ve şifre yazılmaz. Token yalnız `Authorization` başlığında gider, adres satırında gitmez.
- Sunucuda token'ın yalnız SHA-256 özeti durur.
- Çıkış, cihaz iptali, şifre sıfırlama ve pasife alma oturumu bitirir.
- WebView gizli kipte çalışır: sayfanın verisi diske yazılmaz, program kapanınca unutulur (ADR 0036).
- WebView'da otomatik doldurma ve şifre kaydetme kapalıdır; sekme içinde F5, Ctrl+R, Ctrl+P ve F12 bir şey yapmaz. Bunlar korumadır, kısayol özelliği değildir.
- Bilgisayarda yalnız cihaz token'ı (DPAPI), hatırlanan kullanıcı adları, ayarlar, günlük ve WebView klasörü kalır.
- Gizli çalışma alanı kilitlidir.
- Güncelleme imzasının özel anahtarı yayın bilgisayarında kalır; git'e ve sunucuya girmez.

## Yapılmayanlar

- İnternetsiz çalışma.
- Klavye kısayolları.
- Etiket yazıcısı ve barkod işleri.
- Kamerayla barkod tarama: masaüstünde `IBarcodeScanner` kamera olmadığını bildirir, açılan pencere "Elle yaz"ı sunar. Klavye gibi yazan USB okuyucu aynı kutularda ek iş olmadan çalışır.
- Birden çok pencere.
- Windows dışı sistemler.

## Nasıl sınanır

- `Desktop.Core` ve WPF projesi: `tests/Otomasyon.Desktop.Tests`.
- Token ile giriş gerçek API host'una karşı: `tests/Otomasyon.IntegrationTests` (`Desktop.Core`'a başvurur).
- Proje sınırları: `tests/Otomasyon.ArchitectureTests`.
- Sekme ve yazdırma ölçümü: issue 03.
- Bu Windows 11 bilgisayarda verinin bir kopyasıyla uçtan uca deneme: issue 09.

## Henüz denenmeyenler

2027-01-02'de bu Windows 11 bilgisayarda kurulum, güncelleme, kaldırma (ADR 0035) ve sanal yazıcıya basma (`issues/07-dosyalar-ve-pdf.md`) denendi. Kalanlar:

- Kurulum dosyasının çift tıklanınca kendi pencereleriyle kurması; masaüstü ve Başlat menüsü simgeleri.
- SmartScreen ve Akıllı Uygulama Denetimi.
- İki Windows 10 bilgisayar.
- Yönetici olmayan bir Windows hesabı.
- Epson L3250 ve gerçek kâğıt.
- Gerçek sunucu ve `https`.
- Windows'un "Farklı kaydet" penceresi (elle).
- Gerçek bir bilgisayarın uykudan uyanması; birden çok ekran; gerçek barkod okuyucu.

## İş maddeleri

| No | İş | Bağımlı olduğu |
|---|---|---|
| 01 | Ortak HTTP kütüphanesi | yok |
| 02 | Sunucuda token ile giriş | yok |
| 03 | Sekme ve yazdırma denemesi | yok |
| 04 | Oturum ve çalışma alanı | 01, 02 |
| 05 | Pencere, sekmeler, menü | 03, 04 |
| 06 | Pencere sormadan yazdırma (sonraya bırakıldı) | 03, 05, 07 |
| 07 | Dosyalar ve PDF | 05 |
| 08 | Kurulum ve güncelleme | 05 |
| 09 | Son denetim | 01-05, 07, 08 |

Sırası belirsiz: 10 (canlı bağlantıda eskiden kalan kusurlar) ve 11 (kopyalanan cihaz anahtarıyla hesap kilitleme). İkisi de web'de de vardır; bu iş onları düzeltmez. **Not (2027-01-02):** ikisi de sonradan ayrıca düzeltildi. Aynı çalışmada bulunanlar 12 ve 13 numaralı kayıtlardadır; 12 için canlıya geçişten önce karar verilecek.

## Açık riskler

- Windows 10 22H2, .NET 10'un desteklenen sistemler listesinde yok. Çalışması beklenir; yalnız orada görülen bir hata için Microsoft düzeltme sözü vermez (S91).
- Smart App Control açık bir Windows 11 bilgisayarda imzasız program engellenebilir; tek uygulamaya izin verme yolu yoktur. Canlıya geçişte bakılır.
- WebView2 kendini günceller; bir güncelleme uygulamanın davranışını, örneğin yazdırmayı, değiştirebilir.
