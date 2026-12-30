# 11 – Satış miktar raporları ve diğer raporlar

Status: needs-triage
Blocked by: 01, 04, 05, T1-15

## Kapsam

- Müşteri × Ürün, Ürün × Müşteri, Eşdeğer Grup Satışı (dönem süzgeçli); `reporting.MovementLines` üzerinde `Sale` + `Deliver`, ters hareket eksi.
- Fiyat girilmişse tutar kolonları (para birimi başına) ve fiyatsız satır sayısı (`Inventory.Price.View`).
- Planın kalan raporları: Hareketsiz Stok, Açık/Eski Muhafazalı Ürünler, Süresi Dolan Ayırmalar (Çelişki 9).

## Kabul ölçütleri

- Geri alınan satış toplamlardan düşer.
- Transfer, fire, iç kullanım ve sayım farkı satış sayılmaz.
- Lokasyon erişimi ve fiyat izni ekranda ve Excel'de uygulanır.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S23: yalnız satış ve teslim; iç kullanım, fire ve transfer girmez.
- Çelişki 9: Hareketsiz Stok, Açık/Eski Muhafazalı, Süresi Dolan Ayırmalar bu iştedir.

## Comments

**2026-12-22 — 01'den devir.**
- Tutar ve maliyet raporları geçerli maliyeti `reporting` view'lerinden okur (`MovementLines`, `StockBalances`); `Batches.UnitCost` doğrudan okunmaz. Maliyet temel birim başınadır (ADR 0015).
- `SupplierReturn` (tedarikçiye iade) satış sayılmaz; `GoodsReceipt` ve `ReceiptRelease` de satış değildir.
- Uyuşmazlıklar raporu 01'de yapıldı.

**2026-12-22 — 03'ten devir.** Satış yine `Deliver` + `Sale`'dir; teslimler iki belge türüyle gelir (`DocumentKind.Reservation` ve `CustomerOrder`), ikisi de sayılır.

**2026-12-27 — 04'ten devir (ADR 0017, 0018).**
- Satış = `Sale` + `Deliver`, ters hareket eksi. Tutar geçerli satış fiyatındandır (`reporting.MovementLines` verir).
- Ters hareket satırı fiyat taşımaz; asıl hareketin geçerli fiyatıyla düşülür.
- Fiş kodu `DeliveryNotes.MovementId` ile bağlanır. 27.12.2026 öncesi satış ve teslimin fişi yoktur.
- Fatura aşaması `DeliveryNotes.Id`'ye bağlanır ve geçerli fiyatı okur; faturalanan fiyatın dondurulması orada eklenir.

**2026-12-28 — 05'ten devir (ADR 0019).** Bulunamayanlar raporu hazırdır (`/sayim/bulunamayanlar`); yeniden yazılmaz.

**2026-12-28 — 06'dan devir (ADR 0020).** Transfer hareketleri (20-23) satış değildir; "Transfer kaybı" (23) fire de değildir, ayrı sayılır. Teslim alma iki lokasyonludur (`ToBranchId`).

**2026-12-29 — 08'den devir (ADR 0021).** Depodan getirilen malın satışı yine `Deliver`'dır ve siparişin lokasyonunda bir kez yazılır; bağlı transferin teslim alınması satış değildir. "Perakende" carisi 08b'de açıldı (ADR 0021 "Tezgah").

**2026-12-29 — 09'dan devir (ADR 0022).** Dağıtım listesinden teslim de `Deliver` ve teslim fişidir; liste satış değildir ve silinebilir, raporlar ona bağlanmaz. İptal ve azaltma artık stok hareketi yazmaz; rafa dönüş, çalışan malı rafa koyunca `Unreserve` ile yazılır.

**2026-12-30 — 10'dan devir (ADR 0023).** Sayım farkları tam sayıma göre süzülmek istenirse sayım kimlikleri `CountRoundShelves.CountId`'dedir (yalnız bitmiş tam sayım; yer başına bir sayım). Sayım farkı satış sayılmaz.
