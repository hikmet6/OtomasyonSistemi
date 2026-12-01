# 18 – Canlıya geçiş

Status: ready-for-human
Blocked by: 01, 02, 03, 04, 05, 06, 07, 08, 09, 10, 11, 12, 13, 14, 15, 16, 17

## Kapsam

- Kullanıcı satın alır: alan adı `<firma>.com.tr` (hosting.com.tr; hemen alınabilir) ve VPS Medium (Ubuntu 24.04, İstanbul, 24 ay; canlıya yaklaşık 2 hafta kala). Windows lisansı, kontrol paneli ve ek uygulama seçilmez; KDV sepette kontrol edilir.
- DNS: `stok` A kaydı → VPS IP adresi.
- `deploy/server-setup.sh` (kullanıcı SSH ile çalıştırır): .NET 10 ASP.NET Core çalışma zamanı, uygulamanın systemd servisi (yalnızca localhost), SQL Server 2025 Express (1433 dışarı kapalı), Caddy (ters vekil, Let's Encrypt sertifikasını kendisi alır ve yeniler), ufw (80/443 açık, SSH yalnızca anahtarla ve işyeri IP'sinden), otomatik güvenlik güncellemeleri.
- Uygulama tarafı: ters vekil için yönlendirme başlıkları (forwarded headers) ve HSTS; Data Protection anahtarları kalıcı bir klasörde.
- `deploy/publish.sh`: `dotnet publish` çıktısını sunucuya kopyalar ve servisi yeniden başlatır.
- `deploy/backup.sh` (cron): gece tam yedek, şifreli arşiv, sunucu dışı hedef (hosting.com.tr FTP Backup ya da bulut depolama; bu aşamada seçilir), 30 gün saklama.
- Yönetim rehberi: Windows'tan SSH ile bağlanma ve SSMS ile SSH tüneli üzerinden veritabanına erişim.
- Yayın; ilk yönetici ve ilk cihaz kaydı; açılış stoğu aktarımı; Excel'in bırakılması.

## Kabul ölçütleri

- `https://stok.<firma>.com.tr` geçerli sertifikayla açılır ve sertifika kendiliğinden yenilenir.
- Servis yeniden başlayınca açık oturumlar düşmez (Data Protection anahtarları kalıcı).
- Bir yedek başka bir veritabanına geri yüklenip doğrulanmıştır.
- SSH'ye işyeri IP'si dışından erişilemez; 1433 portu dışarıdan kapalıdır.

## Bağlam

ADR 0006
