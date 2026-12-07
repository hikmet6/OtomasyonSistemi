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
