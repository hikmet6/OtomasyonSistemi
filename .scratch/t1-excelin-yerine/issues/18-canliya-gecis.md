# 18 – Canlıya geçiş

Status: ready-for-human
Blocked by: 01, 02, 03, 04, 05, 06, 07, 08, 09, 10, 11, 12, 13, 14, 15, 16, 17 ve T2'nin bütün işleri (`.scratch/t2-is-akislari/` 01–14)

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


**2026-12-21 — 17'den (SignalR canlı güncelleme: hosting devri).** Hub `/api/live`; tek sunucu, tek süreç. Canlıda şunlar yapılır ve denetlenir:

- **Caddy, WebSocket yükseltmesi.** `reverse_proxy` `Upgrade`/`Connection` başlıklarını ayrıca ayar gerektirmeden geçirir. **`Host` başlığı değiştirilmez** (`header_up Host {upstream_hostport}` yazılmaz): Host yeniden yazılırsa uygulamanın gördüğü adres ile tarayıcının adresi ayrışır; çerez, yönlendirme ve ileride açılacak `AllowedOrigins` denetimi bununla şaşar. `ForwardedHeaders` (`X-Forwarded-Proto/For`) hub için de gereklidir: Caddy https'i sonlandırır, Kestrel http görür; yoksa çerez `Secure` ve şema uyuşmayabilir (hub bunun ilk kanıtıdır).
- **Tamponlama ve sıkıştırma.** `/api/live*` için `flush_interval -1`. `encode zstd gzip` kullanılacaksa `/api/live*` yolu **dışarıda** bırakılır (long-polling yanıtı tamponlanmasın). SSE kapalıdır; taşımalar WebSocket ve long-polling.
- **Zaman aşımları.** Caddy yükseltilmiş bağlantıya boşta zaman aşımı koymaz; uygulama `KeepAliveInterval` 15 sn ve `ClientTimeoutInterval` 30 sn ile bağlantıyı canlı tutar. Vekilde `read_timeout`/`stream_timeout` kullanılmaz (kullanılacaksa en az 1 saat). `caddy reload` açık WebSocket'leri keser: istemci kendiliğinden yeniden bağlanır ve bir kez tazeler (`stream_close_delay` isteğe bağlı).
- **Tek sunucu: backplane ve yapışkan oturum (sticky) gerekmez** (ADR 0006). İkinci bir uygulama örneği gelirse Redis backplane ve sticky oturum gerekir (yeniden tasarım).
- **Önbellek.** `/api/*` yanıtları önbelleğe alınmaz; negotiate SignalR'ın kendi `Cache-Control: no-cache, no-store` yanıtını verir (testle doğrulanır). Caddy `/api/live*` yanıtına önbellek başlığı eklemez. Servis işçisinin `/api/` muafiyeti hub yolunu kapsar.
- **`Origin` denetimi yok.** ASP.NET Core WebSocket ara katmanı varsayılan olarak `Origin` başlığını **denetlemez** (`WebSocketOptions.AllowedOrigins` boş). Bugünkü koruma, oturum ve cihaz çerezlerinin ikisinin de `SameSite=Strict` olmasıdır: başka bir sitenin açtığı WebSocket çerezleri taşımaz. Alan adı belli olunca `AllowedOrigins` ile `https://stok.<firma>.com.tr` yazılması düşünülür.
- **Yeniden başlatma ve dağıtım.** `publish.sh` servisi yeniden başlatınca tüm bağlantılar düşer; istemciler otomatik döner ve her cihaz bir kez tazeler. Eski kabuk yeni sunucuyla çalışır (tel biçimi geriye uyumlu, bilinmeyen alanlar yok sayılır).
- **Güvenlik duvarı.** Yeni port yok (443).
- **Kırpılmış yayın, F-12.** `dotnet publish -c Release` çıktısı uyarısız derlendi ve SignalR istemci dosyaları `wwwroot`'ta, ama **hub mesajının kırpılmış derlemede çalışma zamanında çözüldüğü (kaynak üretimli `LiveJsonContext`) hiç denenmedi**. Kırpılmış yayın **iki cihazla bir kez** çalıştırılır: giriş, ikinci cihazda ürünü aç, ilkinde çıkış yap; ikincide miktar değişir ve konsolda "type/serialization" hatası yoktur.
- **iPhone ana ekran uygulaması.** Ayrı cihazdır (ADR 0004). Arka plana alıp dönünce bağlantının yenilendiği ve tek tazeleme yapıldığı denetlenir (iOS arka planda WebSocket'i öldürür; istemci 30 sn'den uzun gizli kalındıysa yeniden bağlanır).
- **`Live` ayarları.** Üretim `appsettings` dosyasında `Live` bölümü gözden geçirilir (varsayılanlar: `CoalesceMs` 250, `MinIntervalMs` 1000, `BulkMinIntervalMs` 10000, `AccessCacheSeconds` 10, `SweepSeconds` 30, `MaxConnectionHours` 12, `SendTimeoutSeconds` 5, `QueueCapacity` 4096). Hatalı değer sunucuyu açılışta durdurur; yanlış yazı hemen görülür.
- **Canlı kabul.** F-1 (negotiate 200, WebSocket 101, konsol temiz), F-3 (iki cihazda çıkış), F-7 (kısıtlı izinli ikinci kullanıcı), F-10 (servis yeniden başlatma: gösterge çıkar, dönünce bir tazeleme) canlıda yeniden koşulur. Sunucu günlüğündeki "Live connection … opened" ve "Live Stock sent to N of M open connections" satırları işletim denetimidir.

**2026-12-21 — sahip kararı: canlıya geçiş T2 sonrasına ertelendi; 18, T2 bitince yapılır.** İş T1-18 numarasıyla kalır ve T2'nin son adımıdır (T2 klasöründe kopyası açılmadı). VPS, o canlıya geçişten yaklaşık 2 hafta önce satın alınır. O gün ayrıca: açılış Excel'i güncel haliyle yeniden alınır; o anda açık olan ayırma, sipariş ve yoldaki mal açılıştan sonra belge olarak girilir; yukarıdaki devir notları T2'nin eklediği ekran, göç ve ayarlarla birlikte gözden geçirilir.

**2026-12-27 — T2-04'ten.**
- **Firma adı ilk açılıştan önce ayarlanır:** `Organization:CompanyName` (ortam değişkeni `Organization__CompanyName`). Teslim fişi bu adı basar; firma satırı yalnız ilk açılışta oluşur; sonra ad ve logo Firma Bilgileri ekranından değişir (2027-01-01, ADR 0033). Ayarlanmazsa fişte "Firma" yazar.
- **Sahip kontrolleri:** iPhone tuş takımında virgülle miktar ve fiyat girilir; toplama listesi ve teslim fişi gerçek yazıcıda A4 basılır; iPhone kamerasıyla bir toplama yapılır.
- **Geri dönüş:** Reporting `AddSalePriceViews` Inventory `AddPickingAndDelivery`'den önce geri alınır; toplama, teslim fişi ya da fiyat düzeltmesi varsa geri dönülmez, yedekten dönülür (ADR 0017).

**2026-12-29 — T2-08'den.**
- Depodan mal isteyecek satış personeline depoda **Görüntüle** erişimi verilir; yoksa "Depodan getir" düğmesi görünmez.
- "Perakende" carisi ilk açılışta cari serisinden bir kod alır. Başka kurulumda hazırlanmış bir cari Excel'inde o kod başka bir unvanla geçerse satır reddedilir; Kod sütunu boş bırakılır (ADR 0021).

**2026-12-30 — fiyat ondalığı (ADR 0018, 0013).** Göç çifti `WidenDerivedPrices` (Inventory) ve `ReadDerivedPrices` (Reporting). Dörtten çok ondalıklı ilk birim fiyat yazıldıktan sonra (ör. 12'lik kutusu 100 TRY olan ilk kutu satışı ya da alışı) Inventory göçü geri dönmez (THROW 50010); tek yol yedekten dönmektir. Geri dönüşten önce, Reporting göçüne dokunmadan buna bakılır.

**2026-12-31 — T2-14'ten (zamanlanmış işler, ADR 0027).**
- Bir iş açılacaksa gece yedeği **03:00'ten önce** alınır (ör. 02:00): işin o gece sildiği kayıtlar yedekte bulunur. İşin saati ekrandan değiştirilirse yedek yine ondan önce olmalı.
- Göçler yeni bir şema ekler: `jobs`.
- Bir iş çalışırken servis yeniden başlatılırsa (dağıtım dahil) çalışma "Yarıda kaldı" olur ve kendiliğinden yinelenmez; kalanı sonraki çalışma siler.

**2026-12-31 — eski pencereden kayıt (ADR 0028).**
- 5 yeni göç: `CardRowVersions` ve `EquivalenceRowVersions` (Catalog), `CardRowVersion` (Parties), `BranchRowVersion` (Organization), `DefinitionRowVersions` (Inventory). Gerçek verinin bir kopyasında 2026-12-31'de denendi.
- Cihaz kurtarma komutu, kalan tek yönetici işyeri ağıyla kısıtlı olduğunda da işe yaramalıdır.

**2026-12-31 — hazırlık yazıldı (uygulama, `deploy/`, `docs/yonetim-rehberi.md`).** Sahibin izleyeceği yol rehberdedir; aşağıdakiler geliştirici içindir.
- **Bu notlardan yapılanlar:** yönlendirme başlıkları (yalnız loopback vekil), HSTS, kalıcı anahtar klasörü, hub için `Site:Origin`, `AllowedHosts`, açılışta `READ_COMMITTED_SNAPSHOT`/snapshot denetimi, tanımadığı göçü olan veritabanında durma, yayınlanan istemcinin önbellek başlıkları. Bir ayar eksik ya da yanlışsa uygulama açılmaz ve nedenini yazar.
- **Kurtarma:** `otomasyon-admin status | approve-device | clear-work-network | activate | reset-password`. Yukarıdaki "bütün cihazları iptal etme" ve SQL ile bayrak kaldırma adımlarının yerini alır.
- **Giriş koruması:** onaylı cihazı olmayan tarayıcının yanlış şifreleri hesabı kilitlemez, ayrı sayılır (ad ve ağ başına 5, ad başına 35, 15 dakika; 2027-01-02'ye kadar 50); adres başına dakikada 30 giriş (`Identity:SignInsPerMinute`). Onaylı cihazdan gelen yanlış şifreler cihaz başına ayrı sayılır (ADR 0004). Başarısız girişler günlüğe yazılır.
- **İşlem anahtarı (11 N6) kararı:** stok ve sipariş yazan bütün uçlar anahtarı ister. Maliyet ve satış fiyatı düzeltmesi ile mal kabul denetimi anahtarsız kaldı; durum denetimi korur.
- **Ayrılıklar:** yedek cron ile değil systemd zamanlayıcısıyla çalışır; sunucuda 7, dışarıda 30 gün durur. SSH, işyerinin sabit IP'si verilmezse yalnız anahtarla ama her adresten açıktır.
- **Hiç denenmeyenler:** betikler gerçek bir Ubuntu'da çalışmadı (yalnız taklit komutlarla, `deploy/tests/run.sh`); Caddy, sertifika, systemd, iPhone. Gerçek veriden önce rehberin 6. bölümündeki prova yapılır.

**2026-12-31 — sahipte kalan denemeler (T1 ve T2'nin bütün iş kayıtlarından toplandı).** Yalnız gerçek cihazda yapılabilenler; kod ve testler hazırdır.

Gerçek yazıcı (A4):
- [ ] raf etiketi sayfası; basılan etiket iPhone kamerasıyla okunur (T1-09)
- [ ] toplama listesi ve üstündeki "Yok" sütunu (T2-04, 05)
- [ ] teslim fişi (T2-04), sevk fişi (T2-06), dağıtım listesi (T2-09)

iPhone (HTTPS gerekir: geçici tünel ya da canlı adres):
- [ ] kamerayla tarama, toplama, raflama ve sayım (T1-16, T2-02, 04, 10)
- [ ] sayı tuş takımında virgülle miktar ve fiyat (T2-04)
- [ ] bir "Bulunamadı" işareti (T2-05)
- [ ] Safari ve ana ekran uygulaması ayrı cihaz olarak onaya düşer (T1-03)
- [ ] iki cihaz arasında canlı güncelleme; arka plandan dönünce yenilenme (T1-17)

Bilgisayar:
- [ ] Min/Maks Excel dosyası gerçek Excel'de açılır, doldurulur ve geri yüklenir (T2-07)

Kararlar ve bilgiler:
- [ ] firma adı: `Organization:CompanyName` yalnız başlangıç değeridir; ad, logo, adres ve vergi bilgileri açılıştan sonra **Firma Bilgileri** ekranından yazılır ve değişir
- [ ] teklif PDF'i sunucuda (Ubuntu) bir kez üretildi ve "ğşıİçöü ₺ €" düz ve kalın yazıda doğru görüldü (CRM-06; geliştirme bilgisayarında Linux yoktu)
- [x] satış personeli depoyu görür: depoda **Görüntüle** erişimi (T2-08; sahibinin kararı, 2027-01-01)
- [ ] bu erişim canlı sistemde her satışçıya **Kullanıcılar** › **Lokasyon erişimi** ile verildi
- [ ] alan adı ve VPS satın alma
- [x] sunucu dışı yedeğin yeri: Google Drive (2027-01-01); kurulumu `docs/yonetim-rehberi.md` 5. bölümde, gerçek hesapla denenmedi
- [x] hareketi geri alma: Yönetici ve Şube Sorumlusu (2027-01-01; başlangıç rolleri zaten böyle)
- [x] logo: geçici simgeyle başlanır, sahibi sonra ayarlardan değiştirir (CRM işinin firma ayarları ekranı)

**2027-01-01 — giriş izni (CRM son denetimi).** İlk kullanıcılar açılmadan önce **Roller & İzinler** ekranında Satış Personeli, Depo Personeli ve Şube Sorumlusu görevlerinde **Giriş** izninin işaretli olduğuna bakılır. Program bu izni görevi ilk oluştururken verir; geliştirme verisinde üçünde de yoktu, kimin kaldırdığı kayıtlarda görünmüyor. İzin yoksa kullanıcı onaylı cihazdan bile "Bu cihazdan giriş yetkiniz yok" uyarısını alır.

**2027-01-02 — masaüstü uygulaması (`.scratch/masaustu/`, ADR 0034-0037).** Program bitti; sahibin izleyeceği yol rehberin 15. bölümündedir. Yeni göç: `DesktopSessions` (Identity).

İlk yayından önce:
- [ ] imza anahtarı bir kez oluşturuldu (`deploy/masaustu-paket.sh --anahtar-olustur`): açık yarısı GitHub'da, özel yarısının kopyası USB bellekte
- [ ] `deploy/publish.env` dosyasına `OTOMASYON_ADRES` yazıldı
- [ ] dört bilgisayarın `winver` sonucu alındı; Windows 11 olanlarda Akıllı Uygulama Denetimi'nin durumuna bakıldı

Sunucu açıldıktan sonra:
- [ ] ilk bilgisayar: kurulum dosyasının SHA-256 özeti denetlendi, program çift tıklayarak kuruldu, simgeleri geldi, cihaz onaylandı
- [ ] iki Windows 10 bilgisayarda kurulum ve giriş; çalışmazsa orada tarayıcı kullanılır (S91)
- [ ] Epson L3250'den her kâğıttan birer tane basıldı; kenarlar ve ölçek doğru

Denenmeyenlerin tam listesi `.scratch/masaustu/spec.md` içinde "Henüz denenmeyenler" başlığındadır.

**2027-01-02 — yanlış şifre sayımı.** Yeni göç: `WrongPasswordCounts` (Identity); yalnız yeni bir tablo ekler. Güncelleme anında kilitli olan herkes içeri alınır.

Ne zaman düzeltileceğine karar verilmemiş kusurlar:
- **canlıya geçişten ÖNCE karar verilecek:** tarayıcıda geç gelen bir cevap çıkışı geri alabilir ya da sıradaki kişiyi öncekinin oturumuna sokabilir (`.scratch/masaustu/issues/12-gec-gelen-cevap-cikisi-geri-aliyor.md`)
- **canlıya geçişten ÖNCE karar verilecek:** Stok Giriş ve Stok Çıkış'ta cevabı gelmeyen bir kayıt, lokasyon değiştirip dönünce iki kez işlenebilir (`.scratch/masaustu/issues/14-cevapsiz-kayit-lokasyon-degisince-iki-kez.md`)
- yanlış şifre, canlı bağlantı ve lokasyon düzeltmelerinde görülen küçük eski kusurlar ve test boşlukları (`.scratch/masaustu/issues/13-uc-kusur-sonrasi-kucuk-kusurlar.md`)
- daha önce görülen öteki küçük kusurlar (`.scratch/solid-duzenleme/issues/10-possible-bugs.md`, "Left, all low")
