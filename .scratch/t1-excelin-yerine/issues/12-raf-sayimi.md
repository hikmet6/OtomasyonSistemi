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

**2026-12-09 — S1 kararı (denetleyici).** Sayım sürerken rafa giriş de kilitlenir (S1 = a). Bu kod sabiti değil, sonradan değiştirilebilen bir ayardır: `Inventory:CountLock:BlocksEntry`, varsayılanı `true`. Kapatılırsa yalnız çıkış kilitlenir. O durumda inceleme yanıtı sayım başladıktan sonra rafa gireni gösterir; onay ise damga ile hareket sonrası raf denetimi sayesinde yanlış yazmaz.

**2026-12-09 — Uygulama notu (`a5581c9..`; brif `task-12-brief.md`, rapor `task-12-report.md`; ADR 0010).**
- **Model.** Üç tablo ve bir dizi:
  - `CountSessions`: başlık. Kod `SAY-000001` (`CountCodes` dizisi); kimlik işlem anahtarından türetilir. Süzgeçli benzersiz indeks bir rafta tek açık sayıma izin verir.
  - `CountLines`: sayanın satırı. Kimliği istemci üretir; aynı satır iki kez gönderilse de bir kez yazılır.
  - `CountResults`: onayda ya da kendiliğinden kapanışta yazılır, sayan görmez.

  Migration `AddCounts`. Gerekçe tohumu artık kapsam bazındadır; `CountDifference` için "Sayım farkı", "Açılış stoğundaki hata" ve "Diğer" (not zorunlu) tohumlanır.
- **Kilit.**
  - Başlatma, kilit ile başlığı tek transaction'da yazar.
  - Kilit girişi de durdurur (ayar). Kendi sayımının farkı kilitten geçer (`CountLockPolicy.Check`, yalnız hareket başlığındaki sayım kimliği kilide eşitse). Kilitli raf pasife alınamaz ve silinemez.
  - `BinInfo.CountLocked` eklendi. Raf Sorgula "Sayımda" çipi ve ipucunu, `BinPicker` "(sayımda)" notunu gösterir.
  - 10'dan devralınan M-5 Adım 0'da kapandı: kaynağı seçilen raf seçimle kilit arasında kilitlenirse işlem yeniden seçer.
- **Akış.**
  - Başlat, satır ekle/düzenle/sil, bitir.
  - Satır yoksa bitirmek "Raf boş" onayı ister.
  - Fark yoksa sayım bitirilince Onaylandı olur, kilit kalkar, hareket yazılmaz.
  - Fark varsa sayım Onay bekliyor'a geçer; kilit kalır, stok değişmez.
  - İnceleme (`Counts.Approve`) satır başına sayılan, sistem, fark ve bir damga gösterir.
  - Onay damgayı yeniden hesaplar. Tek `CountAdjustment` hareketi sayımın belgesiyle yazılır; eksik partilere akıllı seçim sırasıyla düşer, fazla tedarikçisiz yeni bir parti açar. Motorun işlem içi kancası aynı transaction'da sırayla: sayımı Onaylandı yapar, rafın sayılanı tuttuğunu denetler, sonuçları yazar, kilidi kaldırır.
  - Motor ya da kanca reddederse sayım Onay bekliyor ve kilitli kalır.
  - Yeniden say: not zorunlu, satırlar ve kilit kalır.
  - İptal: Sayılıyor'u sayan, Onay bekleyeni yalnız onaylayan iptal eder. Kilit kalkar, stok değişmez.
- **Okumalar.**
  - Liste: açık, onay bekleyen, geçmiş ve iptal; 24 saati geçen açık sayıma çip.
  - Özet (16'nın Bekleyen İşler'i).
  - Sayılmamış raflar: ilerleme sayacı; "hiç sayılmadı" ve "30/90/180 günden eski" süzgeçleri; boş raflar isteğe bağlı; doğal raf sırası.
  - Sayım Farkları raporu (`Counts.Differences`): fiyat ve maliyet yok; sorgu sayısı sayfa boyutundan bağımsız.
  - Sayanın okuduğu hiçbir yanıt sistem miktarını ya da farkı taşımaz (`CountAnswerContractTests`).
- **İzinler.**
  - `Inventory.Counts.View`: yönetici olmayan bütün roller.
  - `Inventory.Counts.Perform`: Şube Sorumlusu ve Depo Personeli.
  - `Inventory.Counts.Approve` ve `Inventory.Counts.Differences`: Şube Sorumlusu.
  - Başlangıçta bütün kanallarda; Roller'den değişir.
- **Ekranlar.**
  - `/sayim`: Açık, Onay bekleyenler, Sayılmamış raflar, Geçmiş, İptal edilenler.
  - `/sayim/{id}`: telefon öncelikli sayma ekranı ve onaylayanın inceleme görünümü.
  - `/sayim/farklar`.
  - Menü: Stok › Raf Sayımı ve Sayım Farkları.
- **Testler.**
  - 2094 test (taban 1935; 4 benchmark atlanıyor); inceleme düzeltmelerinden sonra 2114.
  - Eşzamanlılık (`CountConcurrencyTests`), her senaryo 20 tur, her turda defter = bakiye: aynı rafa 16 başlatma; başlatma ile 16 satış; onay ile 16 satış ve 16 giriş; iki onay (aynı ve farklı anahtar); onay ile iptal; bitirme sırasında satır ekleme.
- **Diğer.** Ayırma iptalinde önerilen dönüş rafı kilitli rafı atlar, mal Gelenler'e döner.
- **Tarayıcı kabulü** (C-1…C-19) denetleyicide; hazırlık ve adımlar raporda. Ekranların otomatik testi yoktur (16a kararı).
- **T2'ye devir.** Dönemsel tam sayım (çok raflı ya da lokasyon oturumu), Sayım Görevi (`CountTask`; toplamada "bulunamadı") ile Gelenler ve Hasarlı sayımı `CountSession` başlığını genişletir. `DocumentKind` sayıları saklıdır.

**2026-12-09 — 12 inceleme düzeltmeleri.** Davranış değişiklikleri:

- Muhafaza durumunu takip eden kartın sayım satırı durumsuz gönderilemez ("Muhafaza durumunu seçin."). Satır değiştirilirken durum gönderilmezse kayıtlı durum kalır.
- Onaylayan anahtar sayımda saklanır (`CountSessions.ApprovalKey`, migration `AddCountApprovalKey`). Hareket yazmayan onay da aynı anahtarla tekrarlanınca ilk yanıtı alır.
- Onay, sayıldığı muhafaza durumu artık mal almayan bir fazla bulursa 409 ile reddeder ve sayımı "Yeniden say" ile geri göndermeyi söyler.
- Kaybeden onay ve iptal sayımın yeni durumunu söyler: yeniden saymaya gönderildi, bitirildi, onaylandı ya da iptal edildi.
- Ters kayıt kilitli rafta beklemeden kilit iletisiyle reddedilir (`SourceNamed`).
- Ekranlar:
  - Sayma ekranı satır yanıtlarını sırayla işler: yalnız en yeni yanıt listeyi değiştirir, yazılmış satır kaybolmaz.
  - İnceleme sayım başladıktan sonra rafa gireni listeler.
  - Yalnız görüntüleme yetkisi olan lokasyonda inceleme düğmeleri gizlenir.
  - Raf Sorgula ve raf kutusunun kilit ipucu ayara uyar.
  - Başlatma sorusu rafın son onaylı sayımını raf kimliğiyle bulur (`GET /api/counts?binId=`, `CountListItem.ReviewedAt`).
  - Sayım Farkları menüde raf ve stok görüntüleme izni de ister; satırdan sayıma yalnız `Counts.View` ile gidilir.
- `Inventory:CountLock:BlocksEntry` artık `appsettings.json`'da görünür.
- Bitir, Yeniden say ve İptal boş gövdeyi varsayılan istek sayar.

**2026-12-16 — 15'te kapandı.** Sayım farkı Hareket Geçmişi'nden geri alınabilir; `CountResults` değişmez (sonuç onay anının kaydıdır) ve sayımdaki rafa yazan geri alma kilit iletisiyle reddedilir. Sayım hareketleri "Sayım · SAY-…" belgesiyle görünür ve sayım ayrıntısından süzülür; Stok Durumu kilitli rafın miktarını gizlemez (varsayılan 8).


**2026-12-21 — 17'de bağlandı:** Sayım başlat/satır/bitir/yeniden say/iptal/onay için `Counts` konusu eklendi (uç noktası süzgeci). Sayımlar (Açık, Onay bekleyen), Sayılmamış raflar, Sayım Farkları ve sayma ekranı abone olur; yazılmakta olan satır kutuları bozulmaz.
