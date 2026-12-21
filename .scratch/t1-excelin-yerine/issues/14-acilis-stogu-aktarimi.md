# 14 – Açılış stoğu aktarımı

Status: needs-triage
Blocked by: 10, 13

## Kapsam

- Mevcut stok Excel'inden açılış. Kolonlar: Ürün Kodu → Ana Kod, Ürün Adı → Tam Kod, Tür → Kategori, Marka, Stok, Birim, Muhafaza_Durumu, Raf Kodu, Lokasyon.
- Her (Marka + Ürün Adı) bir Stok Kartı olur (iç kod otomatik).
- Aynı kart + raf + muhafaza + giriş tarihi satırları birleşir; eksik raflar açılır; tanımsız ekler raporlanır; boş muhafaza Belirtilmemiş olur.
- Parti giriş tarihi şablondaki opsiyonel "Giriş Tarihi" kolonundan alınır, yoksa açılış tarihi olur. Excel'deki Üretim Tarihi kullanılmaz.
- Deneme modu: oluşacak kart, raf ve parti sayıları ile hatalar.
- Triage'da netleşecek: açılış ikinci kez çalıştırılırsa reddedilsin mi, yoksa önceki açılış ters kayıtla geri alınabilsin mi?

## Kabul ölçütleri (kullanıcının örnek satırlarıyla entegrasyon testi)

- AA07'deki ORS `6004 ZZ C3` satırları (2 + 16) tek bakiyede 18 olur.
- GG01'deki iki satır (üretim tarihleri farklı) tek partide 20 olur.
- `6004 ZZ G100 C3` kartı tanımsız ek raporuna düşmez (G100 nötr).

## Bağlam

ADR 0003 · GLOSSARY: Parti, Giriş Tarihi, Muhafaza Durumu

## Comments

**2026-12-06 — 09'dan devralınanlar.** Eksik raflar `BinWriter.CreateManyAsync` ile açılır (önce `dryRun: true` ile rapor). `BinCodeRules`'a uymayan raf adları (Türkçe harf, boşluk, 20 karakteri aşan, alan kodu) hata satırı olur; aktarım onları sessizce düzeltmez. Sahibin kodları zaten harf + göz numarası (`AA01`).

**2026-12-07 — 10'dan devralınanlar.**
- **İşlem.** Açılış `MovementKind.OpeningBalance` ile yazılır ve başlık belgesi olarak `DocumentRef(DocumentKind.OpeningImport, aktarımKimliği)` ister. Hedef yalnız Raf olabilir, pasif rafa giriş yapılmaz; pasif kart da reddedilir (S5), aktarımdan önce aktifleştirin.
- **Parti.** `NewBatch.ReceiptDate` boşsa bugün (İstanbul) olur; açılış tarihini açıkça verin. Aynı ürün, tarih, lot ve tedarikçi tek partide toplanır; aynı rafa ve aynı duruma düşen satırlar da tek bakiyede birleşir.
- **Tekrar ve parçalar.** İkinci çalıştırmaya karşı parça başına `IdempotencyKey` kullanın; ret ya da geri alma kararı bu işin triage'ında. Ölçüm: 500 satırlık parçalarla 60.000 satır yaklaşık 24 s (`StockBenchmark`), toplu yazma yolu gerekmedi.
- **Maliyet.** Açılışta maliyet yazılacaksa `PostingActor.MayRecordCost` true olmalı; aktarımı yapanın `Inventory.Cost.View` izni yoksa false verin.

**2026-12-08 — 11'den.** Açılış stoğu 11'in uçlarından geçmez: `IStockPosting` ile `OpeningBalance` + `DocumentKind.OpeningImport` olarak yazılır. 11'in Düzeltme girişi (`CountAdjustment`) "açılışta eksik kalmış" mal içindir; gerekçe tohumunda "Açılış stoğunda eksik kalmıştı" satırı var.

**2026-12-09 — 12'den.** Açılış stoğu sayıma dokunmaz; `OpeningBalance` yolundan gider. Açılıştan sonraki doğrulama, Raf Sayımı › Sayılmamış raflar listesidir (`GET /api/counts/uncounted?branchId=`, varsayılan "hiç sayılmamış ve stoklu"). İlerleme sayacı "48 stoklu raftan 12'si sayıldı" diye okunur. Açılıştaki bir hatayı sayımla düzeltirken gerekçe olarak "Açılış stoğundaki hata" seçilir (`CountDifference` tohumu). Aktarım, açık sayımı olan (kilitli) rafa yazamaz: motor kilit iletisiyle reddeder.

**2026-12-09 — 13'ten.**
- **Motor hazır.** Açılış stoğu şablonu, `Otomasyon.Infrastructure/Excel` içinde bir `IImportTemplate` olarak eklenir ve Inventory'de `AddScoped<IImportTemplate, …>` ile kaydedilir. Uçlar, ekran (`/excel`), deneme, hata raporu ve dosya özeti (hash) bağı kendiliğinden gelir.
- **Kimlik ve parça.** `ImportContext.ImportId` dosya özeti, şablon ve firmadan türetilir; aynı dosya her yüklemede aynı kimliği verir. Parça anahtarı olarak `import-{ImportId}-{parça}` kullanın. `BatchSize` varsayılanı 500; `IStockPosting`'in çağrı başına 2000 satır ve tek lokasyon sınırına göre seçin.
- **Kalıp.** `ValidateAsync` hiçbir şey yazmaz; `ApplyAsync` parçayı tek transaction'da yazar. Dosya içi tekrar için `KeyOf` ya da `ImportContext.TryClaim`/`SameAs` kullanılır. Kip yok sayılacaksa `SupportsUpdate => false` (raf şablonu gibi). Hücre okuma yardımcıları: `ExcelValue.TryDecimal` (`1,5` ve `1.5`), `TryBoolean`, `Upper`.
- **Ortak yazıcılar.** ~~Eksik kart 14'te açılmaz; önce Ürün kartları şablonuyla (`ProductWriter.CreateManyAsync`) açılır. Eksik raf için önce Raflar şablonu kullanılır.~~ (2026-12-15'te düzeltildi: açılış eksik kartlarını ve raflarını kendisi açar, `IOpeningCards` / `ProductWriter` toplu yolu ve `BinWriter` ile; 13 yalnız ortak yazıcıları getirdi. Plan §8, bu issue'nun kapsamı ve 13 brifi böyle der.)
- **Açılışın ikinci kez çalışması.** 13'te karar verilmedi; 14'ün triage'ında karar verilir. Aynı dosyanın ikinci yüklemesi aynı `ImportId`'yi ve dolayısıyla aynı parça anahtarlarını verir.
- **Ölçüm.** Kart şablonu 50.000 satırı 19,9 s'de yazdı (ADR 0011).

**2026-12-15 — uygulandı (commit'ler `9336a3e..f379fe8` ve belge commit'i; rapor `.superpowers/sdd/execution-plan/task-14-report.md`; karar kaydı ADR 0012).**
- **Kararlar.**
  - K1: ikinci açılış reddedilir. Aynı dosya "Aynı" olur; başka aktarımın (ya da tohumun) geri alınmamış açılışı olan kart ve raf çifti satır hatasıdır. Düzeltme Raf Sayımı (gerekçe "Açılış stoğundaki hata") ve Stok Giriş › Düzeltme girişi iledir. Ters kayıtla geri alınmış açılış sayılmaz.
  - K2: boş muhafaza açıkça Belirtilmemiş gönderilir; adı yazılı durum aktifler arasında katlanarak eşlenir; takipsiz kategoride yazılı durum uyarıdır.
  - K3: Giriş tarihi hücresi, yoksa Açılış tarihi; ikisi de gelecekte olamaz; tarih her satırda açıkça gönderilir. Üretim Tarihi okunmaz.
  - K4: aynı (kart, raf, muhafaza, giriş tarihi) satırları motorda birleşir; deneme birleşmeleri sayar.
  - K10: parça başına sırayla raflar, kartlar, tek hareket; her biri kendi transaction'ında.
  - Parça: bir lokasyonun en çok 500 satırı; anahtar `import-{ImportId:N}-{n}`.
  - Kart kimliği `IOpeningCards` (`Catalog.Contracts`); yeni kart: takip Yok, ad = tam kod, aktif.
- **Ölçüm** (`OpeningImportBenchmark`, LocalDB, her senaryo ayrı süreçte; 60.000 satır, 2 lokasyon, ~2.000 yeni raf, %3 birleşen satır, 120 parça):
  - A (50.000 yeni kart dosyayla açılır): temiz deneme 3,2 s (≤ 60 s), %2 hatalı karışık deneme 5,9 s, yazma 48,2 s (≤ 180 s), parça başına 0,40 s (≤ 1,5 s), tepe çalışma kümesi 536 MB (≤ 700 MB), defter 120 hareket / 60.000 satır / 58.200 bakiye, ikinci yükleme denemesi 1,1 s + yazması 1,1 s, hepsi "Aynı" (≤ 30 s).
  - B (50.000 var olan kart, önce kart şablonuyla 27,0 s'de yazıldı): temiz deneme 3,9 s (≤ 40 s), karışık 4,2 s, yazma 29,5 s (≤ 90 s), parça başına 0,25 s, tepe 667 MB, ikinci yükleme 1,0 s + 1,1 s.
  - Her parça bir stok yazıldı olayı verir: ~120 olay.
- **İzin.** `Inventory.OpeningStock.Import` (Stok › Açılış Stoğu › Excel'den içe aktar); başlangıç rolü yok, yalnız her izne sahip yönetici.
- **Çelişkilerin çözümü.** Plan, bu issue'nun kapsamı ve 13 brifi 13'teki devir notuna karşı geçerlidir: açılış kart ve rafı kendisi açar (yukarıdaki "Ortak yazıcılar" satırı düzeltildi). Plan/issue'daki "boş muhafaza Belirtilmemiş" kuralı motorun takipli kategorideki Kutulu varsayılanına karşı geçerlidir; bu yüzden K2'de Belirtilmemiş açıkça gönderilir.
- **Geri alma ekranı sonra, eklemeli.** Defterin ters kaydı hazır ve K1 geri alınmış açılışı saymaz; ekran gerekirse veri biçimini değiştirmeden eklenir.
- **Sapmalar.**
  - (a) Brifteki örnek ek `QZ7`, `HV7` ile değiştirildi: ek bölücü `QZ7`'yi bilinen `Q` / `Z…` parçaları artı `7` diye okur, yalnız `7` tanımsız kalırdı.
  - (b) "Satır → parça numarası" eşlemesi her satırı kapsar: motor parçayı okuyucunun reddettiği satırlar olmadan geçirir, bu yüzden parçanın ilk satırı kararlı bir anahtar değildir.
  - (c) `openingDate` dosya özetine ve `ImportId`'ye girmez; durmuş bir aktarımı başka tarihle bitirmek kalan parçaları yeni tarihle yazar.
  - (d) Tarayıcı örnek dosyaları açık `OpeningImportBenchmark.WriteBrowserSampleFiles` olgusuyla `.superpowers/sdd/execution-plan/test-data/task-14/` altına üretilir; klasör git'te yok sayılır, dosyalar diskte durur, commit'lenmedi (13'teki gibi).
  - (e) Sözleşmeye üç küçük ekleme yapıldı: `OpeningCardRequest.BaseCode`, `OpeningCardPlan.BaseCodeDiffers` (K5 denetimi) ve `IOpeningCards.OpenedCards`.
  - (f) D-06'daki "gelecek tarih" satırı 31.12.2099'dur; dosya önceden üretildiği için "yarın" yazılamaz.

**2026-12-16 — 15'te kapandı.** Açılışın gösterim kodu türetildi: aktarım kimliğinin ilk 8 onaltılık hanesi, büyük harfle, "Açılış aktarımı · XXXXXXXX" (saklanmaz, yalnız gösterim). Açılış parçaları Hareket Geçmişi'nden tek tek geri alınabilir (parça başına bir hareket; ek uyarı "Açılış aktarımının bir parçası (500 satıra kadar)"); geri alınan parçanın (kart, raf) çifti 14'ün K1'ini tetiklemez. Toplu geri alma yoktur (18).


**2026-12-21 — 17'de bağlandı:** Açılış aktarımı (`MovementKind.OpeningBalance`) `Bulk` kipinde 10 sn'de bir mesaja birleşir; aktarım sonunda tek `Wide` `Stock` sinyali toplu kipi bitirir (~120 olay yerine tek haneli mesaj). Toplu yazımda ayrıca bir `Wide` `Catalog` sinyali gider. Toplu aktarımın tarayıcıda denenmesi (F-9) yapılmadı, testler kapsar.
