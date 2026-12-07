# 11 – Stok işlemleri ve basit ayırma

Status: needs-triage
Blocked by: 04, 10

## Kapsam

- Stok Giriş (alım ya da düzeltme): tedarikçi, opsiyonel alış fiyatı, muhafaza (varsayılan Kutulu).
- Stok Çıkış: Sat / Müşteri için ayır / Fire / İç kullanım. Müşteri adı yazdıkça cari listesi açılır; birim fiyat + döviz opsiyoneldir; yetkisi olana bu müşteriye son satış fiyatı gösterilir.
- Basit ayırma: "Müşteri için ayır" bir Ayırma açar ve malı Ayrılanlar'a taşır; Ayrılanlar listesinden teslim edilir (satış) ya da iptal edilip rafa geri alınır. Sipariş türü ve toplama T2'de.
- Raf Taşı, Raf Düzelt (gerekçe: yanlış raf), Muhafaza Değiştir, Hasarlıya Al; gerekçe listesi.
- Telefonda hızlı akış: raf QR → ürün → adet.

## Kabul ölçütleri

- Ayrılan miktar satılabilir stoktan düşer ve Ayrılanlar'da müşteriye bağlı görünür.
- Satış çıkışı müşteriyle birlikte kaydedilir ve satış raporlarına girer.
- Satış fiyatı ve maliyet alanları ilgili izni olmayanlara görünmez.
- Ayırmanın süresi dolunca kendiliğinden düşmez; uyarı verilir.

## Bağlam

GLOSSARY: Ayırma, Ayrılanlar, Hasarlı, Muhafaza Durumu, Cari

## Comments

**2026-12-07 — 10'dan devralınanlar.**
- **Motor.** `IStockPosting.PostAsync(PostingRequest, PostingActor)` (Inventory içi) tek transaction'da yazar. Uç, işlev iznini (Giriş, Çıkış, Raf Taşı… izinleri bu işte tanımlanır) ve fiyat iznini kendisi denetler; `PostingActor(UserId, MayRecordPrice, MayRecordCost)` bayraklarına çevirir. İzin yoksa gelen fiyat ya da maliyet sessizce yok sayılır.
- **Lokasyon erişimi motorda.** İşlem erişimi şart; yoksa `Forbidden` → 403.
- **Hata eşlemesi.** `PostingFailure.Code`: `Invalid` → 400 (`Field` `lines[i].quantity` biçiminde), `NotFound` → 404/400, `InsufficientStock` → 409 ya da 400 (`Available` alanıyla), `Conflict` → 409.
- **Bir işlem tek lokasyon.** Raflar arası taşıma aynı lokasyonda yapılır; lokasyonlar arası Transfer'dir.
- **Hareket türleri ve yer matrisi** `MovementRules` içinde: Sale, InternalUse, Waste (gerekçe), Move, Correction (gerekçe), ConditionChange (aynı raf), MarkDamaged, RestoreFromDamaged, Reserve, Unreserve, Deliver.
- **Ayırma.** `Reserve` hedefi Ayrılanlar, belge `DocumentRef(DocumentKind.Reservation, id)` ister; id'yi bu iş üretir. Kapalı Ayrılanlar 400 döner. `Deliver` ve `Unreserve` kaynağı belgeyle verilirse akıllı seçim yalnızca o belgenin bakiyesine bakar.
- **Akıllı seçim.** Kaynakta raf boş bırakılırsa motor doldurur: önce açık, sonra eski tarih, raf Gelenler'den önce. `StockPicker.SuggestAsync` aynı sırayı ekrana salt okunur verir; diğer lokasyonlar arkaya eklenir.
- **Muhafaza durumu.** Liste `GET /api/stock/conditions`. Girişte boş bırakılırsa varsayılan (Kutulu) olur; takip edilmeyen kategoride her zaman Belirtilmemiş.
- **Lot.** Lot alanı yalnızca `ProductInfo.AllowsLotNumber` olan kartta gösterilir; zorunlu değildir. Tedarikçi her girişte istenmeli: parti izi ondan gelir.
- **Diğer kurallar.** Gelecek tarihli giriş 400. Kesirli miktar `ProductInfo.BaseUnitAllowsFraction` ile; ek birim girişi temel birime çevrilir, 3 ondalığı aşan çevrim 400. Pasif karta giriş 400, çıkışı serbest.
- **Tekrarlanan gönderim.** Form başına bir `IdempotencyKey` (en çok 64 karakter) verin. Aynı anahtar aynı gövdeyle ilk sonucu döner (`AlreadyPosted`); farklı gövdeyle 409 döner.
- **Ters hareket.** `ReverseAsync(movementId, reason, actor)` hazır; ucu ve izni 15'te (ya da burada, gerekirse).
- **Tarayıcı denetimi.** 09'un "stoklu raf pasife alınamaz, tarayıcıda doğrula" maddesi bu işin denetim listesine taşındı.

**2026-12-07 — 10 inceleme düzeltmelerinden.** (1) Alış girişi (`Receipt`) tedarikçisiz 400 döner (`lines[i].supplierId`); tedarikçisi bilinmeyen bir "düzeltme girişi" Giriş değil, sayım fazlası (`CountAdjustment`, yalnız hedef, gerekçeli) olarak yazılır; `Correction` yalnız raflar arası düzeltmedir, stok yaratmaz. (2) Birimin "Ondalıklı miktar" kutusu, kartlarında stok ya da hareket varken kaldırılamaz (400 `allowsFraction`); 10'un migration'ı bütün birimleri tam sayı yaptı. (3) Aynı `IdempotencyKey` ile çift tık artık her zaman ilk sonucu döner, mal o tıkla bitse bile; tekrar cevabı yalnız İşlem yetkisi olana verilir. (4) Akıllı seçimli çıkış yoğunlukta mal kaldıkça yeniden seçer; `Conflict` "Stok şu an değişiyor" yalnız tekrarlanan kilitlenmede ya da 32 başarısız denemeden sonra gelir.

**2026-12-07 — 10 yeniden incelemesinden.** (1) Birimin "Ondalıklı miktar" işareti artık yalnız bu temel birimdeki kartlarda kesirli bakiye ya da defter satırı varsa kaldırılamaz; yalnız tam sayılar varken kaldırılabilir. (2) Bilinen boşluk (inceleme N-1): işaret kaldırma denetimi kilitsiz okur; bir kartın ilk kesirli girişi tam o anda işaret kaldırmayla yarışırsa 2,5 adet deftere girebilir. Yalnız o birimdeki ilk kesirli hareketle aynı anda olursa önemli; gerekirse birim satırına paylaşımlı kilit ya da kayıttan sonra yeniden denetim eklenir.
