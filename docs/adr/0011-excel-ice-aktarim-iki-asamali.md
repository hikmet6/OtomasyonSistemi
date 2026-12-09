# Excel içe aktarım iki aşamalıdır: deneme hiçbir şey yazmaz, yazma denemedeki dosyanın özetine bağlıdır ve parça parça yeniden başlatılabilir

Issue 13 ortak bir içe aktarım motoru kurar (`Otomasyon.Infrastructure/Excel`: `ImportEngine`, `ExcelSheetReader`, `ExcelBuilder`). On bir şablon bu motoru kullanır: ürün kartları, min/maks, ana kodlar ve ölçüler, kayış profilleri, ek kod sözlüğü, sınıf ilişkileri, ana kod eşleri, kart istisnaları, eşdeğer grupları, cariler ve raflar. Her şablon bir `IImportTemplate`'tir: sütunlarını, doğal anahtarını, doğrulamasını (`ValidateAsync`) ve yazmasını (`ApplyAsync`) kendi modülünde tanımlar. ClosedXML yalnız Infrastructure'da kullanılır.

- **Durumsuz iki aşama.** Kullanıcı dosyayı önce **dener** (`POST /api/excel/imports/{şablon}`). Deneme bütün dosyayı okur, her satırı doğrular ve satır bazında Yeni / Güncellenecek / Aynı / Hatalı raporu döner. Veritabanına, sayaçlara ya da eşdeğerlik sürümüne hiçbir şey yazmaz ve olay yayınlamaz. Rapor dosyanın SHA-256 özetini taşır. **Yazma** (`?commit=true&expectedHash=…`) aynı dosyanın yeniden yüklenmesidir. Sunucuda dosya ya da deneme sonucu saklanmaz. Özet tutmazsa yazma 409 ile reddedilir ("Dosya denemeden sonra değişmiş; önce yeniden deneyin.").
- **Bütün dosya doğrulanmadan yazma başlamaz.** Yazma da önce bütün dosyayı yeniden doğrular. Tek bir hatalı satır varsa hiçbir satır yazılmaz (200, `Committed = false`).
- **Parça parça yazma.** Satırlar şablonun parça boyuyla (`BatchSize`: kart 500, raf 1000; küçük şablonlar tek parça) ayrı transaction'larda yazılır. 50.000 kart tek transaction'da yazılmaz. Bir parça yazılırken geçersiz çıkarsa (deneme ile yazma arasında biri aynı kaydı açtıysa) yazma durur. Yazılmış parçalar kalır ve rapor neyin yazıldığını söyler. Aynı dosya yeniden yüklenince yazılanlar "Aynı" ya da "Zaten var" çıkar, kalanı yazılır.
- **Deterministik kimlik.** `ImportId` = SHA-256(özet + şablon + firma) değerinden türetilir. Günlük satırı ve 14'ün parça anahtarları (`import-{ImportId}-{parça}`) bu kimliği kullanır.
- **Dosya içi tekrar.** Aynı doğal anahtar dosyada iki kez geçerse ilk satır geçerlidir, sonrakiler "N. satırla aynı" hatası alır. Satırlar sessizce birleştirilmez.
- **Kip (S1 = b).** Varsayılan kip "Yalnız yeni kayıt ekle"dir: var olan kayıt "Zaten var" olur ve dokunulmaz. "Var olanı da güncelle" kipinde yalnız dolu hücreler yazılır. Boş hücre "dokunma" demektir ve Excel'den değer silinmez. Kilitli bir alanı değiştirmeye çalışan satır hatalıdır (ör. stok hareketi olan kartın takip tipi). Hiçbir şablon kayıt silmez.
- **Eksik tanım (S2 = b).** Bilinmeyen marka yalnız "Onayla ve yaz" ile açılır. Deneme bunu "n yeni marka açılacak: …" notuyla söyler. Kategori, birim, lokasyon ve tedarikçi hiçbir zaman açılmaz; bilinmeyeni hatalı satırdır.
- **İzin.** `*.Import` izni tek başına yazma yetkisidir; `Manage` ayrıca aranmaz. Şablon dosyasını indirmek de `Import` ister. Dışa aktarım hem `*.Export` hem listenin görüntüleme iznini ister.
- **Aynı anda tek yazma.** Firma başına bir yazma çalışır; ikincisi 409 alır ("Başka bir içe aktarım sürüyor"). Deneme serbesttir. Kilit süreç içidir, tek sunucu varsayımıyla (ADR 0006).
- **Güvenli okuma.** Dosya açılmadan önce boyut (40 MB), açılmış boyut (256 MB) ve satır sayısı (100.000) denetlenir. Makrolu dosya reddedilir. Dış bağlantılar hiç açılmaz; hücrelerin kayıtlı değeri okunur. Hücre içeriği günlüğe yazılmaz: günlükte yalnız şablon, `ImportId`, kullanıcı ve sayılar bulunur.

## Considered Options

- **Sunucuda hazırlanmış (staged) dosya ya da tablo.** Reddedildi. Saklama, temizlik ve başka kullanıcıya sızma sorunu getirirdi. Durumsuz özet eşleşmesi aynı güvenceyi saklamadan verir; bedeli dosyanın iki kez yüklenmesidir.
- **Bütün dosyayı tek transaction'da yazmak.** Reddedildi. 50.000 kartta kilitler ve işlem günlüğü şişerdi; ekranlar yazma bitene kadar beklerdi.
- **Kendi OpenXml okuyucusuyla başlamak.** Reddedildi. ClosedXML 50.000 × 14 hücreyi 2,6 s'de ve 273 MB tepe bellekle okudu (Adım 0). `ExcelSheetReader`/`ExcelBuilder` arayüzü gerekirse geçişi izole eder.
- **Kart için veritabanında benzersiz `(Marka, NormalizedDesignation)` indeksi.** Reddedildi. Mevcut veride tekrar olabilir ve ekranın kart açma yolunu kırardı. Anahtar uygulama düzeyinde, toplu sorguyla denetlenir.
- **Satır başına iç kod sayacı (`UPDATE … OUTPUT`).** Reddedildi. Kategori başına blok ayırma 50.000 numarayı 27 ms'de verdi; satır başına yol 10,3 s sürdü (Adım 7).

## Consequences

- **Ölçüm** (`ExcelImportBenchmark`, LocalDB, 50.000 kart). Deneme 2,2 s sürdü; %2 hatalı ve %2 tekrarlı karışık dosyanın denemesi 4,9 s. Yazma 19,9 s sürdü: 100 parça, parça başına yaklaşık 200 ms. Test sürecinin tepe belleği 466 MB oldu (sunucu aynı süreçte). Eşdeğerlik hesabı yazma bittiğinde zaten bitmişti. 50.000 kartın dışa aktarımı 10,7 s sürdü; yönetilen bellek en çok 109 MB arttı. Eşikler: deneme ≤ 60 s, yazma ≤ 180 s, dışa aktarım ≤ 30 s ve ≤ 500 MB.
- Yazma yarıda kalabilir (yarış ya da altyapı hatası). Kurtarma yolu aynı dosyayı yeniden yüklemektir.
- Benzersiz kart anahtarı uygulama düzeyindedir. İki yönetici aynı kartı aynı anda başka yollardan açarsa tekrar oluşabilir; içe aktarım yazması bunu "Zaten var" olarak yeniden değerlendirir.
- Güncelleme kipinde son yazan kazanır; `RowVersion` aranmaz ve rapor bunu söyler.
- İçe aktarım bittikten sonra arama dizini ve eşdeğerlik anahtarları mevcut arka plan yolundan bir kez yenilenir. Açık ekranlar kendiliğinden yenilenmez (17).
- Dışa aktarım ortak bir uçtur (`GET /api/excel/exports/{anahtar}`, `IExportSource`). Ekranın kendi sorgusunu okur, 100.000 satırı aşan listeyi reddeder ("Çok fazla satır; filtreyi daraltın.") ve metni her zaman metin hücresi olarak yazar; `=1+1` ya da `@SUM(A1)` formül olarak açılmaz (formül enjeksiyonu). Göremediği sütun (fiyat, KVKK) kullanıcıya hiç yazılmaz.
