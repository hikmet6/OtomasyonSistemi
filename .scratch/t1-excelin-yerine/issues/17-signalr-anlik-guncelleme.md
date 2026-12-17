# 17 – SignalR ile anlık güncelleme

Status: needs-triage
Blocked by: 10

## Kapsam

- Stok hareketi yazıldığında ilgili ürün ve raf ekranlarına SignalR ile haber verilir; açık ekranlar kendini yeniler.
- Uygulama içi bildirim zilinin altyapısı (onay bekleyen cihaz, tanımsız ek gibi sayaçlar).

## Kabul ölçütleri

- Bir cihazda yapılan çıkış, aynı ürünü gösteren ikinci cihazda sayfa yenilenmeden görünür (manuel test).

## Comments

**2026-12-07 — 10'dan devralınanlar.** Her başarılı stok işleminden sonra (commit'ten sonra) kayıtlı tüm `IStockPostedHandler`'lar çağrılır. `StockPostedEvent` hareket kimliğini ve dokunulan ürünleri, rafları ve lokasyonları taşır. İkisi de şimdilik Inventory içidir (`internal`); yayın başka bir projeden yapılacaksa bu iş onları `Inventory.Contracts`'a taşır. Hata günlüğe yazılır, işlemi geri almaz. SignalR yayını bu kancaya bağlanır. Aynı anahtarla tekrarlanan gönderim (`AlreadyPosted`) kancayı yeniden çağırmaz.

**2026-12-08 — 11'den.** Bütün yazma uçları motordan geçtiği için `IStockPostedHandler` kancası her yazmada çalışır. Ayırma ekranları (liste, ayrıntı) ve Hızlı İşlem'in raf listesi açıkken yenilenmeye abone olacak ekranlardır. Ayırma başlığının kapanması (onarım) ayrı bir olay üretmez, ekran ayrıntıyı yeniden okuyunca görür.

**2026-12-09 — 12'den.** Sayım onayı motordan geçtiği için `IStockPostedHandler` onayda çalışır (hareket türü `CountAdjustment`, belge `CountSession`). Başlatma, satır, bitirme, yeniden say ve iptal ise hareket yazmaz; 12 bunlar için olay yayınlamaz. Açık sayımlar listesi, onay bekleyenler sekmesi ve iki kişinin aynı rafı birlikte saydığı sayma ekranı şimdilik yeniden yüklenerek tazelenir. 17 bir sayım olayı eklerse bu ekranlar ona abone olabilir. Sayma ekranındaki satırlar istemci kimliğiyle yazıldığı için yeniden okuma kayıp ya da çift satır üretmez.

**2026-12-09 — 13'ten.** İçe aktarım yazma bitince şablonun `WrittenAsync` kancası bir kez çalışır. Kart ve min/maks şablonları `ProductWriter.BulkFinishedAsync` ile arama dizinini yeniler; ana kod şablonu `ICatalogChangeFeed.ReferenceDataChangedAsync`'i, eşdeğerlik şablonları `DefinitionsChangedAsync`'i çağırır. Açık ekranlar kendiliğinden yenilenmez; 17 bu kancaya bir yayın bağlayabilir. İçe aktarım stok yazmaz (14 yazacak; o yol `IStockPostedHandler`'dan geçer).

**2026-12-15 — 14'ten.** Açılış aktarımı her parça için bir stok yazıldı olayı üretir (`IStockPostedHandler`): 60.000 satırda yaklaşık 120 olay. Canlı güncellemeyi toplu aktarım sırasında birleştirmek ya da bastırmak 17'nin işidir.

**2026-12-16 — 15'ten.** Rapor sayfaları bugün yeniden yükleyerek tazelenir; yazılan bir hareket (`IStockPostedHandler`) Hareket Geçmişi, Stok Durumu ve Raf İçeriği'ni yenilemelidir. 500 satırlık açılış parçası tek harekettir, yani tek olaydır. Geri al da `IStockPosting` yolundan geçtiği için aynı olayı üretir (ters hareket, belge asıl hareketin belgesi).

**2026-12-17 — 16b'den.**
- **Bağlanma noktaları.** `PendingWork.RefreshAsync()` ve `Changed` olayı 17'nin bağlantı yeridir: 16b'de sayaçlar yalnız sayfa açılışında, lokasyon değişince, "Yenile" ile ve gezintide (son okuma 60 saniyeden eskiyse, `RefreshIfOlderAsync`) okunur. 17 hub'dan `RefreshAsync()`'i çağırır; olayla yenilenecek ekranlar: ana sayfa Bekleyen İşler paneli, zil ve `/gorevler` (üçü aynı `PendingWork` örneğini okur ve `Changed` ile yeniden çizilir).
- **Sunucuda bildirim tablosu yok.** Bildirim saklama/okundu 17'nin işidir (16b'de zilin rozeti yalnız `PendingWork` toplamıdır; her kaynak kendi uçundan okunur, izni olmayana istek gitmez). Toplu işlemde (örn. açılış aktarımı) olay yağmurunu birleştirmek 17'dedir; `RefreshAsync` eşzamanlı çağrıları zaten birleştirir.
- **`LocationPreference.Changed`** (`RememberAsync` çağrılınca yayılır) açık ekranların lokasyon aboneliğine hazırdır; bugün yalnız üst çubuk (`ShellLocation`) ve `PendingWork` kullanır, ekranlar kendi seçicilerini taşır ve kendiliğinden yeniden yüklenmez.
- **Favoriler** sunucuda ama canlı değildir; başka cihazdaki yıldız bu cihazda sayfa açılışında görünür (17 gerekirse hub'a bağlar).
