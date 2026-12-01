# 18 – Canlıya geçiş

Status: ready-for-human
Blocked by: 01, 02, 03, 04, 05, 06, 07, 08, 09, 10, 11, 12, 13, 14, 15, 16, 17

## Kapsam

- Kullanıcı satın alır: alan adı `<firma>.com.tr` (hosting.com.tr; hemen alınabilir) ve VPS Medium (Windows Server 2019, İstanbul, 24 ay; canlıya yaklaşık 2 hafta kala). Sepette Windows lisansı ek ücreti ve KDV kontrol edilir.
- DNS: `stok` A kaydı → VPS IP adresi.
- `deploy/server-setup.ps1` (kullanıcı RDP ile çalıştırır): IIS + .NET 10 Hosting Bundle, SQL Server 2025 Express, win-acme (Let's Encrypt, otomatik yenileme), güvenlik duvarı (80/443 açık, RDP yalnızca işyeri IP'sinden), IIS sitesi ve uygulama havuzu.
- `deploy/backup.ps1`: gece tam yedek, şifreli arşiv, sunucu dışı hedef (hosting.com.tr FTP Backup ya da bulut depolama; bu aşamada seçilir), 30 gün saklama.
- Yayın; ilk yönetici ve ilk cihaz kaydı; açılış stoğu aktarımı; Excel'in bırakılması.

## Kabul ölçütleri

- `https://stok.<firma>.com.tr` geçerli sertifikayla açılır ve sertifika kendiliğinden yenilenir.
- Bir yedek başka bir veritabanına geri yüklenip doğrulanmıştır.
- RDP'ye işyeri IP'si dışından erişilemez.

## Bağlam

ADR 0005
