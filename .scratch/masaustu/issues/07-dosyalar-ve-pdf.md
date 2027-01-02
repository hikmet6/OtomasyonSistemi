# 07 – Dosyalar ve PDF

Status: resolved
Blocked by: 05

## Kapsam

- Excel ve PDF "indir" için kaydetme penceresi (`IFileDownloader` uyarlaması).
- "PDF aç" için uygulama içinde görüntüleyici.
- Firma logosu masaüstünde de görünür.
- Olağan yazdırma penceresi: kâğıt sayfalarının "Yazdır"ı ve PDF sekmesinin ince çubuğundaki "Yazdır" ile "Kaydet" (`../spec.md` "Yazdırma").

## Kabul ölçütleri

- [ ] "İndir" kaydetme penceresini açar ve dosyayı doğru adla yazar.
- [x] "PDF aç" dosyayı uygulama içinde gösterir; dış tarayıcı açılmaz.
- [x] Logo üst çubukta ve A4 kâğıtlarda görünür.
- [x] Uygulama stok verisini kendiliğinden diske yazmaz; yalnız kullanıcının kaydettiği dosya kalır.
- [x] PDF bellekten gösterilir ve basılır, diskte dosya oluşmaz; olmuyorsa rapor nedenini söyler.
- [x] Her kâğıt sayfası bir sekmeden olağan yazdırma penceresini açar.
- [x] Kâğıt web'dekiyle aynıdır (0,5 mm).
- [x] Her basışta A4'ü yeniden ayarlamak gerekmez.
- [x] Pencere açıkken sekme ya da kullanıcı değiştirmek, oturumun bitmesi, sekmeyi kapatmak ve programı kapatmak çalışır; kilitli bir çalışma alanından hiçbir şey görünür kalmaz.
- [x] PDF sekmesinde "Yazdır" olağan yazdırma penceresini açar, "Kaydet" dosyayı kaydeder.

## Notlar

- Bugünkü logo adresi görelidir ve `<img>` token gönderemez; masaüstünde logo kendiliğinden görünmez (`arastirma-calisma-ortami.md` §5). Çözüm `../spec.md`'nin Dosyalar bölümündedir.
- Dosyalar (gerçek pencerede, deneme verisiyle, WebView2 159):
  - PDF, yalnız o sekmenin bildiği bir adresle (`https://0.0.0.1/belge/...`) program belleğinden verilir (`WebResourceRequested`); ara sayfa ve paylaşımlı bellek gerekmedi. Türkçe harfler, üç sayfa, 5 MB'lık dosya ve yeniden açma sınandı.
  - PDF açıkken ve yazdırma penceresi açıkken veri klasöründe ve geçici klasörde `%PDF`, dosya adı ve müşteri adı arandı: yok. Tarayıcının kilitli tuttuğu iki ekran kartı önbelleği okunamadı. Kâğıda basmak denenmedi.
  - Yazdırma penceresi ve görüntüleyicinin arama kutusu kilitte, başka sekmede ve sekme kapanınca kaybolur. Arama kutusu açıkken program penceresi taşınırsa kutu eski yerinde kalır.
  - Görüntüleyicinin kendi süreci ölürse tarayıcı bunu bildirmez: sekmede gri bir yüz görünür, "Yeniden aç" kartı çıkmaz; sekmeyi kapatıp yeniden "PDF aç"a basmak gerekir ("Kaydet" o sırada da çalışır). Kart yalnız dış sayfanın süreci ölünce çıkar.
  - "Var olanın yerine geçsin mi" sorusunu Windows değil program sorar; böylece kilitlenince soru da kapanır. Yer seçilmeden kilitlenirse dosya kaydedilmez ve durum satırı bunu söyler.
  - Excel içe aktarma (8 MB, 40 MB'tan büyük, aynı dosya iki kez) ve logo seçme (1 MB'tan büyük, aynı dosya iki kez) çalışır.
  - Windows'un gerçek "Farklı kaydet" penceresi ve "Klasörü aç" testlerde yerlerine konan cevaplarla denendi; gerçek pencere yönetici oturumun denemesine kaldı.
- İki parça birlikte (gerçek pencerede, deneme verisiyle; kâğıda basılmadı):
  - Dışa aktarılan raf listesi geri yüklenince 44 satırın hepsi "Aynı". İki teklif PDF'i "Kaydet"le sunucunun dosyasıyla bayt bayt aynı kaydedilir.
  - PDF gelene kadar başka sekmeye geçilmişse yeni sekme arkada açılır ve durum çubuğu söyler; içeriği öne alınınca yüklenir. Sunucunun yanıtı PDF değilse sekme açılmaz, durum çubuğu söyler.
  - Üzerine yazılan dosya eski izinlerini ve özniteliklerini korur. Silme izni olmayan klasörde geride kalan dosyanın adı iletide yazar.
  - Yazdırma penceresi açıkken sekme ve kullanıcı değiştirildi, oturum sunucuda bitirildi, sekme ve program kapatıldı: kilit ekranında tarayıcıdan hiçbir şey görünmez, geri dönen kişi PDF'ini ve penceresini bıraktığı gibi bulur.
  - Logo iki kişinin üst çubuğunda ve logolu beş kâğıtta. Sekiz kâğıtta yazı ve çizgiler web'dekiyle aynı; yalnız raflama listesi ile etiketlerin beyaz zemini farklı çizilir.
  - PDF'in yazdırma penceresinde üst ve alt bilgi seçeneği yoktur; ölçek "Yazdırılabilir alana sığdır" ile başlar. Kâğıtların "Gerçek boyut"u bundan etkilenmez: PDF'ten sonra açılan fiş yine gerçek boyuttadır.

## Comments

- 2027-01-02: Yapıldı, incelendi ve onarıldı. Windows'un gerçek "Farklı kaydet" penceresi ("İndir" ölçütü), "Klasörü aç"ın gerçek Dosya Gezgini'yle çalışması ve kâğıda basmak bu onarımın raporunda denenmiş değildir.
- 2027-01-02 (sonra): Olağan yazdırma penceresinden sanal yazıcıya (dosyaya, kâğıtsız) teslim fişi, raflama listesi, raf etiketleri ve bir teklifin PDF'i basıldı; kâğıtlar doğru göründü, fiş web'dekiyle aynıydı. Gerçek kâğıt ve Epson L3250, Windows'un "Farklı kaydet" penceresi (elle) ve "Klasörü aç" hâlâ denenmedi.
