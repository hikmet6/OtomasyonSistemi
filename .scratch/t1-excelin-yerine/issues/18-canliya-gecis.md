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

## Comments

**2026-12-02 — son incelemeden devralınanlar (go-live kapısı).** (1) Data Protection anahtarları kalıcı olmalı, ama yalnız bu yetmez: anahtarlar kaybolursa tüm cihaz çerezleri okunamaz, onaylı cihaz satırları durduğu için ilk yönetici otomatik onayı da çalışmaz ve herkes kilitlenir. Runbook'a kurtarma adımı (tüm cihazları İptal'e çekmek, otomatik onayı yeniden açar) ya da bir host komutu eklenir. (2) Caddy arkasında uzak adres 127.0.0.1 görünür; ForwardedHeaders yalnızca loopback vekilden güvenilir, izinli IP aralığı olarak 127.0.0.1/::1 girilmesi reddedilir, ikisi de testli. (3) SQL Server collation kararı (Türkçe İ/i araması) kurulumda uygulanır. (4) Yalnızca işyeri ağı bayraklı iki yönetici yanlış bir aralıkla herkesi kilitleyebilir; runbook'a SQL ile bayrak kaldırma adımı yazılır.

**2026-12-15 — 14'ten (açılış sırası).** Önerilen sıra: (1) kategoriler, birimler, lokasyonlar ve muhafaza durumları tanımlanır; (2) ek kod sözlüğü yüklenir; (3) önce yedek alınır; (4) açılış dosyası denenir; (5) yazılır; (6) Raf Sayımı › Sayılmamış raflar ile doğrulanır. Açılış bir kart ve raf için bir kez yazılır (K1, ADR 0012): yanlışı Raf Sayımı (gerekçe "Açılış stoğundaki hata"), eksiği Stok Giriş › Düzeltme girişi düzeltir. Geliştirme veritabanında kullanılan örnek veriler canlıya taşınmaz. Kontrol: canlı açılıştan önce sahibin dosyasında kayış satırlarının kayış dışı bir kategoriyle yazılıp yazılmadığına bakılır; kart anahtarı satırın kategorisine bağlıdır (kayış anahtarı yalnız kayış şemalı kategorilerde kullanılır), bu yüzden başka bir kategoride yazılmış `SPC 5300 Lw` gibi bir kayış `SPC5300`'ü bulmak yerine ikinci bir kart açar; bu satırların kategorisi önce düzeltilir (inceleme 14, N-3).

**2026-12-16 — 15'ten.**
- **Açılış doğrulaması.** Excel toplamı = Stok Durumu toplamı (`/stok-durumu`, `reporting.StockBalances`) = sayım. Açılış parçası geri alınırsa o parçanın bakiyesi düşer.
- **Geri alma.** Açılış parça başına geri alınır (bir parça = bir hareket, ≤ 500 satır); toplu yol yok. `Inventory.Movements.Reverse` bugün yalnız Şube Sorumlusu'nda başlangıç rolüdür; canlıdaki rolü Roller'den belirlenir.
- **Sıfır bakiye satırı.** Ölçüldü (60.000 sıfır bakiyeli veride raporlar eşiğin çok altında) ve temizlik yapılmadı; canlı veride yeniden ölçülür.
- **İşlem anahtarı.** Geri al ucu anahtar istemez: `ReversesMovementId` benzersiz indeksi aynı isteğin ikinci kez gelmesini "zaten geri alındı"ya düşürür. Diğer yazma uçları için anahtar zorunluluğu kararı 18'dedir (11 N6).
- **Veritabanı ayarları ve göçler (inceleme 15, F-2).**
  - Göçleri uygulayan oturum `db_owner` olmalı. Reporting göçü `AllowSnapshotExports` `ALTER DATABASE … SET ALLOW_SNAPSHOT_ISOLATION ON` çalıştırır; yalnız şema DDL yetkisi (`db_ddladmin`) yetmez, uygulama açılışta bu göçte durur.
  - Bu göç, ilk açılışta veritabanındaki açık işlemlerin bitmesini bekler. Açık kalmış bir SSMS işlemi ya da kapanmakta olan eski bir uygulama örneği açılışı komut zaman aşımına kadar tutar. Dağıtımdan önce eski örnek durdurulur, açık oturum bırakılmaz.
  - `READ_COMMITTED_SNAPSHOT` canlıda **açık** olmalı. Bugün yalnız veritabanını EF oluşturduğu için açıktır; hiçbir göç onu açmaz. Veritabanı betikle oluşturulur ya da başka yerden geri yüklenirse betik `READ_COMMITTED_SNAPSHOT ON` ve `ALLOW_SNAPSHOT_ISOLATION ON` yapar. Denetim: `SELECT is_read_committed_snapshot_on, snapshot_isolation_state_desc FROM sys.databases WHERE name = DB_NAME()`.
  - Geri dönüşte Reporting göçleri Inventory'ninkilerden önce geri alınır. `ReadMovementBranch` view'leri `StockMovements.BranchId`'ye bağlıdır ve view'ler schema-bound değildir: önce Inventory'nin `AddMovementBranch`'i geri alınırsa sütun düşer ve her rapor sorgu anında kırılır.

**2026-12-17 — 16b'den (PWA ve HTTPS devirleri).**
- **Canlıda PWA kabulü.** PWA yalnız geliştirmede ve testlerle doğrulandı; canlı https adreste yeniden doğrulanır: manifest 200 ve geçerli, ikonlar 200, servis işçisi `activated`, `caches.keys()` içinde `/api/` girdisi yok, `/api/health` gezintiyle açılınca JSON döner (index.html değil), `_framework` dosyaları 200. Yayımlanmış derlemede servis işçisi ve iki sekmeli güncelleme tarayıcıda hiç denenmedi (yalnız `PwaManifestTests`/`PwaServingTests`).
- **Manifest `id` değişmez** (`id`/`start_url` "./"): kurulu uygulamaların kimliğidir; değişirse her cihaz yeni uygulama sayılır.
- **Servis işçisi güncelleme akışı.** Yeni sürüm otomatik devreye girmez; "Yeni sürüm hazır · Yenile" şeridi `postMessage('skipWaiting')` gönderir. Dağıtım sonrası eski sekmeler Yenile'ye basana kadar eski kabukla çalışır; bu, kullanıcılara bildirilir. `service-worker-assets.js` bildirimi ve `MapStaticAssets` parmak izli adları birlikte yayımlanmalıdır.
- **Caddy altında önbellek.** Servis işçisi ve manifest için `Cache-Control` başlıkları gözden geçirilir (`service-worker.js` ve `index.html` uzun süre önbelleğe alınmamalı; parmak izli `_framework` ve `lib` dosyaları alınabilir). Caddy'nin kendi sıkıştırma/ikili dosya işleme ayarı `.wasm` içerik türünü (`application/wasm`) bozmamalı. **`UseBlazorFrameworkFiles()` eklenmez** (CLAUDE.md: `_framework` isteklerini 500'le düşürür); Caddy yapılandırması bu riski yeniden üretmemeli. ForwardedHeaders, HSTS ve alan adı da burada.
- **iPhone ana ekran uygulaması ayrı cihazdır** (ADR 0004): Safari'den ana ekrana eklenen uygulama yeni bir kayıtlı cihaz olarak yönetici onayı bekler ve türü Telefon seçilir; kurulum rehberine yazılır. Tara orada da denenir (bağımsız uygulamada kamera izni ayrıca sorulabilir).
- **Kamera yalnız HTTPS'te çalışır.** Geçici tünel `https://localhost:7218`'e bağlanır; canlıda Caddy sertifikasıyla. `http://` LAN adreslerinde servis işçisi de yoktur (kayıt korumalı).
- **zxing-wasm dosyaları** yayın klasöründe `wwwroot/lib/zxing-wasm/` altında (`reader/index.js`, `share.js`, `reader/zxing_reader.wasm`, iki lisans dosyası); yayın çıktısında bulunduklarını ve `.wasm`'ın `application/wasm` ile sunulduğunu denetleyin.
- **Paket güvenlik uyarıları (NU1902/NU1903) giderildi.** 2026-12-17'de `Directory.Packages.props`'taki Microsoft 10.0.15 paketleri (ve `dotnet-ef` aracı) 10.0.16'ya taşındı; `dotnet list package --vulnerable` temiz.
- **Sunucuda ASP.NET Core çalışma zamanı ≥ 10.0.16 olmalı.** Üç açık (CVE-2026-136581, -133289, -136568) paylaşılan çerçeveyi de (`Microsoft.AspNetCore.App`) etkiliyor; `Identity.Core` ve `Validation` sunucuda paketten değil çerçeveden yüklenir. Ubuntu'da `aspnetcore-runtime-10.0` ≥ 10.0.16 kurulu olduğunu (`dotnet --list-runtimes`) denetleyin; geliştirme makinesi de 10.0.16'ya güncellenmeli.
- **Logo.** PWA ikonları geçici "OT" baş harfli tasarımdır; logo gelince `wwwroot` altındaki beş PNG değiştirilir.
