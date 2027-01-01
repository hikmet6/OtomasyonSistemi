# Masaüstü uygulaması Velopack ile kurulur, paketi kendi sunucumuzdan alır ve sunucunun sürümünü izler

Durum: kabul edildi (2027-01-01).

Dört bilgisayardaki uygulama sunucuyla aynı sürümde kalmalı. Kurulum yönetici istememeli. Araştırma: `.scratch/masaustu/arastirma-yazdirma-ve-kurulum.md`.

## Kural

- Velopack: kitaplık ve `vpk` aynı sürümde, MIT, ücretsiz. Windows kullanıcısına `%LocalAppData%` altına kurulur.
- Self-contained `win-x64`, trimming yok. WebView2 runtime yoksa kurulum getirir.
- Velopack paket kimliği `OtomasyonMasaustu`'dur; program `%LocalAppData%\OtomasyonMasaustu` altındadır.
- Veri klasörü `%LocalAppData%\Otomasyon\Masaustu`'dur: ayarlar, cihaz token'ı, günlük ve WebView klasörü. İki klasör bilerek ayrıdır: güncelleme ve kaldırma veri klasörüne dokunmaz.
- Paket sunucu sürümünün içindedir; API host'u `/masaustu/` altında anonim verir (web istemcisinin dosyaları gibi; gizli bir şey taşımaz). Uygulama sunucunun sürümünü alır, geri dönüşten sonra eski sürümü de.
- Sürüm yayın damgasından gelir: yıl.aygün.saatdakika (ör. `2027.101.903`).
- Açılışta denetlenir (en çok birkaç saniye) ve yeni sürümle yeniden başlanır. Açıkken yalnız "Yeni sürüm hazır · Yeniden başlat" şeridi çıkar; kimsenin işinin üstüne yeniden başlanmaz.
- Kod imzalama sertifikası alınmaz (sahip kararı S90, 2027-01-01). Akış dosyası kendi ECDSA P-256 anahtarımızla imzalanır. Özel anahtar yayın yapan bilgisayarda `%USERPROFILE%\.otomasyon\masaustu-imza.pem` dosyasıdır; depoya (git) ve sunucuya girmez. İkinci bir yerde yedeği tutulmalıdır; nasıl yapılacağını yönetim rehberi (`docs/yonetim-rehberi.md`) anlatır. Uygulama açık anahtarı taşır ve yalnız imzası doğru akıştan güncellenir; akıştaki SHA-256 değerleri paketleri kapsar. Böylece ele geçirilen sunucu dört bilgisayara program koyamaz.
- `deploy/masaustu-paket.sh` paketi yayın yapan Windows bilgisayarında hazırlar, `deploy/publish.sh` sürüme koyar. Açık bir anahtarla yalnız web yayınlanır. Sunucu derlemesi ve betikleri Windows istemez.

## Considered Options

- **ClickOnce.** Reddedildi. İmzasızda onay penceresi çıkar; .NET için MSBuild ve `.pubxml` ister.
- **MSIX ve App Installer.** Reddedildi. Güvenilen bir imza zorunludur; kendi sertifikamız her bilgisayara yönetici hakkıyla kurulmalıdır.
- **Kendi çözümümüz.** Reddedildi. Çalışan programı değiştirmeyi, yarım indirmeyi ve geri dönüşü kendimiz yazardık.
- **Framework-dependent yayın.** Reddedildi; self-contained seçildi. Framework-dependent'ta .NET yamaları Microsoft Update ile gelirdi ama her bilgisayara .NET Desktop Runtime kurulurdu.
- **Sertifika satın almak.** Reddedildi (S90). Yılda yaklaşık 129 USD ve 379 USD'lik anahtar cihazı; uyarıyı hemen kaldırmaz. Microsoft'un ucuz imza hizmeti Türkiye'ye açık değildir.

## Consequences

- **Özel anahtar kaybolursa** her bilgisayara bir kez elle kurulum gerekir.
- **Smart App Control** açık bir Windows 11 bilgisayarda imzasız program engellenebilir ve tek uygulamaya izin verilemez.
- **SmartScreen** ilk kurulumda her bilgisayarda bir kez "Windows PC'nizi korudu" gösterebilir; güncellemelerde uyarı beklenmez.
- **.NET güvenlik yamaları** yalnız yeniden yayınlayınca gelir.
- **Eski bir imzalı akış** yeniden sunulursa en çok kendi eski sürümümüz kurulur. Sunucunun geri dönüşünü izlemek için sürüm düşürmeye izin verilir.
- Standart kullanıcıda kurulum, virüs programının davranışı ve güncelleme sırasında elektrik kesilmesi denenmedi.
