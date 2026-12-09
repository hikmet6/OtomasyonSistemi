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
- **Ortak yazıcılar.** Eksik kart 14'te açılmaz; önce Ürün kartları şablonuyla (`ProductWriter.CreateManyAsync`) açılır. Eksik raf için önce Raflar şablonu kullanılır.
- **Açılışın ikinci kez çalışması.** 13'te karar verilmedi; 14'ün triage'ında karar verilir. Aynı dosyanın ikinci yüklemesi aynı `ImportId`'yi ve dolayısıyla aynı parça anahtarlarını verir.
- **Ölçüm.** Kart şablonu 50.000 satırı 19,9 s'de yazdı (ADR 0011).
