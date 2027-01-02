# Masaüstü uygulaması Velopack ile kurulur, paketi kendi sunucumuzdan alır ve sunucunun sürümünü izler

Durum: kabul edildi (2027-01-01).

Dört bilgisayardaki uygulama sunucuyla aynı sürümde kalmalı. Kurulum yönetici istememeli. Araştırma: `.scratch/masaustu/arastirma-yazdirma-ve-kurulum.md`.

## Kural

- Velopack: kitaplık ve `vpk` aynı sürümde, MIT, ücretsiz. Windows kullanıcısına `%LocalAppData%` altına kurulur.
- Self-contained `win-x64`, ReadyToRun açık, trimming yok. WebView2 runtime yoksa kurulum getirir.
- Velopack paket kimliği `OtomasyonMasaustu`'dur; program `%LocalAppData%\OtomasyonMasaustu` altındadır.
- Veri klasörü `%LocalAppData%\Otomasyon\Masaustu`'dur: ayarlar, cihaz token'ı, günlük ve WebView klasörü. İki klasör bilerek ayrıdır: güncelleme ve kaldırma veri klasörüne dokunmaz.
- Paket sunucu sürümünün içindedir; API host'u `/masaustu/` altında anonim verir (web istemcisinin dosyaları gibi; gizli bir şey taşımaz). Uygulama sunucunun sürümünü alır, geri dönüşten sonra eski sürümü de. Paketsiz yayınlanan sürüm öncekinin paketini devralır.
- Sürüm yayın damgasından gelir: yıl.aygün.saatdakika (ör. `2027.101.903`).
- Açılışta (cevap beklenmeden), sonra yarım saatte bir, canlı bağlantı geri gelince, bilgisayar uyanınca ya da ağ dönünce denetlenir. Kimse bir şey yapmazken program yeni sürümle kendiliğinden yeniden başlar; yoksa yalnız "Yeni sürüm hazır" şeridi çıkar. Kimsenin işinin üstüne yeniden başlanmaz; yerine oturmayan bir sürüm için de ikinci kez kendiliğinden başlanmaz.
- Kod imzalama sertifikası alınmaz (sahip kararı S90, 2027-01-01). Akış dosyası kendi ECDSA P-256 anahtarımızla imzalanır. Özel anahtar yayın yapan bilgisayarda `%USERPROFILE%\.otomasyon\masaustu-imza.pem` dosyasıdır; depoya (git) ve sunucuya girmez. İkinci bir yerde yedeği tutulmalıdır; nasıl yapılacağını yönetim rehberi (`docs/yonetim-rehberi.md`) anlatır. Uygulama açık anahtarı taşır ve yalnız imzası doğru akıştan güncellenir; akıştaki SHA-256 değerleri paketleri kapsar. Böylece ele geçirilen sunucu kurulu programlara güncelleme olarak program koyamaz.
- İmza kurulum dosyasını (`Otomasyon-Kurulum.exe`) kapsamaz: ele geçirilen sunucu onu değiştirebilir ve onu çalıştıran bilgisayarda bunu denetleyen bir şey yoktur. Bu yüzden ilk kurulumda ve onarımda yalnız SHA-256 özeti `deploy/masaustu-paket.sh`'in yayında yazdığı değerle aynı olan dosya kullanılır (yönetim rehberi, 15. bölüm).
- `deploy/masaustu-paket.sh` paketi yayın yapan Windows bilgisayarında hazırlar, `deploy/publish.sh` sürüme koyar. Açık bir anahtarla yalnız web yayınlanır. Sunucu derlemesi ve betikleri Windows istemez.

## Considered Options

- **ClickOnce.** Reddedildi. İmzasızda onay penceresi çıkar; .NET için MSBuild ve `.pubxml` ister.
- **MSIX ve App Installer.** Reddedildi. Güvenilen bir imza zorunludur; kendi sertifikamız her bilgisayara yönetici hakkıyla kurulmalıdır.
- **Kendi çözümümüz.** Reddedildi. Çalışan programı değiştirmeyi, yarım indirmeyi ve geri dönüşü kendimiz yazardık.
- **Framework-dependent yayın.** Reddedildi; self-contained seçildi. Framework-dependent'ta .NET yamaları Microsoft Update ile gelirdi ama her bilgisayara .NET Desktop Runtime kurulurdu.
- **ReadyToRun'suz yayın.** Reddedildi. Paket 77 yerine 71 MB olurdu ama açılıştan ana sayfaya 1134 yerine 1324 ms, yavaşlatılmış işlemcide 1858 yerine 2107 ms sürdü; ekranların ilk açılışı da uzadı (Stok Giriş: 86 yerine 119, yavaşlatılmışta 157 yerine 219 ms). Gerçek ekranlarla, hızlı bir Windows 11 bilgisayarda 10 denemenin ortancası; yavaşlatılmışı yalnız iki verimlilik çekirdeğiyle.
- **Delta paketler.** Reddedildi. Yayın yapan bilgisayarda önceki sürümün paketini ister; kazancı, dört bilgisayarın arka planda indirdiği 77 MB'tır (20 Mbit/s'te yarım dakika).
- **Sertifika satın almak.** Reddedildi (S90). Yılda yaklaşık 129 USD ve 379 USD'lik anahtar cihazı; uyarıyı hemen kaldırmaz. Microsoft'un ucuz imza hizmeti Türkiye'ye açık değildir.

## Consequences

- **Özel anahtar kaybolursa** her bilgisayara bir kez elle kurulum gerekir.
- **Smart App Control** açık bir Windows 11 bilgisayarda imzasız program engellenebilir ve tek uygulamaya izin verilemez.
- **SmartScreen** ilk kurulumda her bilgisayarda bir kez "Windows PC'nizi korudu" gösterebilir; güncellemelerde uyarı beklenmez.
- **.NET güvenlik yamaları** yalnız yeniden yayınlayınca gelir.
- **Eski bir imzalı akış** yeniden sunulursa en çok kendi eski sürümümüz kurulur. Sunucunun geri dönüşünü izlemek için sürüm düşürmeye izin verilir.
- **Yayın** 157 MB büyür (60 yerine 216 MB): göndermesi 5 Mbit/s'te 4, 20 Mbit/s'te 1 dakika uzar. Kurulum dosyası paketi bir kez daha içerir.
- **Yarım kalan indirme** sürdürülmez, baştan başlar: Velopack yarım dosyayı siler.
- **Güncelleyici çalışırken elektrik kesilirse** eski sürüm açılır ve yeniden başlatmayı kişi kendisi seçer. Velopack'in iki klasörün adını değiştirdiği kısa anda kesilirse program hiç açılmaz; özeti denetlenmiş kurulum dosyasını yeniden çalıştırmak düzeltir.
- **Kurulum ve kaldırma** çalışan programı sormadan kapatır; kaydedilmemiş iş gider.
- Denendi (2027-01-01, bir Windows 11 bilgisayar, yükseltilmemiş haklarla, deneme kimliği ve anahtarıyla): kurulum, güncelleme, geri dönüş, imzasız ya da bir baytı değişmiş akış, bir baytı değişmiş paket, kapalı sunucu, dolu disk, indirmenin ve güncelleyicinin ortasında sonlandırma, kaldırma. Bu denemenin programında pencere, sekmeler ve güncelleme ekranları henüz yoktu.
- Denendi (2027-01-02, bir Windows 11 bilgisayar, uydurma veriler, `OtomasyonDeneme` paket kimliği, bu bilgisayardaki `http` deneme sunucusu), bitmiş programın paketiyle: kurulum dosyasının sessiz (`--silent`) ve ayrı bir klasöre, yönetici hakkı istemeden çalışması; "Yüklü uygulamalar" satırı; sunucu adresinin sorulmaması; cihaz onayıyla giriş; canlı bağlantı kesilip gelince yeni sürümün kendiliğinden fark edilmesi ve çalışanın üstünde yeniden başlanmaması; "Yeniden başlat" ile güncelleme; değiştirilmiş akışın ve paketin reddi; eski sürüme dönüş; kimse çalışmazken kendiliğinden yeniden başlama ve başka bir programın arkasındayken görev çubuğunda kalma; kaldırmada klasörün ve listedeki satırın silinmesi, geride başka bir şey kalmaması, kişinin ayarlarının (denemede ayrı bir veri klasöründe) durması. Deneme paketi simgesiz hazırlanır (`--shortcuts None`): masaüstü ve Başlat menüsü simgeleri bu denemede oluşmadı ve sınanmadı; asıl paket ikisini de ister.
- Denenmedi: kurulum dosyasının çift tıklanınca kendi pencereleriyle kurması, masaüstü ve Başlat menüsü simgeleri, yönetici olmayan bir Windows hesabı, SmartScreen ve Smart App Control, Defender, Windows 10, gerçek sunucu ve `https`, WebView2'si olmayan bilgisayar, eski bir bilgisayar, gerçek bir bilgisayarın uykudan uyanması.
