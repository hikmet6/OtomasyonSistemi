# Canlı güncelleme ince sinyalle yapılır; hub host'tadır, modüller yalnız SharedKernel `ILiveSignals`'e yazar

Durum: kabul edildi (2026-12-21).

Issue 17: bir cihazdaki işlem, aynı veriyi gösteren öteki cihazlarda sayfa yenilenmeden görünmeli; zil sayaçları (onay bekleyen cihaz, açık sayım, tanımsız ek) kendiliğinden güncellenmeli. Veri modüllerin içinde, ekranlar ise yetkili ve lokasyon denetimli uçlardan okuyor; bu iş ikinci bir veri ve yetki yolu açmadan "bir şey değişti" demenin yolunu seçer.

- **İnce sinyal, veri yok.** `LiveSignal(Topic, ProductIds, BinIds, BranchIds, DocumentId, Wide)` yalnız kimlik taşır (en çok 50; fazlası `Wide` ve boş listeler: "o konudaki her şeyi yeniden oku"). Miktar ve ad yoktur. Ekran sinyali alınca veriyi her zamanki yetkili uçtan okur. Konular sayısal ve **hiç yeniden numaralanmaz**: `Stock = 1`, `Reservations = 2`, `Counts = 3`, `Devices = 4`, `Catalog = 5`, `Access = 6` (yalnız sunucu içi), `Receiving = 7` (T2-01, mal kabul; alıcı izni `Inventory.Receiving.View`, ADR 0015), `Putaway = 8` (T2-02, raflama listesi; alıcı izni `Inventory.Putaway.View`). Tel biçimi SignalR JSON, `camelCase`, enum sayı; bilinmeyen konu ve alanlar istemcide yok sayılır (eski sekme yeni sunucuyla çalışır); istemci kaynak üretimli `LiveJsonContext` kullanır (kırpılmış yayında yansıma güvenilmez).
- **Hub host'tadır.** `/api/live` (`src/Host/Otomasyon.Api/Live/`), `/api` grubunun `Login` politikasını devralır; taşımalar WebSocket ve long-polling (SSE kapalı). Hub istemciden çağrılabilir yöntem taşımaz; istemci yöntemi `changed`. `LiveBroadcaster` (kuyruk → `LiveCoalescer` → alıcı süzme → gönderim) hiç ölmez; gönderim `Live:SendTimeoutSeconds` içinde bitmezse yalnız o bağlantı kesilir.
- **Modüller yalnız `ILiveSignals`'e yazar.** SharedKernel `Live/` (`LiveTopic`, `LiveSignal`, `LivePace`, `ILiveSignals`, `NullLiveSignals`, `LiveWire`) ortak soyutlamadır; modüller SignalR'ı ve host'u bilmez, host kendi `LiveBroadcaster`'ını kaydeder. `Publish` bloklamaz ve hiç fırlatmaz. **`IStockPostedHandler`/`StockPostedEvent` Inventory içinde `internal` kalır**, Contracts'a taşınmaz: Inventory'deki `StockLiveHandler` olayı sinyale çevirir. Ayırma, sayım ve cihaz sinyalleri yalnız başarılı HTTP yanıtından sonra çalışan uç noktası süzgeciyle (`.PublishesLive`), katalog `ICatalogChangeFeed` abonesiyle yayınlanır; hizmet katmanı değişmez.
- **Bağlantı yetkisi: anlık görüntü ve kesme.** `Identity.Contracts` `ILiveAccess` (`IdentifyAsync` bağlanırken, `ReadAsync` istek dışı) bağlantı başına izin ve lokasyon görüntüsü verir. Alıcıyı her gönderimde saf `LiveAudience` seçer: konu izni (`Stock` için Stock.View ya da Movements.View) + `Login` + cihaz kanalının izinleri + (yalnız `Stock`) lokasyon kesişimi. Görüntü en çok `Live:AccessCacheSeconds` eskidir. `Access` sinyali (cihaz iptali, pasife alma, parola sıfırlama, `Login` izni alma, rol/izin/lokasyon değişimi) tüm görüntüleri hemen yeniler ve geçersiz bağlantıyı 1 sn içinde keser; süpürme (`SweepSeconds`) kaçırılanı yakalar; azami ömür 12 saat. Okuma başarısızsa bağlantı kapalı kalır (fail-closed). Çıkışta istemci hub'ı durdurur (sunucu çıkışı bilmez).
- **Birleştirme.** 250 ms pencere, konu başına en çok 1 sn'de bir mesaj, açılış aktarımı (`Bulk`) 10 sn'de bir; kuyruk (4096) dolarsa `Wide`'a birleşir. İstemcide `LiveRefresher` 300 ms sessizlik ve 2 sn üst sınırla tek tazeleme yapar; yeniden bağlanma ya da arka plandan dönüş her abone konusu için bir kez tazeler.
- **Tek sunucu, backplane yok** (ADR 0006): tek süreç, grup ve yapışkan oturum gerekmez.

## Considered Options

- **Sinyalde veri (miktar, satır) taşımak.** Reddedildi. Hub ikinci bir yetki yolu olur, miktarlar yetkisiz alıcıya sızabilirdi; mesaj boyutu değişirdi. Okuma tek yetkili yoldan kalır.
- **`IStockPostedHandler`/`StockPostedEvent`'i `Inventory.Contracts`'a taşımak.** Reddedildi. Yalnız bir tüketici için içsel olay tiplerini genel API yapar (ADR 0001); SharedKernel soyutlamasına yazan Inventory içi işleyici aynı işi görür.
- **SignalR grupları (kullanıcı, izin, lokasyon başına).** Reddedildi. Grup üyeliği izin değişiminde eskir; 6 kullanıcıda gereksiz. Sunucuda konu izni ve lokasyonla alıcı seçmek tek yerde (`LiveAudience`) test edilir.
- **Çıkışta sunucunun bağlantıyı kendisinin kesmesi.** Yapılmadı. Çıkış yalnız çerezi siler; Identity'yi yeni bir olaya bağlamak geri bağlantı ister. Koruma: istemci durdurması, 12 saat sınırı ve alıcı süzgeci (bağlantı yalnız kendi geçerli izinlerinin gördüğü ince sinyalleri alır).
- **Her değişikliği hizmet katmanında yayınlamak (sayım/ayırma).** Reddedildi. Yazmalar dağınık; uç noktası süzgeci tek yerden kapsar ve başarısız istekte sinyal üretmez. Bedeli: yeniden gönderilen (`AlreadyPosted`) istek de zararsız bir sinyal üretir.
- **Outbox ile garantili teslim.** Yapılmadı. Commit sonrası süreç ölümünde sinyal kaybolabilir; mesajlar ince ve her yeniden bağlanma tam tazelemedir, kaybolan sinyal en geç sonraki gezinti okuması (60 sn) ya da kullanıcı eylemiyle düzelir.
- **SSE taşıması ve çok sunuculu backplane.** SSE kapalı (ters vekil tamponlama riski); backplane tek sunucuda gereksiz.

## Consequences

- **Konu numaraları geri alınamaz:** tel biçimidir, `LiveWireTests` korur. T2 yeni belgeler için yeni numara ekler; mevcut numara değişmez.
- **Sınır testleri:** `SignalrBoundaryTests` SignalR'ın yalnız host `Live/` ve Web.Client'ta geçtiğini denetler (Web.Ui, Contracts, SharedKernel, modüller SignalR'a başvurmaz).
- **İstemci katmanı** Web.Ui'de `ILiveTransport` arkasındadır; masaüstü uygulaması kendi uyarlamasını yazar, olayları arayüz iş parçacığına aktarmalı ve çerez yerine token ile gelen kimliği `ILiveAccess.IdentifyAsync`'e okutmalıdır.
- **Formlar abone olmaz** (kullanıcı girdisi bozulmasın); listeler ilk sayfada sessiz yenilenir, "Daha fazla" sonrası "Liste değişti · Yenile" şeridi çıkar.
- **Saklanmayan bildirim:** zil durumdan türeyen sayaçtır; saklama ve okundu T2'dedir. Favoriler canlı eşitlenmez.
- **Canlıda** Caddy WebSocket yükseltmesi, `Host` başlığı, tamponlama ve zaman aşımı ayarları gerekir; WebSocket ara katmanı varsayılan olarak `Origin` denetlemez (koruma çerezlerin `SameSite=Strict`'idir; alan adı belli olunca `AllowedOrigins`). Ayrıntı issue 18'dedir.
- İkinci bir uygulama örneği gelirse backplane (Redis) ve yapışkan oturum gerekir; bu bir yeniden tasarımdır.
- **Raflanacak stoktan sayılır (T2-02).** Bekleyen İşler artık `Stock` sinyalini de dinler: her stok sinyali bütün kaynakları yeniden okur (en çok 2 sn'de bir). Yalnız "Raflanacak" kaynağını tazelemek, ortak okumayla ayrı sıralama istediği için yapılmadı; kabul edildi.
- **`/raflama`'da 50'den fazla satır.** "Daha fazla" sonrası, lokasyondaki her stok hareketi (liste değişmese de) "Liste değişti · Yenile" şeridini çıkarır; kabul edildi.
