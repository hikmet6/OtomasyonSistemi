# 05 – Pencere, sekmeler ve menü

Status: resolved
Blocked by: 03, 04

## Kapsam

- `src/Desktop/Otomasyon.Desktop` (`net10.0-windows`, `EnableWindowsTargeting`).
- Koyu sol şerit, sekme şeridi ve "+", yandan açılan ağaç menü, ortak Blazor yerleşimli sayfa çubuğu, durum çubuğu ve masaüstünün simgeli ana sayfası (`../spec.md` "Görünüm").
- Referans resim: ana kopyada `.superpowers/sdd/execution-plan/dia-referans.png` (git'e girmez). Başka bir firmanın programıdır; depoya konmaz, logosu, metni ve çizimleri kopyalanmaz.
- Sekme başına, kendi host'umuz `TabView` ile bağlanan bir WebView2; gizli sekme, kapatma, gizli kip, ekranların hatırladıkları (`IPreferenceStore`) ve canlı sinyal ADR 0036'daki gibidir.
- Giriş, "Kullanıcı değiştir" ve kilit ekranları; DPAPI ile cihaz token'ı.
- Sunucu adresi ekranı ve hata ekranları.

## Kabul ölçütleri

- [ ] Ana sayfa ızgarası ve ağaç menü yalnız izinli ekranları gösterir (`ScreenCatalog`); kataloğa eklenen her ekranın ana sayfada iki tonlu simgesi vardır (test denetler).
- [ ] Ana Sayfa'dan seçilen ekran kendi sekmesinde açılır, açıksa o sekmeye gidilir; "+" ile açılan sekmede seçilen ekran o sekmede açılır.
- [ ] Ana sayfada arama, "Bekleyen İşler", "Favori Ekranlar" ve "Favori Raporlar" vardır; bölmeler katlanır ve katlı kaldığı hatırlanır.
- [ ] Yıldız klavyeyle de kullanılır; favoriler web'dekiyle aynıdır.
- [ ] Yazı karşıtlığı en az 4,5:1'dir; %100, %125 ve %150 Windows ölçeğinde bir şey kesilmez, üst üste binmez.
- [ ] Pencere ilk çalıştığında, ince ayardan önce, sahibe iki görüntü gösterilir: ana sayfa ve birkaç sekme açıkken sıradan bir ekran. Yalnız deneme verisiyle.
- [ ] Sekme içindeki bağlantı sekmede kalır; `target=_blank`, Ctrl ve orta tık yeni sekme açar; dış adres tarayıcıda açılır.
- [ ] Sekme adı sayfa başlığıdır; `UnsavedChanges`'a sorusunu veren ekranlarda (teklif, teklif ayarları, firma bilgileri, roller, kişisel izinler, yazılan Excel listesi) kaydedilmemiş değişiklik varken kapatma ve çıkış sorar. "Stok Giriş", "Stok Çıkış", "Raf Taşı / Düzelt" ve "Yeni sipariş" ekranları, ürün, miktar ya da müşteri/tedarikçi girilip kaydedilmediyse web'de de sorar; yalnız not, gerekçe, tarih ya da raf yazılmışsa sormaz.
- [ ] Kullanıcı değiştirip dönünce aynı sekmeler görünür.
- [ ] WebView2 yok ya da eski, sunucuya ulaşılamıyor ve cihaz onay bekliyor durumlarının ne yapılacağını söyleyen Türkçe ekranı vardır.
- [ ] Yalnız `https` adresi kabul edilir; `http` yalnız localhost için.
- [ ] Masaüstünde `IBarcodeScanner` kamera olmadığını bildirir; tarama penceresi "Elle yaz"ı sunar.
- [ ] Sekme içinde F5, Ctrl+R, Ctrl+P ve F12 bir şey yapmaz; WebView'da otomatik doldurma ve şifre kaydetme kapalıdır.
- [ ] Programın ikinci kez başlatılması açık pencereyi öne getirir; ikinci kopya açılmaz.
- [ ] Sekmenin WebView süreci ölürse sekme bunu söyler ve "Yeniden aç" sunar.
- [ ] Donmuş, bozulmuş ya da süreci ölmüş sayfanın sekmesi de kapanır; bunu bir test denetler.
- [ ] Kapanmış bir programdan kalan tarayıcı süreci WebView klasörünü tutuyorsa açılış beklemede kalmaz: süre sınırı vardır, sonra ikinci bir klasör kullanılır. Çökme dökümleri açılışta silinir.
- [ ] Son seçilen lokasyon ve etiket sayfası ayarları program yeniden açılınca da hatırlanır.
- [ ] Beklenmeyen hatalar veri klasöründeki günlüğe yazılır; günlükte token ve şifre olmaz.
- [ ] Ortak sayfalar web'de eskisi gibi görünür.

## Comments

- 2027-01-02: Yapıldı, incelendi ve onarıldı. Yukarıdaki kutular tek tek işaretlenmedi. Windows 10, yavaş bilgisayar ve gerçek sunucu denenmedi.
