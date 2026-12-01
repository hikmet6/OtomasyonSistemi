# Barındırma: Ubuntu 24.04 VPS, Caddy ve SQL Server 2025 Express, İstanbul veri merkezi

ADR 0005 Windows Server 2019'u seçmişti. hosting.com.tr sepetinde Windows Server Standard lisansı 24 aylık VPS bedeline (9.779,76 ₺) 7.331,76 ₺ ekliyor; deneme (Evaluation) sürümü ise canlı kullanım için uygun değil. Sepette artık güncel Linux imajları da var ve SQL Server 2025, Ubuntu 24.04 üzerinde Microsoft tarafından resmi olarak destekleniyor (CU1'den itibaren). Bu yüzden sistem aynı VPS Medium'da (4 vCPU, 4 GB RAM, 100 GB NVMe, İstanbul) **Ubuntu 24.04 LTS** üzerinde çalışacak:

- Uygulama Kestrel ile yalnızca `localhost`'ta dinleyen bir systemd servisi olarak çalışır.
- Önünde ters vekil olarak **Caddy** durur. Caddy Let's Encrypt sertifikasını kendisi alır ve yeniler; uygulama `https://stok.<firma>.com.tr` adresinde yayınlanır.
- Veritabanı SQL Server 2025 Express (Linux). 1433 portu dışarı açılmaz; yönetim için SSH tüneli kullanılır.
- Sunucu yönetimi Uzak Masaüstü yerine SSH ile yapılır. Kurulum, yayın ve yedek betikleri bash ile yazılır (`deploy/`).

Geliştirme Windows'ta, aynı veritabanı motorunun LocalDB sürümüyle (SQL Server 2025) devam eder; uygulama kodu işletim sisteminden bağımsızdır.

## Considered Options

- **Windows Server 2019/2022/2025 Standard:** Uzak Masaüstü ile tanıdık yönetim sağlar, ancak 24 ayda 7.331,76 ₺ ek lisans getirir ve 4 GB RAM'in daha büyük kısmını işletim sistemi kullanır; reddedildi.
- **Windows Evaluation:** 180 gün sonra sona erer ve canlı kullanım için lisanslı değildir; reddedildi.
- **Paylaşımlı Windows hosting (ihs.com.tr):** Sayfada yalnızca ASP.NET 2.0/4.5 ve 1 GB MSSQL görünüyor; ASP.NET Core, SignalR ve arka plan işleri için bilgi yok; reddedildi.
- **Nginx + certbot:** Çalışır, ama sertifika yenilemesi ayrı bir parça olur. Caddy bunu kendisi yaptığı için daha az hareketli parça var; tercih edildi.
- **Ubuntu 26.04, AlmaLinux 10:** SQL Server 2025'in resmi destek listesinde yok (AlmaLinux RHEL uyumlu olsa da Microsoft listesinde değil); reddedildi.

## Consequences

- Uygulama ters vekil arkasında çalıştığı için yönlendirme başlıkları (forwarded headers) açılmalı; yoksa oturum çerezleri ve yönlendirmeler HTTPS'i görmez.
- ASP.NET Core Data Protection anahtarları sabit bir klasörde kalıcı tutulmalı; yoksa her yeniden başlatmada kullanıcıların oturumu düşer.
- Linux dosya sistemi büyük/küçük harfe duyarlıdır. Statik dosya ve fotoğraf yolları buna göre yazılır.
- SSH yalnızca anahtarla ve yalnızca işyeri IP'sinden açıktır (ufw). Dışarıya yalnızca 80 ve 443 portları açıktır.
- SQL Server Express sınırları aynıdır: veritabanı başına 50 GB, arabellek belleği 1.410 MB. Ürün fotoğrafları sunucu diskinde tutulur.
- Gece yedeği (cron) şifrelenip sunucu dışına gönderilir; sağlayıcının haftalık yedeği yalnızca felaket içindir.
- .NET 10 desteği Kasım 2028'de biter, Ubuntu 24.04'ün standart desteği 2029'da sürer. 2028'de bir sonraki .NET LTS sürümüne geçiş planlanır.
- VPS, T1 canlıya geçmeden yaklaşık iki hafta önce alınır; o zamana kadar iPhone kamera testleri geçici bir HTTPS tüneliyle yapılır.
