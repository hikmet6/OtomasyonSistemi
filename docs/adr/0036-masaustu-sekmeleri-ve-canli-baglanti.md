# Masaüstü uygulamasında her sekme kendi WebView2'sidir ve çalışma alanının sekmeleri tek canlı bağlantıyı paylaşır

Durum: kabul edildi (2027-01-01).

Ortak ekranlar `NavigationManager`, `NavigationLock` ve adres parametrelerine DI scope'u başına bağlıdır; sekmelerde de değişmeden çalışmalıdır. Uygulama ve `IPreferenceStore` henüz yazılmadı; sekme kararı, saklanmayan bir deneme programının ölçümlerine dayanır (`.scratch/masaustu/olcum-sekme-ve-yazdirma.md`).

## Kural

- Çerçeve WPF'tir. Her sekme ayrı bir web view'dur (WebView2'nin klasik pencere denetimi) ve kendi DI scope'u vardır. Blazor'a, herkese açık `WebViewManager` üzerine yazılan küçük host'umuz `TabView` bağlar. Hazır `BlazorWebView` denetimi kullanılmaz.
- Gizli sekme yüklü kalır: yalnız gizlenir (`Collapsed`), bellek hedefi düşürülür. Askıya alınmaz, çünkü askıdaki sayfa JS çağrısına gösterilene kadar cevap vermez.
- Sekme kapatmak cevap veremeyen bir sayfayı beklemez: kapatma başladığı andan itibaren sayfaya yapılan JS çağrılarını host kendisi cevaplar. Blazor ve bileşenler kapanırken JS çağırıp bekler; donmuş, bozulmuş ya da süreci ölmüş sayfada kapatma hiç bitmezdi.
- Tek WebView2 ortamı, tek ve sabit bir klasörde, gizli kipte (private mode) çalışır: sayfanın verisi diske yazılmaz. Klasör sabittir, yoksa tarayıcı parçaları her açılışta yeniden inerdi.
- Ekranların tarayıcıda hatırladıkları (son seçilen lokasyon, etiket sayfası) `Web.Ui`'deki küçük `IPreferenceStore` arayüzünden geçer: tarayıcıda bugünkü gibi `localStorage`, masaüstünde programın ayar dosyası.
- Yeniden kurulan sayfanın (çökmeden sonra) scope'u yenidir. Sekme modeli yalnız adresi, başlığı ve yeri tutar; sayfaya ait hiçbir şeyi tutmaz.
- Çalışma alanı başına tek hub bağlantısı vardır; her sekme ona kendi `ILiveTransport`'uyla bağlanır. Gösterilen sekme her sinyali alır. Gizli sekme hiçbirini almaz; yeniden gösterilince, yalnız bir şey kaçırdıysa, bir kez yeniden okur (`Resumed`). Kilitli çalışma alanının bağlantısı durdurulur.
- Her şey ekranlara arayüz iş parçacığında ulaşır: hub olayları ve ortak ekranların zamanlayıcıları (`TimeProvider`).
- Bir kişinin ekranlarının paylaştığı şeyler (Bekleyen İşler, bildirimler, favoriler, lokasyon, firma) sekme başına değil, çalışma alanı başına bir tanedir.

## Considered Options

- **Hazır `BlazorWebView` (10.0.130).** Reddedildi. Denemede sekme değişiminden ya da sayfa güncellemesinden sonra ekranda eski görüntü kaldı (3599 bakışta 9; kendi host'umuzda 1200'de 0), WPF yazılımla çizerken sayfa hiç görünmedi, açıldıktan 100 ms sonra kapatılan 20 sekmeden 2'sinin web view'u geride kaldı ve sekme başına bellek daha çoktu.
- **Eski 9.0.120 paketine sabitlemek.** Reddedildi. Destek dışıdır (bildiğimiz kadarıyla), her sekme kapatılışında istisna verdi ve yakalanmayan bileşen hatası, ele alınmazsa, programı kapatır. Yalnız kısaca denendi.
- **Tek web view, sekmeleri içinde Blazor çizer.** Reddedildi. Ortak ekranlar scope başına tek adres ve tek gezinme kilidi bekler, değişmeleri gerekirdi; bir hata bütün sekmeleri götürürdü. Ölçülmedi.
- **Sekme başına hub bağlantısı.** Reddedildi. Aynı kişi için 12'ye kadar bağlantı açılır, gizli sekmeler kullanmayacakları sinyalleri alırdı.

## Consequences

- WPF ile sayfanın üstüne hiçbir şey çizilemez; yalnız açılır pencereler (`Popup`) ve pencereler üstte durur.
- Bakımı bizde olan yaklaşık 200 satır kod beklenir. JS çağrılarını cevaplamak Blazor'un iç mesajlarının metin biçimine dayanır: bir .NET güncellemesi bozabilir, bunu bir test tutmalıdır.
- Kapanış sırasında yapılan JS çağrıları sayfaya ulaşmaz.
- `LiveUpdates`, 2 saniyeden az önce yeniden okuduysa `Resumed`'ı atlar (`MergeWindow`). Bu 2 saniye içinde gizlenip yeniden gösterilen sekmenin kaçırdığı sinyal kaybolur; masaüstünün canlı bağlantısı bunu hesaba katmalıdır.
- 10 sekme denemede 646 MB commit, 375 MB özel çalışma kümesi tuttu (gizli sekmelerin bellek hedefi düşürülmeden; hızlı bir Windows 11 bilgisayar, örnek sayfalar). Gerçek ekranlarla ölçülmedi.
- WebView2 kendini günceller; davranış bir gün değişebilir.
- Denenmedi: yavaş bilgisayar, Windows 10, birden çok ekran, gerçek uzak masaüstü, uyku ve uyanma, canlı bağlantının sekmeler arasında paylaşılması.
