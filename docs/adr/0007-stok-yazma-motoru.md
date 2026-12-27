# Stok hareketi tek ifadelik koşullu UPDATE ile atomik yazılır; defter tetikleyiciyle değiştirilemez ve yalnız temel birimdedir

ADR 0003 bakiyenin "UPDLOCK veya rowversion" ile kilitlenerek güncelleneceğini söylüyordu. Uygulamada (issue 10) bakiye şöyle yazılır:

- **Çıkış** tek ifadedir: `UPDATE … SET Quantity = Quantity - @q WHERE <anahtar> AND Quantity >= @q`. Etkilenen satır yoksa mal yetmemiştir; o deneme baştan alınır, plan yeniden okununca da yetmiyorsa "yetersiz stok" döner. Okuma ile yazma arasında açık kalan bir pencere olmadığı için iki çıkış aynı malı düşemez; `CHECK (Quantity >= 0)` son savunmadır.
- **Giriş** önce `UPDATE … SET Quantity = Quantity + @q` dener; satır yoksa `INSERT` eder. Eşzamanlı bir giriş aynı satırı önce açtıysa benzersiz indeks ihlali yakalanır ve UPDATE tekrarlanır.
- Bir işlemin bakiye değişiklikleri **anahtar sırasıyla** uygulanır, böylece iki işlem birbirini döngüde beklemez. Yine de gelen kilitlenme (SQL 1205) toplam 4 denemeye kadar yeniden denenir. Okumayla yazma arasında malı başka bir işlem aldıysa (her biri başka bir işlemin kaydı demektir) toplam 32 denemeye kadar yeniden seçilir; aynı ilk bakiyeye yönelen eşzamanlı çıkışlar böylece mal kaldıkça "meşgul" yerine sıradaki bakiyeden alır.
- **Tahsis (T2-03, ADR 0016).** Raf + Gelenler'i azaltabilecek ya da sipariş belgesiyle yazılan hareket, planlamadan ve raf kilidinden **önce** ürünlerin `(ürün, lokasyon)` tahsis satırlarını kilitler. Hareket eklendikten sonra, commit'ten önce tahsis ≤ Raf + Gelenler denetlenir: türe göre hareket reddedilir ya da siparişlerin tahsisi budanır.
- Raflar işlem boyunca paylaşımlı kilitle (`REPEATABLEREAD, ROWLOCK`) okunur. Rafı pasife alan istek önce satırı yazar (özel kilit), sonra aynı transaction içinde stoğa yeniden bakar. Bu sayede pasif bir rafa mal giremez.
- **Partiler** (`Batches`) de yalnız eklenir: tedarikçi, giriş tarihi, lot ve maliyet izdir (S3), aynı EF koruması ve `INSTEAD OF UPDATE, DELETE` tetikleyicisi onları da korur. Sonradan alış fiyatı partiye değil yalnız eklenen düzeltme kaydına yazılır ve maliyet temel birim başınadır (ADR 0015). Alış girişi (`Receipt`) tedarikçisiz yazılmaz; açılış stoğu ve sayım fazlası tedarikçisiz olabilir.
- Aynı işlem anahtarıyla gelen ikinci istek ilk sonucu alır: yazma başarısız olursa anahtara yeniden bakılır, çünkü kazanan işlem kaydını bitirmiştir. Tekrar cevabı yalnız o lokasyonda işlem yetkisi olan kullanıcıya verilir.
- **Defter** (`StockMovements`, `StockMovementLines`) hem `InventoryDbContext`'te (değiştirilen ya da silinen satır fırlatır) hem veritabanında (`INSTEAD OF UPDATE, DELETE` tetikleyicisi `THROW` eder) korunur. Düzeltme yalnızca **ters hareketle** yapılır: bir hareket bir kez ters çevrilir, ters hareketin tersi alınmaz (`ReversesMovementId` üzerinde süzgeçli benzersiz indeks).
- Miktarlar defterde ve bakiyede **yalnız temel birimdedir**, en çok 3 ondalıklıdır. Girilen birim ve miktar satırda yalnızca gösterim için saklanır. Çevrim 3 ondalığı aşarsa yuvarlanmaz, reddedilir.
- Belge bakiye anahtarında NULL değil, **sentinel** olarak durur: tür 0 ve boş Guid "belge yok" demektir. Benzersiz anahtar ve eşitlik sorguları bu sayede sade kalır.
- Sıfıra inen bakiye satırı **silinmez**. Okumalar `Quantity > 0` süzgeçli indeksleri kullanır.

## Considered Options

- **UPDLOCK ya da rowversion ile oku-değiştir-yaz:** Aynı garantiyi verir, ama kilit daha uzun tutulur ve rowversion çakışması için ayrı bir yeniden deneme yolu gerekir. Reddedildi. `RowVersion` sütunu ekranların "açıldığından beri değişti mi" sorusu için tabloda kalıyor.
- **Yalnızca defter, bakiye her sorguda toplanır:** ADR 0003'te zaten reddedilmişti (300 ms arama hedefi).
- **Sıfır bakiye satırını silmek:** Silme ile eşzamanlı giriş yarışır ve kilit hedefi kaybolur. Reddedildi; eski sıfır satırların temizliği gerekirse issue 15'te ele alınır.

## Consequences

- 5 birimlik bir bakiyeden 16 eşzamanlı çıkışta tam 5 tanesi geçer. Bu, 20 tur süren LocalDB testleriyle kanıtlanır (`StockConcurrencyTests`).
- Açılış aktarımı (issue 14) aynı yoldan geçer. 500 satırlık parçalarla 60.000 satır yaklaşık 24 saniye sürüyor (`StockBenchmark`), bu yüzden ayrı bir toplu yazma yolu gerekmedi.
- Defterde düzeltme yoktur: yanlış giriş, ters hareket ve doğru yeni işlemle düzeltilir. Mal o arada başka yere gittiyse ters hareket "yetersiz stok" ile reddedilir.
