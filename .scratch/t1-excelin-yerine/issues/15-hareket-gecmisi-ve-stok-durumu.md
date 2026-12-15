# 15 – Hareket geçmişi ve stok durumu

Status: needs-triage
Blocked by: 10

## Kapsam

- Hareket Geçmişi: ürün, raf, lokasyon, belge, kullanıcı ve tarih filtreleri; Liste ve Ayrıntılı Liste görünümleri.
- Stok Durumu: lokasyon / raf / parti / muhafaza kırılımı, özel alan kolonlarıyla.
- Raf İçeriği raporu.
- Raporlar `reporting` şemasındaki salt okunur view'lerden beslenir.

## Kabul ölçütleri

- Her hareket "kim, ne zaman, hangi belgeyle, nereden nereye" sorularını yanıtlar.
- Raporlar yetkiyle Excel'e aktarılabilir.

## Bağlam

GLOSSARY: Hareket, Muhafaza Durumu, Alan

## Comments

**2026-12-07 — 10'dan devralınanlar.**
- **Defter.** `inventory.StockMovements` başlıktır: tür, gerekçe, not, cari, belge, `IdempotencyKey`, `ReversesMovementId`, CreatedAt/CreatedBy. `inventory.StockMovementLines` satırdır: temel birimde miktar; girilen birim ve miktar; kaynak ve hedef raf, durum ve belge; `BatchId`; satır fiyatı. Satır fiyatı girişte alış, satışta satış fiyatıdır; bakın `MovementRules.PriceIsCost`.
- **İndeksler.** `(ProductId, Id)`, `FromBinId` ve `ToBinId` filtreli, başlıkta `CreatedAt` ve `(DocumentKind, DocumentId)`.
- **Bakiye.** `inventory.StockQuants`. Sıfır satırlar kalır, okumalar `Quantity > 0` süzgeçli indeksleri kullanır. Sıfır satır temizliği gerekirse bu işte ölçülerek yapılır.
- **Ters hareket.** `IStockPosting.ReverseAsync(movementId, reason, actor)` hazır; ucu, izni ve ekrandaki "Geri al" düğmesi bu işin. Bir hareket bir kez ters çevrilir, ters hareketin tersi alınmaz. Mal başka yere gittiyse "Geri alınamıyor: … rafında yeterli mal yok" döner.
- **Görünürlük.** Maliyet (`Batch.UnitCost`, giriş satırı fiyatı) yalnız `Inventory.Cost.View` ile, satış fiyatı `Inventory.Price.View` ile gösterilir. 10'un okuma uçları ikisini de döndürmez. `Cost.View` hiçbir başlangıç rolünde yok (S6).
- **Hazır uçlar.** Stok durumu için `IStockAvailability` ve `GET /api/stock/products/{id}`.

**2026-12-08 — 11'den devralınanlar.**
- **Geri al.** Ters hareketin ucu, izni (anahtar adı 15'in) ve "Geri al" düğmesi 15'te.
- **Ayırma ile ters hareket.** Ayırma belgesine yazılan ters hareket, okumada asıl hareketin işaretli karşıtı olarak sayılır; Ayrılan, Teslim edilen ve Rafa dönen toplamları bozulmaz (testi var). Belge bakiyesi yeniden oluşursa belge kendiliğinden yeniden açılır (`ReservationService.RepairAsync`).
- **Satış raporu.** Müşteri × ürün satış raporu `StockMovements.PartyId` ile `Sale` ve `Deliver` hareketlerinden okunur. İndeks hazır: `(PartyId, CreatedAt) WHERE PartyId IS NOT NULL`. Alış girişinin tedarikçisi harekette değil partidedir.
- **Süresi Dolan Ayırmalar raporu.** `inventory.Reservations.ExpiresAt` üzerinden okunur. `GET /api/reservations?state=expired` hazır.
- **Gerekçe kapsamı.** `StockReasonScope.Reversal` (5) tanımlı ama tohumu yok.
- **Rapor denetimi.** 08 tohumunun belgesiz Ayrılanlar bakiyesi hiçbir ayırmada görünmez. İstenirse "belgesiz Ayrılanlar bakiyesi" bir denetim satırı olarak eklenebilir.

**2026-12-09 — 12'den.**
- **Sayım Farkları raporu** 12'de ucuyla ve ekranıyla var (`/sayim/farklar`, `GET /api/counts/differences`, `Inventory.Counts.Differences`). Raporlar merkezi buna bağlanır; Excel aktarımını 13 ekler.
- **Hareket Geçmişi.** Sayımın hareketi `StockMovements (DocumentKind = CountSession, DocumentId = sayım)` ile bulunur; ayrıntı `/sayim/{id}`'dir.
- **Ters hareket.** Sayım hareketinin ters çevrilmesi `CountResults`'ı değiştirmez: sonuç, onay anının kaydıdır. Ters çevirme kilitli bir rafa yazamaz.
- **Stok Durumu kör değildir.** Sayım sürerken `Stock.View` olan kullanıcı rafın miktarını görür (seçilen varsayılan 8). İstenirse kilitli rafın miktarı `Counts.Approve` olmayanlardan gizlenir; tek okuma noktası rafın içeriği ucudur.

**2026-12-09 — 13'ten.**
- **Dışa aktarım kalıbı.** Bir rapor Excel'e şöyle aktarılır: modülde bir `IExportSource` (ya da `ListExportSource`) yazılır ve `AddSingleton`/`AddScoped<IExportSource, …>` ile kaydedilir. Kaynak; anahtar, başlık, `ExportPermission`, `ViewPermission`, sütunlar (izin isteyen sütun izni olmayana hiç yazılmaz) ve sayfa okumasıyla tanımlanır. Ekran `ExcelExportButton`'u (`Key`, `Permission`, `Query`) ekler.
- **Aynı sorgu.** Kaynak ekranın kendi sorgusunu okur (çıkarılmış `QueryAsync`/`*RowsAsync` ya da servis sayfalaması). Hareket Geçmişi (`CountSession` bağı dahil) ve Stok Durumu böylece tek tanımla aktarılır.
- **Sınırlar.** `ExcelBuilder` en çok 100.000 satır yazar; aşan liste 400 ("Çok fazla satır; filtreyi daraltın."). Metin her zaman metin hücresidir (formül enjeksiyonu yok). Dosya adı `<Liste> yyyy-MM-dd.xlsx`.
- **İzin.** 15'in raporları için yeni `*.Export` anahtarı gerekiyorsa 13'ün kalıbıyla (Şube Sorumlusu başlangıç rolü) eklenir; bugün stok listeleri `Inventory.Bins.Export` kullanıyor.
- **Süzgeçler (13'ün düzeltme turunda kapandı, 2026-12-15).** Her liste düğmesi ekranın o anki süzgeçlerini `Query="ExportQuery"` ile gönderir; sorgu `ExcelQuery.Of(("ad", değer), …)` ile kurulur. Ekranın reddettiği süzgeç `ExportContext` okuyucularında 400 olur (`ExportContext.Refused`). Her dışa aktarım bir denetim günlük satırı bırakır; 15'in raporları bu uçtan geçtiği için ayrıca bir şey gerekmez. Tarihler İstanbul saatiyle yazılır (`IstanbulTime`).

**2026-12-15 — 14'ten.** Açılış hareketleri `MovementKind.OpeningBalance` ve `DocumentRef(DocumentKind.OpeningImport, ImportId)` taşır; her parça (bir lokasyonun en çok 500 satırı) bir hareket olup işlem anahtarı `import-{ImportId:N}-{n}`'dir. İnsan okunur belge kodu yoktur, yalnız kimlik vardır; gerekirse 15 bir kod türetir. Hareket Geçmişi'nde belge türü "Açılış aktarımı" diye gösterilebilir. Açılış partileri Stok Durumu'nda giriş tarihine göre görünür ve `SourceDocument = OpeningImport(ImportId)` taşır.
