# Açılış stoğu dosya özetine bağlı parçalarla yazılır; açılış bir kart ve raf için bir kez, düzeltme sayımla yapılır

Issue 14, 13'ün içe aktarım motoruna (ADR 0011) bir şablon ekler: `acilis-stogu` ("Açılış stoğu"). Şablon sahibin stok Excel'ini okur; eksik kartları, markaları ve rafları kendisi açar ve stoğu `IStockPosting` ile `MovementKind.OpeningBalance` olarak yazar. Şablon Inventory'de `AddScoped<IImportTemplate, …>` ile kaydedilir; deneme, hata raporu ve dosya özeti bağı motordan gelir.

- **Sütunlar ve takma adlar.** Başlıklar Türkçe ve kanonik adlarıyla yazılır; sahibin başlıkları takma ad olarak da okunur: Marka; Kategori ← Tür; Ana kod ← Ürün Kodu; Tam kod ← Ürün Adı; Miktar ← Stok; Birim; Muhafaza durumu ← Muhafaza_Durumu, Muhafaza Durumu; Raf kodu; Lokasyon kodu ← Lokasyon; Giriş tarihi. `ExcelColumn.Aliases` ortak okuyucuya bu işte eklendi. Bir dosya aynı sütunun iki başlığını birden taşırsa reddedilir ("İki sütun aynı alanı gösteriyor: …"). `Ana kod` girdi değil, tam koddan türetilenle karşılaştırılan denetimdir.
- **Kimlik ve parça.** `ImportId` dosya özeti, şablon ve firmadan türetilir (ADR 0011). Bir parça, tek lokasyonun dosya sırasındaki en çok 500 satırıdır. Her parça tek bir `OpeningBalance` hareketidir: `DocumentRef(OpeningImport, ImportId)` altında, `IdempotencyKey` = `import-{ImportId:N}-{parçaNo}`; her dosya satırı kendi defter satırını bırakır. Partilerin `SourceDocument` değeri `OpeningImport(ImportId)`'dir: farklı aktarımların aynı gün partileri ayrı kalır, aynı aktarımınkiler birleşir.
- **K1 – Açılış bir kart ve raf için bir kez yazılır.** Aynı dosya yeniden yüklenirse yazılmış parçaların satırları "Aynı" olur (parça anahtarından anlaşılır); kalan parçalar yazılır. Başka bir aktarımın (ya da geliştirme tohumunun) aynı (kart, raf) çifti üzerindeki geri alınmamış `OpeningBalance` hareketi satır hatasıdır: "Bu kart bu rafa daha önce açılış olarak yazılmış (DEPO1 / AA07, 09.12.2026). Açılış bir kart ve raf için bir kez yazılır; yanlışı Raf Sayımı (gerekçe 'Açılış stoğundaki hata'), eksiği Stok Giriş › Düzeltme girişi ile düzeltin." Ters kayıtla geri alınmış açılış sayılmaz. Denetim hem denemede hem yazmada yapılır. Kapsam yalnız açılış hareketleridir: Stok Giriş ile girilmiş stok korunmaz.
- **K2 – Muhafaza.** Boş hücre açıkça `Belirtilmemiş` olarak gönderilir; motor tek başına bunu takipli kategoride Kutulu yapardı. Adı yazılı durum, aktif olanlar arasında katlanarak eşlenir; bilinmeyen ya da pasif ad hatadır. Takipsiz kategoride yazılı durum toplu uyarıdır ve satır `Belirtilmemiş` ile yazılır.
- **K3 – Tarih.** Giriş tarihi hücresi doluysa o geçer, boşsa ekrandaki Açılış tarihi (`openingDate`, varsayılan bugün, İstanbul). İkisi de gelecekte olamaz. Tarih her satırda açıkça gönderilir; motorun "boşsa bugün" davranışına güvenilmez, böylece gece yarısını aşan bir yazma günleri bölmez. Üretim Tarihi hiç okunmaz (bilinmeyen sütun uyarısı).
- **K4 – Birleşme.** Dosya içi tekrar anahtarı yoktur. Aynı (kart, raf, muhafaza, giriş tarihi) satırları motor üzerinden tek bakiyede birleşir; deneme birleşmeleri sayar.
- **K10 – Parça içi sıra.** Her parça için sırayla ve her biri kendi transaction'ında: raflar (`BinWriter`), kartlar (`IOpeningCards.OpenAsync`; dosyanın yeni markaları ilk karttan önce), sonra tek hareket. Üçü tek atomik işlem değildir: hareketi yazılamayan bir parçanın yeni rafları ve kartları (boş) kalır.
- **Kart kimliği.** `IOpeningCards` `Catalog.Contracts`'tadır (`PlanAsync` hiçbir şey yazmaz, `OpenAsync` açar, `FinishedAsync` arama dizinini bir kez yeniler). Catalog'un başka bir modüle açık tek kart yazma girişidir (ADR 0001). Var olan kart hiç değiştirilmez; yeni kartın takip tipi Yok, adı tam kod, durumu aktiftir; kategori ve birim satırdan gelir.
- **İzin.** `Inventory.OpeningStock.Import` (Stok › Açılış Stoğu › Excel'den içe aktar). Başlangıç rolü yoktur: yalnız her izne sahip yönetici kullanır; Roller'den verilebilir.

## Considered Options

- **Firma için tek açılış.** Reddedildi. Bir mağaza ile bir depo ayrı dosyalarla açılamazdı; unutulan bir satır sonradan eklenemezdi. Karar kart ve raf çiftindedir.
- **Açılışı ters kayıtla geri alan ekran.** Reddedildi (kapsam). Defterin ters kaydı hazırdır ve geri alınmış açılış K1'i tetiklemez; ekran sonra eklemeli olarak yazılabilir.
- **Her yüklemede bütün açılışı yeniden hesaplamak.** Reddedildi. Defter değişmez; yanlış açılış sayımla ve Düzeltme girişiyle düzeltilir.
- **Bütün dosya tek transaction'da.** Reddedildi. 60.000 satırda kilitler ve işlem günlüğü şişerdi (ADR 0011 ile aynı gerekçe).
- **Motorun "boşsa bugün" tarihine güvenmek.** Reddedildi. Gece yarısını aşan bir yazma aynı dosyayı iki güne bölerdi.

## Consequences

- **Ölçüm** (`OpeningImportBenchmark`, LocalDB, her senaryo ayrı süreçte; 60.000 satır, 2 lokasyon, ~2.000 yeni raf, %3 birleşen satır, 120 parça):

  | Ölçüm | A: 50.000 yeni kart dosyayla açılır | B: 50.000 var olan kart | Eşik (A / B) |
  |---|---|---|---|
  | Temiz deneme | 3,2 s | 3,9 s | ≤ 60 s / ≤ 40 s |
  | %2 hatalı karışık deneme | 5,9 s | 4,2 s | |
  | Yazma | 48,2 s | 29,5 s | ≤ 180 s / ≤ 90 s |
  | Parça başına | 0,40 s | 0,25 s | ≤ 1,5 s |
  | Tepe çalışma kümesi | 536 MB | 667 MB | ≤ 700 MB |
  | İkinci yükleme (deneme + yazma, hepsi "Aynı") | 1,1 s + 1,1 s | 1,0 s + 1,1 s | ≤ 30 s |

  A senaryosunda defter 120 hareket, 60.000 satır ve 58.200 bakiye bıraktı. B'de kartlar önce kart şablonuyla yazıldı (27,0 s).
- Her parça bir stok yazıldı olayı (`IStockPostedHandler`) üretir: 60.000 satırda yaklaşık 120 olay.
- Parçalar bağımsız olduğundan yazma yarıda kalabilir; kurtarma aynı dosyayı yeniden yüklemektir. Yarıda kalan parçanın boş kart ve rafları kalır; zararsızdır.
- `openingDate` dosya özetine ve `ImportId`'ye girmez; durmuş bir aktarımı başka bir tarihle bitirmek kalan parçaları yeni tarihle yazar.
- K1 yalnız açılış hareketlerini korur. Stok Giriş ile aynı rafa girilmiş mal açılışı engellemez ve açılış da onu denetlemez.
