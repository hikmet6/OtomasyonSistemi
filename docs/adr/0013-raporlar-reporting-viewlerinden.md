# Raporlar `reporting` şemasındaki salt okunur view'lerden okunur; view'ler diğer modüllerin tablosunu yalnız okur

Durum: kabul edildi (2026-12-16).

Issue 15 üç rapor (Hareket Geçmişi, Stok Durumu, Raf İçeriği) ve Geri al ekler. Raporlar 50.000 kartlık, yüz binlerce bakiye ve defter satırlı veride lokasyon erişimiyle sınırlı, süzgeçli ve sayfalı okunur; ürün kodu, marka ve kategori üstünden süzülür ve sıralanır. Plan bu okuma için `reporting` şemasını ayırmıştı; bu iş boş duran Reporting modülünü gerçek bir modül yapar.

- **Modül.** `src/Modules/Reporting` (`Otomasyon.Modules.Reporting`, `…Reporting.Contracts`). `ReportingDbContext` salt okunurdur: view varlıkları keyless ve `ToView`, her sorgu `AsNoTracking`, hiçbir kod `SaveChanges` çağırmaz, hiçbir view'e yazılmaz. Kendi geçmiş tablosu `reporting.__EFMigrationsHistory`'dir; göçler **Inventory ve Catalog'dan sonra** uygulanır, çünkü view'ler onların tablolarına bağlıdır. `reporting` şemasına yalnız Reporting göçleri dokunur.
- **View'ler** (el yazısı `CREATE OR ALTER VIEW`, `SCHEMABINDING` yok, `Down` düşürür):
  - `reporting.Movements`: hareket başına bir satır (başlık, `LineCount`, `BranchId`, `ReversedByMovementId`, `DocumentCode`).
  - `reporting.MovementLines`: kalem başına bir satır (başlık + satır, raf, lokasyon, muhafaza, parti, fiyat ve parti maliyeti, ürün boyutu).
  - `reporting.Documents(Kind, Id, Code)`: ayırma (`AYR-…`) ve sayım (`SAY-…`) kodları.
  - `reporting.StockBalances`: bakiye başına bir satır; yalnız `Quantity > 0` (süzgeçli indeksler yalnız bu sabite eşleşir, ADR 0007: sıfır satırlar defterde kalır, rapora girmez).
  - `reporting.CategoryTree(RootId, DescendantId)`: kategori alt ağacı (kendisi dahil).
- **ADR 0001'in tek, dar istisnası.** View'ler başka modüllerin tablolarını (Inventory ve ürün boyutu için `catalog.Products/Brands/Categories/Units`) **yalnız okur**. Ürün boyutu süzgeç ve sıralama için view'de birleşir. Kullanıcı, cari ve lokasyon adları view'de değildir: sayfa başına tek okumayla `*.Contracts` üzerinden gelir (`IUserDirectory`, `IPartyDirectory`, `IBranchDirectory`, `IProductCatalog`). Modül birbirine yine yalnız `*.Contracts` ile uzanır; `ReportingBoundaryTests` yalnız Reporting'in `reporting.`'a başvurduğunu, hiçbir modülün (Api hariç) Reporting'e referans vermediğini ve Web projelerinin yalnız `Reporting.Contracts`'ı gördüğünü denetler.
- **Okuma kuralları.** İki aşamalıdır: önce ince anahtar sayfası, sonra yalnız o sayfadaki satırların adları ve ayrıntısı; derin `skip` ve Excel dilimleri bu yüzden ucuzdur. Sıralama sabit ve kararlıdır (hareket yeni → eski `(CreatedAt DESC, Id DESC, LineNo)`). Hareket raporlarında toplam 10.000'e kadar tam sayılır, fazlasında `TotalIsCapped` olur ve ekran "10.000+" yazar; stok raporlarında toplam tamdır. Rapor okuması bir kilit tutmaz (veritabanında RCSI açıktır, ölçüm testi bunu okur).
- **Lokasyon (K1) ve maliyet/fiyat (K2) uçta uygulanır.** View alanları taşır; hangisinin kime gideceğini uç belirler. Her uç ve her Excel kaynağı yalnız kullanıcının `IBranchAccess` ile gördüğü lokasyonları okur (erişilemeyen `branchId` 403). Alış fiyatı ve parti maliyeti yalnız `Inventory.Cost.View`, satış fiyatı yalnız `Inventory.Price.View` ile doldurulur; izinsizde alan JSON'a **hiç yazılmaz** (`null` değil) ve Excel'de sütun yoktur.
- **Geri al Inventory'de kalır.** `POST /api/stock/movements/{id}/reverse` (`Inventory.Movements.Reverse`) `IStockPosting.ReverseAsync` üstünden yazar; Reporting yazmaz. Uç işlem anahtarı istemez: `ReversesMovementId` benzersiz indeksi onu doğal olarak tekil yapar.

## Considered Options

- **Raporları Inventory servisleriyle yazmak.** Reddedildi. Ürün kodu, marka ve kategori süzgeci ve sıralaması için Inventory'ye 50.000 kimlik dolaşırdı ya da kod/ad süzgeci yapılamazdı.
- **Ürün boyutunu Contracts'la sayfa başına çözüp süzgeci kimlik listesiyle yapmak.** Reddedildi. Kategori, marka ve metin süzgeci 50.000'lik `IN` listesine dönerdi.
- **Her rapor için ayrı denormalize tablo.** Reddedildi. Defter değişmezdir ama bakiye ve ad boyutları değişir; senkron riski ve yeni yazma yolu getirirdi.
- **Sıfır bakiye satırı temizliği.** Yapılmadı (sahibin kararı). Silme ile giriş arasında ADR 0007'nin yarışı vardır; ölçüm de gerektirmedi.

## Consequences

- **Kayma bekçisi.** `ReportingViewsTests`, bütün modül göçleri uygulandıktan sonra her view'i `SELECT TOP 0 *` ile derler; bir modül sütun adını değiştirirse test kırılır. `ReportingBoundaryTests` şema sınırını korur.
- **İndeks.** Inventory göçü `AddMovementUserIndex`: `IX_StockMovements_CreatedBy_CreatedAt (CreatedBy, CreatedAt) WHERE CreatedBy IS NOT NULL` (kullanıcı süzgeci). Koşullu indeksler (`StockMovements.BranchId`, `IX_StockQuants_Branch_Stocked`) **gerekmedi**; sıfır satır temizliği yapılmadı.
- **Ölçüm** (`ReportsBenchmark`, açık olgu; LocalDB, HTTP üstünden, ısınmadan sonra 10 tekrarın medyanı; 50.001 kart, 152.303 pozitif ve 60.000 sıfır bakiye, 282.200 hareket, 663.999 defter satırı, RCSI açık; hepsi eşiğin altında):

  | Ölçü | Ölçüm | Eşik |
  |---|---|---|
  | Hareket Liste ilk sayfa / Ayrıntılı ilk sayfa | 10,1 / 10,6 ms | ≤ 300 |
  | Süzgeç: ürün / raf / cari | 7,0 / 10,8 / 7,9 ms | ≤ 150 / 200 / 200 |
  | Süzgeç: belge koduyla / türü ve kimliğiyle | 42,5 / 8,7 ms | ≤ 100 |
  | Süzgeç: lokasyon + bir gün / bir ay / kullanıcı | 13,0 / 9,3 / 10,3 ms | ≤ 300 / 500 / 300 |
  | Süzgeç: ürün + tarih / hiçbir satıra uymayan | 6,7 / 42,6 ms | ≤ 150 / 1000 |
  | Derin sayfa (`skip` 100.000) / 500 kalemlik hareket ayrıntısı | 17,3 / 12,9 ms | ≤ 1000 / 150 |
  | Stok Durumu Liste ilk sayfa / Ayrıntılı ilk sayfa | 224,6 / 228,4 ms | ≤ 500 / 300 |
  | Stok Durumu: marka / kategori / ürün / lokasyon | 23,8 / 61,9 / 4,7 / 104,8 ms | ≤ 500 / 500 / 100 / 500 |
  | Raf İçeriği: tek raf (300 satır) / raf harfi (50 raf) | 9,3 / 35,5 ms | ≤ 100 / 300 |
  | 16 eşzamanlı yazma sürerken Liste | 15,2 ms | ≤ 2 × 10,1 |
  | Geri al: tek hareket / 500 satırlık açılış parçası | 38,5 / 182,9 ms | ≤ 300 / 2000 |
  | Excel Hareket Ayrıntılı (96.341 satır) | 14,4 s, çalışma kümesi +248 MB | ≤ 60 s, ≤ 500 MB |
  | Excel Stok Durumu Liste (50.002 satır) | 10,7 s | ≤ 30 s |
  | Excel Stok Ayrıntılı, bir lokasyon (76.321 satır) | 22,3 s | ≤ 60 s |
  | Excel Stok Ayrıntılı, iki lokasyon (400 "Çok fazla satır; filtreyi daraltın.") | 0,2 s | ≤ 5 s |

  `reporting.StockBalances` toplamı `StockQuants` pozitif toplamına eşittir (754.455). Dışa aktarım sayfaları OFFSET ile okur; ilk sayfadan önce her kaynak sayar ve sınırı aşan listeyi hemen reddeder (bu olmadan iki lokasyonlu istek 46,6 s sonra 400 veriyordu).
- Bakiye ve ad boyutları değişse de rapor her okumada güncel tablolardan türer; senkron edilecek ayrı veri yoktur.
- **T2** satış raporlarını (`Sale` + `Deliver`, ters hareket işaretli karşıt) aynı view'lerin, özellikle `reporting.MovementLines`'ın üstüne kurar; Transfer iki lokasyona dokunduğunda lokasyon kuralı genişler (bugün bir satır tek `BranchId` taşır).
