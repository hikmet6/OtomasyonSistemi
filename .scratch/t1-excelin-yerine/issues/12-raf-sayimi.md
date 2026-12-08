# 12 – Raf sayımı

Status: needs-triage
Blocked by: 10

## Kapsam

- Raf bazlı döngüsel sayım: sayım başlayınca raftan çıkış kilitlenir; sayım kördür (sistem miktarı gösterilmez); satırda muhafaza durumu girilir.
- Fark onaya düşer; onaylanınca düzeltme hareketleri yazılır ve kilit kalkar.
- Açılış sonrası doğrulama için "henüz sayılmamış raflar" listesi.
- Triage'da netleşecek: sayım sürerken rafa giriş de kilitlensin mi?

## Kabul ölçütleri

- Sayım sürerken o raftan çıkış yapılamaz.
- Onaylanmamış sayım farkı stoğu değiştirmez.
- Sayım farkları raporda görünür.

## Bağlam

GLOSSARY: Sayım, Raf

## Comments

**2026-12-06 — 09'dan devralınanlar.** Plan veri modelindeki sayım kilidi sütunu (`CountLockId`) 09'da açılmadı. (2026-12-07 düzeltme: sütunu 10 açtı; bu iş migration eklemez, yalnızca kilidi koyar ve kaldırır.) Raf listesi ve doğal sıra `IBinDirectory.ListAsync` ile okunur (alanlar önce, raflar `SortKey`'e göre).

**2026-12-07 — 10'dan devralınanlar.** `Bin.CountLockId` (Guid?, FK yok) hazır; sayım başlarken koyar, onay ya da iptalde kaldırır. Kural tek yerde, `CountLockPolicy`: varsayılan olarak kilitli raftan çıkış yok, rafa giriş serbest ("girişe de kilit olsun mu" kararı bu işin triage'ında; değişiklik `BlocksEntry` bayrağıdır). Adı verilen kilitli raftan çıkış 400 (`lines[i].from`); kaynak rafı belirtilmeyen çıkışta akıllı seçim kilitli rafları atlar. Fark `MovementKind.CountAdjustment` ile yazılır: fazla için yalnız hedef (`To`, stoğu yoktan var eder, pasif kartta reddedilir), eksik için yalnız kaynak (`From`, yalnız Raf); gerekçe zorunlu. Dikkat: kilit, eksik farkını da durdurur (eksik bir çıkıştır). Ya kilit kaldırıldıktan sonra fark yazılır ya da bu iş `CountLockPolicy`'ye "kendi sayımının farkı geçer" istisnasını ekler. Sayım belgesi bağlanacaksa `DocumentKind.CountSession` hazır (başlık belgesi, bakiye anahtarına girmez). Bin satırının `RowVersion`'ı yok; sayım ekranı "açıldığından beri değişti mi" sorusunu `StockQuants.RowVersion` ile sorabilir.

**2026-12-07 — 10 inceleme düzeltmelerinden (devralınan iki not).** (1) Kaynağı seçilen (adı verilmeyen) raf, aynı işlemin başka bir satırında adıyla geçiyorsa (ör. Taşı hedefi), seçimle kilit arasında sayım kilidi gelirse işlem yeniden seçmek yerine 400 ile reddedilir: kontrol `context.Bins` üzerinden yapılıyor, satırın kaynağının adla verilip verilmediğine bakmalı (`PlannedLine`a bir "SourceNamed" bayrağı). Yarış penceresi dar ve deterministik test için bir dikiş gerekiyor; kilidi bu iş koyacağı için burada düzeltin. (2) `BlocksEntry = false` iken sayım sırasında rafa mal girebilir: ya kilit anında anahtar başına beklenen miktarın fotoğrafı alınıp o arada girenler eklenir ya da sayılan raflarda girişe de kilit konur; aksi halde sayım sırasında gelen mal "fazla" görünür. Sayım fazlası bugünün tarihiyle tedarikçisiz yeni parti açar; izin kalması için fazlayı rafın mevcut partisine yazmayı düşünün. Kilit, sayımın kendi eksik farkını da durdurur (yukarıdaki not).

**2026-12-08 — 11'den devralınanlar.**
- **Hareket türü.** Düzeltme girişi 11'de `CountAdjustment` olarak yazılıyor (`POST /api/stock/entries/adjustments`, yalnız Raf, gerekçe kapsamı `Adjustment`, izin `Inventory.StockEntry.Adjust`, başlangıçta yalnız Şube Sorumlusu). Sayım belgesi aynı hareket türünü belgeyle yazar.
- **Sayım kilidi.** 11'in çıkış ve taşıma uçları motorun kilit iletisini olduğu gibi gösterir; kilit konunca ek bir iş gerekmez.
- **Gerekçe kapsamı.** `StockReasonScope.CountDifference` (6) tanımlı ama tohumu yok; 12 tohumlar (`StockReasonRules.Seed`'e bir satır).
