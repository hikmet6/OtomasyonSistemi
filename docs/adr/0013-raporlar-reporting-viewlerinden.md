# Raporlar `reporting` şemasındaki salt okunur view'lerden okunur; view'ler diğer modüllerin tablosunu yalnız okur

Durum: kabul edildi (2026-12-16; düzeltme turu 2026-12-16).

Issue 15 üç rapor (Hareket Geçmişi, Stok Durumu, Raf İçeriği) ve Geri al ekler. Raporlar 50.000 kartlık, yüz binlerce bakiye ve defter satırlı veride lokasyon erişimiyle sınırlı, süzgeçli ve sayfalı okunur; ürün kodu, marka ve kategori üstünden süzülür ve sıralanır. Plan bu okuma için `reporting` şemasını ayırmıştı; bu iş boş duran Reporting modülünü gerçek bir modül yapar.

- **Modül.** `src/Modules/Reporting` (`Otomasyon.Modules.Reporting`, `…Reporting.Contracts`). `ReportingDbContext` salt okunurdur: view varlıkları keyless ve `ToView`, her sorgu `AsNoTracking`, hiçbir kod `SaveChanges` çağırmaz, hiçbir view'e yazılmaz. Kendi geçmiş tablosu `reporting.__EFMigrationsHistory`'dir; göçler **Inventory ve Catalog'dan sonra** uygulanır, çünkü view'ler onların tablolarına bağlıdır. `reporting` şemasına yalnız Reporting göçleri dokunur.
- **View'ler** (el yazısı `CREATE OR ALTER VIEW`, `SCHEMABINDING` yok, `Down` düşürür):
  - `reporting.Movements`: hareket başına bir satır (başlık, `LineCount`, `BranchId`, `ReversedByMovementId`, `DocumentCode`). `BranchId` hareketin kendi sütunudur (`StockMovements.BranchId`, aşağıda).
  - `reporting.MovementLines`: kalem başına bir satır (başlık + satır, raf, lokasyon, muhafaza, parti, fiyat ve parti maliyeti). Katalog tablosuna bağlanmaz; ürün kodu, tam kod, birim ve marka sayfa başına `IProductCatalog` üstünden gelir. Lokasyonu hareketinkidir (bir hareket tek lokasyondadır; T2-06'dan beri transfer teslim almanın ikinci lokasyonu `ToBranchId`'dedir, ADR 0020).
  - `reporting.Documents(Kind, Id, Code)`: ayırma (`AYR-…`) ve sayım (`SAY-…`) kodları.
  - `reporting.StockBalances`: bakiye başına bir satır; yalnız `Quantity > 0` (süzgeçli indeksler yalnız bu sabite eşleşir, ADR 0007: sıfır satırlar defterde kalır, rapora girmez). Ürün boyutu (kod, tam kod, marka, kategori, birim) burada birleşir.
  - `reporting.CategoryTree(RootId, DescendantId)`: kategori alt ağacı (kendisi dahil).
  - T2-03 ekleri (ADR 0016): `Documents` müşteri siparişini satırdaki belge türüyle (1 ya da 2) verir; yeni `reporting.Allocations` (ürün × lokasyon tahsisi, yalnız sıfırdan büyük) Stok Durumu'nun Satılabilir ve Tahsisli kolonlarını besler.
  - T2-01 ekleri (ADR 0015): maliyet alanları geçerli maliyeti verir, `Documents` mal kabulü (`MK-…`) de taşır, yeni `reporting.PendingReceipts` Stok Durumu'nun Kontrolde kolonunu besler.
  - T2-04 ekleri (ADR 0018): `MovementLines` satışta ve teslimde geçerli satış fiyatını verir (Reporting göçü `AddSalePriceViews`, Inventory'nin `SalePriceCorrections` tablosunu okur).
  - T2-11 ekleri (ADR 0024, göç `AddSalesReportViews`): üç view. `SaleLines` geçerli satış ve teslim satırlarıdır (hareket, satır ve fiyat düzeltmesi tablolarından, `MovementLines` üstünden değil), `Reservations` Ayırma belgeleri, `Conditions` muhafaza durumları. `reporting` view'leri artık `catalog.ProductUnitLink`'i de okuyabilir (birim çarpanı); izin listesi `ReportingBoundaryTests`'tedir. T2'nin satış raporları aşağıdaki "Consequences" notundaki gibi `MovementLines`'a ve ters hareket eksisine değil, `SaleLines`'a dayanır.
- **ADR 0001'in tek, dar istisnası.** View'ler başka modüllerin tablolarını (Inventory tabloları ve `catalog.Products/Brands/Categories/Units`) **yalnız okur**. Ürün boyutu süzgeç ve sıralama için `StockBalances`'ta birleşir. Kullanıcı, cari ve lokasyon adları view'de değildir: sayfa başına tek okumayla `*.Contracts` üzerinden gelir (`IUserDirectory`, `IPartyDirectory`, `IBranchDirectory`, `IProductCatalog`). Modül birbirine yine yalnız `*.Contracts` ile uzanır. `ReportingBoundaryTests` şunları denetler: yalnız Reporting `reporting.`'a başvurur; hiçbir modül (Api hariç) Reporting'e referans vermez; Web projeleri yalnız `Reporting.Contracts`'ı görür; view'ler yalnız bu izin listesindeki tabloları okur; Reporting kodu göçleri dışında başka bir modülün şemasını anmaz.
- **Hareket metinleri `Inventory.Contracts.MovementTexts`'tedir.** Tür, belge ve "nereden → nereye" adlarını sunucu (rapor ve Excel) ile ekran aynı kaynaktan kullanır. Reporting.Contracts'ın Inventory.Contracts'a başvurması yasak olduğundan ortak yer budur; `MovementRules.KindName` ona devreder.
- **Okuma kuralları.** İki aşamalıdır: önce ince anahtar sayfası, sonra yalnız o sayfadaki satırların adları ve ayrıntısı; derin `skip` ve Excel dilimleri bu yüzden ucuzdur. Sıralama sabit ve kararlıdır (hareket yeni → eski `(CreatedAt DESC, Id DESC, LineNo)`). Hareket raporlarında toplam 10.000'e kadar tam sayılır, fazlasında `TotalIsCapped` olur ve ekran "10.000+" yazar; stok raporlarında toplam tamdır. Ekran okuması bir kilit tutmaz (veritabanında RCSI açıktır, ölçüm testi bunu okur).
- **Excel dışa aktarımı tek SNAPSHOT işleminde okur.** Dosya 500'lük sayfalarla okunur. Her sayfa ayrı bir deyim olduğundan, dışa aktarım sürerken yazılan bir hareket yeni → eski listede satırları bir sayfa iterdi (aynı satır iki kez). Bir bakiyeyi sıfırlayan satış da sonraki satırları çekerdi (bir satır eksik). Bu yüzden beş rapor kaynağı bütün sayfaları tek bir `SNAPSHOT` işleminde okur (`ExportSnapshot`). Dosya, dışa aktarımın ilk okumasındaki listedir. SNAPSHOT okuyucusu kilit tutmaz, yazmalar beklemez. Reporting göçü `AllowSnapshotExports` veritabanında `ALLOW_SNAPSHOT_ISOLATION ON` yapar. Rapor ekranları varsayılan yalıtımda kalır (T2-07'nin ikmal ekranları için aşağıdaki ek nota bakın). T2-04'ten beri Inventory'nin dört dışa aktarımı da (toplama listeleri, toplama satırları, Gidecekler, teslim fişleri) aynı biçimde tek SNAPSHOT işleminde okur (`InventoryExportSnapshot`), yani onlar da bu Reporting göçüne bağlıdır. T2-05'in Bulunamayanlar dışa aktarımı da böyledir (ADR 0019). 2026-12-30'dan beri daha eski Inventory dışa aktarımları (sipariş, sayım, sayım farkları, mal kabul, uyuşmazlık, raflama, Raflar) ile Ürün kartları, Min-maks, Ana kodlar ve Cariler de böyledir; Catalog ve Parties kendi `SnapshotReads<TContext>`'ini kullanır. Snapshot içinde **yazılmaz**: listenin eskimiş durumlarını düzelten okuma (sipariş, toplama, raflama) düzeltmeyi ilk sayfadan önce, kendi başına yapar. Yoksa düzeltilen satırın kilidi dosya bitene kadar kalır ve başkası aynı satırı düzelttiyse dosya 3960 hatasıyla düşer. **Ek not (T2-07, 2026-12-28):** İkmal Önerisi ve Min Altı / Maks Üstü de, hem ekranda hem (raporun) Excel'inde, stok ve açık transferleri tek SNAPSHOT'ta okur. SQL Server yalıtım düzeyini işlem bitince de havuzdaki bağlantıda tutar ve bütün modüllerin paylaştığı havuz onu geri almaz; bu yüzden aynı bağlantıyı sonradan alan başka bir istek 409 yerine 3960 hatasıyla 500 veriyordu. Artık her SNAPSHOT okuması `SnapshotReads<TContext>`'ten (`Otomasyon.Infrastructure`) geçer; okuma nasıl biterse bitsin düzeyi READ COMMITTED'a geri alır.
- **Lokasyon (K1) ve maliyet/fiyat (K2) uçta uygulanır.** View alanları taşır; hangisinin kime gideceğini uç belirler. Her uç ve her Excel kaynağı yalnız kullanıcının `IBranchAccess` ile gördüğü lokasyonları okur (erişilemeyen `branchId` 403). Alış fiyatı ve parti maliyeti yalnız `Inventory.Cost.View`, satış fiyatı yalnız `Inventory.Price.View` ile doldurulur; izinsizde alan JSON'a **hiç yazılmaz** (`null` değil) ve Excel'de sütun yoktur.
- **Geri al Inventory'de kalır.** `POST /api/stock/movements/{id}/reverse` (`Inventory.Movements.Reverse`) `IStockPosting.ReverseAsync` üstünden yazar; Reporting yazmaz. Uç işlem anahtarı istemez: `ReversesMovementId` benzersiz indeksi onu doğal olarak tekil yapar. Sayımdaki ya da pasif bir rafa takılan geri alma 409 döner, metin motorunkidir.

## Considered Options

- **Raporları Inventory servisleriyle yazmak.** Reddedildi. Ürün kodu, marka ve kategori süzgeci ve sıralaması için Inventory'ye 50.000 kimlik dolaşırdı ya da kod/ad süzgeci yapılamazdı.
- **Ürün boyutunu Contracts'la sayfa başına çözüp süzgeci kimlik listesiyle yapmak.** Reddedildi. Kategori, marka ve metin süzgeci 50.000'lik `IN` listesine dönerdi.
- **Her rapor için ayrı denormalize tablo.** Reddedildi. Defter değişmezdir ama bakiye ve ad boyutları değişir; senkron riski ve yeni yazma yolu getirirdi.
- **Dışa aktarımda anahtar sayfalaması (keyset).** Yerine SNAPSHOT seçildi. Beş kaynağın sıralamaları (lokasyon sırası bir `CASE` ifadesidir) imleç olarak taşınmaya zahmetlidir. SNAPSHOT ise beşini tek kuralla ve tek tutarlı anla çözer. Ölçümde süre ve bellek değişmedi.
- **Sıfır bakiye satırı temizliği.** Yapılmadı (sahibin kararı). Silme ile giriş arasında ADR 0007'nin yarışı vardır; ölçüm de gerektirmedi.

## Consequences

- **Kayma bekçisi.** `ReportingViewsTests`, bütün modül göçleri uygulandıktan sonra her view'i `SELECT TOP 0 *` ile derler; bir modül sütun adını değiştirirse test kırılır. `ReportingBoundaryTests` şema sınırını ve tablo izin listesini korur.
- **İndeksler ve hareketin lokasyonu.**
  - Inventory göçü `AddMovementUserIndex`: `IX_StockMovements_CreatedBy_CreatedAt (CreatedBy, CreatedAt) WHERE CreatedBy IS NOT NULL` (kullanıcı süzgeci).
  - Brief'in koşullu düzeltmesi 2 düzeltme turunda **uygulandı**. Lokasyonu tek olan okuyucuyla ölçümde küçük lokasyonun ilk sayfası 300,4 ms, hareketsiz bir lokasyon 525,5 ms, kullanıcı listeleri 272–284 ms çıktı; hepsi bütün defteri tarıyordu. Inventory göçü `AddMovementBranch` `StockMovements.BranchId` ekler; motor her harekete yazar (bir kayıt tek lokasyondadır). Var olan hareketleri aynı göç ilk kalemden doldurur: değişmezlik tetikleyicisi yalnız bu `UPDATE` için kapanır ve aynı işlemde yeniden açılır. İndeks: `IX_StockMovements_BranchId_CreatedAt (BranchId, CreatedAt DESC) INCLUDE (CreatedBy) WHERE BranchId IS NOT NULL`. Reporting göçü `ReadMovementBranch` view'leri bu sütuna bağlar.
  - `IX_StockQuants_Branch_Stocked` **gerekmedi**; sıfır satır temizliği yapılmadı.
- **Veritabanı ayarları, yetki ve geri dönüş** (yeniden inceleme F-2; 18'in devrinde de var).
  - Göçleri uygulayan oturum `db_owner`'dır. `AllowSnapshotExports` `ALTER DATABASE` ister; yalnız şema DDL yetkisiyle (`db_ddladmin`) uygulama açılışta bu göçte durur.
  - Bu göç ilk açılışta veritabanındaki açık işlemlerin bitmesini bekler. Unutulmuş bir SSMS işlemi ya da kapanmakta olan eski bir örnek açılışı zaman aşımına kadar tutar.
  - `READ_COMMITTED_SNAPSHOT` canlıda açık olmalıdır; yukarıdaki "kilit tutmaz" bu ayara dayanır. Hiçbir göç onu açmaz. Bugün açıksa, veritabanını EF'in `MigrateAsync`'i oluşturduğu içindir (EF'in `CREATE DATABASE`'i onu açar). Betikle oluşturulan ya da başka yerden geri yüklenen bir veritabanında `READ_COMMITTED_SNAPSHOT ON` ve `ALLOW_SNAPSHOT_ISOLATION ON` betikçe yapılır.
  - Geri dönüşte Reporting göçleri Inventory'ninkilerden **önce** geri alınır. `ReadMovementBranch` view'leri `StockMovements.BranchId`'yi okur ve schema-bound değildir: sütun onların altından düşerse düşürme başarılı olur, her rapor sorgu anında kırılır.
  - T2-03 geri dönüşü Reporting geri alındıktan sonra Inventory'de reddedilebilir; başlamadan önce ADR 0016'daki denetim yapılır.
  - T2-04 geri dönüşü aynı sıradadır (ADR 0017). `AllowSnapshotExports`'un gerisine dönmek SNAPSHOT iznini kapatır ve o durumda çalışan yeni sürümün Inventory dışa aktarımları (T2-07'den beri ikmal önerisi ve min/maks ekranları da) hata verir.
  - T2-06 geri dönüşü aynı sıradadır: `AddTransferViews` Inventory göçlerinden önce geri alınır. Transfer, sevk fişi ya da fazla mal bildirimi varsa Inventory geri dönmez (ADR 0020).
- **Ölçüm** (`ReportsBenchmark`, açık olgu; LocalDB, HTTP üstünden, ısınmadan sonra 10 tekrarın medyanı). Veri: 50.001 kart, 152.303 pozitif ve 60.000 sıfır bakiye; 285.200 hareket, 666.999 defter satırı; iki büyük lokasyon, 3.000 hareketli küçük bir lokasyon ve hareketsiz bir lokasyon; RCSI açık. Hepsi eşiğin altında. Rakamlar düzeltme turundan sonradır:

  | Ölçü | Ölçüm | Eşik |
  |---|---|---|
  | Hareket Liste ilk sayfa / Ayrıntılı ilk sayfa | 8,5 / 9,6 ms | ≤ 300 |
  | Süzgeç: ürün / raf / cari | 7,0 / 8,8 / 7,6 ms | ≤ 150 / 200 / 200 |
  | Süzgeç: belge koduyla / türü ve kimliğiyle | 6,2 / 6,9 ms | ≤ 100 |
  | Süzgeç: lokasyon + bir gün / lokasyon + bir ay / bir ay (bütün lokasyonlar) / kullanıcı | 7,1 / 10,8 / 9,1 / 6,3 ms | ≤ 300 / 500 / 500 / 300 |
  | Süzgeç: ürün + tarih | 6,5 ms | ≤ 150 |
  | Hiçbir satıra uymayan: hareketsiz lokasyon, tarihsiz / lokasyon + hiç yazılmamış tür | 2,8 / 49,4 ms | ≤ 1000 |
  | Derin sayfa (`skip` 100.000) / 500 kalemlik hareket ayrıntısı | 15,7 / 14,2 ms | ≤ 1000 / 150 |
  | Tek lokasyonlu okuyucu, defterin yarısı: Liste süzgeçsiz / kendi lokasyonu / Ayrıntılı / kullanıcı listesi | 6,9 / 7,1 / 9,1 / 23,1 ms | ≤ 300 |
  | Tek lokasyonlu okuyucu, küçük lokasyon (3.000 hareket): Liste / Ayrıntılı / kullanıcı listesi | 12,4 / 97,5 / 4,0 ms | ≤ 300 |
  | Yönetici: kullanıcı listesi | 28,2 ms | ≤ 300 |
  | Stok Durumu Liste ilk sayfa / Ayrıntılı ilk sayfa | 218,7 / 222,2 ms | ≤ 500 / 300 |
  | Stok Durumu: marka / kategori / ürün / lokasyon | 21,1 / 57,3 / 4,6 / 105,4 ms | ≤ 500 / 500 / 100 / 500 |
  | Raf İçeriği: tek raf (300 satır) / raf harfi (50 raf) | 10,0 / 33,2 ms | ≤ 100 / 300 |
  | 16 eşzamanlı yazma sürerken Liste | 15,2 ms | ≤ 2 × 8,5 (taban yok) |
  | Geri al: tek hareket / 500 satırlık açılış parçası | 40,4 / 164,4 ms | ≤ 300 / 2000 |
  | Excel Hareket Ayrıntılı (96.851 satır) | 14,9 s, çalışma kümesi +245 MB | ≤ 60 s, ≤ 500 MB |
  | Excel Stok Durumu Liste (50.002 satır) | 10,4 s | ≤ 30 s |
  | Excel Stok Ayrıntılı, bir lokasyon (76.321 satır) | 22,1 s | ≤ 60 s |
  | Excel Stok Ayrıntılı, iki lokasyon (400 "Çok fazla satır; filtreyi daraltın.") | 0,0 s | ≤ 5 s |

  `reporting.StockBalances` toplamı `StockQuants` pozitif toplamına eşittir (754.455). İlk sayfadan önce her kaynak yalnız sayar ve sınırı aşan listeyi hemen reddeder (bu olmadan iki lokasyonlu istek 46,6 s sonra 400 veriyordu). Eşiğe en yakın ölçü Stok Durumu Ayrıntılı ilk sayfasıdır (222 / 300 ms). Her yüklemede bütün pozitif bakiyeleri iç koda göre sıralar. Canlıya geçince ilk yeniden ölçülecek rakam budur.
- Bakiye ve ad boyutları değişse de rapor her okumada güncel tablolardan türer; senkron edilecek ayrı veri yoktur.
- **T2** satış raporlarını (`Sale` + `Deliver`, ters hareket işaretli karşıt) aynı view'lerin, özellikle `reporting.MovementLines`'ın üstüne kurar. Transfer iki lokasyona dokunduğunda lokasyon kuralı genişler: bugün bir hareket tek lokasyondadır ve `StockMovements.BranchId` onu taşır. **Ek not (T2-06, ADR 0020):** kural genişledi. Yalnız transfer teslim alma iki lokasyonludur: `BranchId` gönderen, `ToBranchId` alandır; `reporting.Movements` ve `MovementLines` onu iki taraftan birini görene de verir. Öbür her hareket yine tek lokasyondadır.
